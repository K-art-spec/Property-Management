using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using PropertyManagement.Application.Abstractions.Services;
using PropertyManagement.Application.DTOs.Auth;
using PropertyManagement.Domain.Entities;
using PropertyManagement.Infrastructure.Data;
using System.Security.Cryptography;
using System.Text;

namespace PropertyManagement.Infrastructure.Services;

public class AuthService : IAuthService
{
    private readonly UserManager<IdentityUser> _userManager;
    private readonly RoleManager<IdentityRole> _roleManager;
    private readonly JwtService _jwtService;
    private readonly ApplicationDbContext _dbContext;
    private readonly ILogger<AuthService> _logger;

    private const int RefreshTokenDays = 7;

    public AuthService(
        UserManager<IdentityUser> userManager,
        RoleManager<IdentityRole> roleManager,
        JwtService jwtService,
        ApplicationDbContext dbContext,
        ILogger<AuthService> logger)
    {
        _userManager = userManager;
        _roleManager = roleManager;
        _jwtService = jwtService;
        _dbContext = dbContext;
        _logger = logger;
    }

    public async Task<AuthResponseDto> RegisterAsync(RegisterRequestDto request, CancellationToken cancellationToken = default)
    {
        var existingUser = await _userManager.FindByEmailAsync(request.Email);
        if (existingUser != null)
        {
            throw new InvalidOperationException("Email is already registered.");
        }

        if (!await _roleManager.RoleExistsAsync(request.Role))
        {
            throw new InvalidOperationException("Specified role does not exist.");
        }

        var user = new IdentityUser
        {
            UserName = request.Email,
            Email = request.Email
        };

        var result = await _userManager.CreateAsync(user, request.Password);
        if (!result.Succeeded)
        {
            var errors = string.Join("; ", result.Errors.Select(e => e.Description));
            throw new InvalidOperationException($"User registration failed: {errors}");
        }

        await _userManager.AddToRoleAsync(user, request.Role);
        var roles = await _userManager.GetRolesAsync(user);

        var jwtResult = _jwtService.GenerateAccessToken(user.Id, user.Email!, roles);
        var accessTokenExpires = DateTime.UtcNow.AddMinutes(10);

        var (refreshTokenRaw, refreshTokenEntity) = GenerateRefreshToken(user.Id);
        await _dbContext.RefreshTokens.AddAsync(refreshTokenEntity, cancellationToken);
        await _dbContext.SaveChangesAsync(cancellationToken);

        return new AuthResponseDto
        {
            AccessToken = jwtResult,
            AccessTokenExpiresAt = accessTokenExpires,
            RefreshToken = refreshTokenRaw,
            RefreshTokenExpiresAt = refreshTokenEntity.Expires,
            Roles = roles.ToList()
        };
    }

    public async Task<AuthResponseDto> LoginAsync(LoginRequestDto request, string? ipAddress, CancellationToken cancellationToken = default)
    {
        var user = await _userManager.FindByEmailAsync(request.Email);
        if (user == null)
        {
            _logger.LogWarning("Login failed for non-existent user {Email}", request.Email);
            throw new UnauthorizedAccessException("Invalid credentials.");
        }

        if (await _userManager.IsLockedOutAsync(user))
        {
            _logger.LogWarning("Locked out user {Email} attempted login.", request.Email);
            throw new UnauthorizedAccessException("Account is locked. Please try again later.");
        }

        var passwordValid = await _userManager.CheckPasswordAsync(user, request.Password);
        if (!passwordValid)
        {
            await _userManager.AccessFailedAsync(user);
            _logger.LogWarning("Invalid password for user {Email} from IP {IpAddress}", request.Email, ipAddress);
            throw new UnauthorizedAccessException("Invalid credentials.");
        }

        await _userManager.ResetAccessFailedCountAsync(user);

        var roles = await _userManager.GetRolesAsync(user);
        var jwtResult = _jwtService.GenerateAccessToken(user.Id, user.Email!, roles);
        var accessTokenExpires = DateTime.UtcNow.AddMinutes(10);

        var (refreshTokenRaw, refreshTokenEntity) = GenerateRefreshToken(user.Id);
        await _dbContext.RefreshTokens.AddAsync(refreshTokenEntity, cancellationToken);
        await _dbContext.SaveChangesAsync(cancellationToken);

        return new AuthResponseDto
        {
            AccessToken = jwtResult,
            AccessTokenExpiresAt = accessTokenExpires,
            RefreshToken = refreshTokenRaw,
            RefreshTokenExpiresAt = refreshTokenEntity.Expires,
            Roles = roles.ToList()
        };
    }

    public async Task<AuthResponseDto> RefreshTokenAsync(RefreshTokenRequestDto request, string? ipAddress, CancellationToken cancellationToken = default)
    {
        var tokenHash = HashToken(request.RefreshToken);

        var existingToken = await _dbContext.RefreshTokens
            .AsTracking()
            .FirstOrDefaultAsync(x => x.Token == tokenHash, cancellationToken);

        if (existingToken == null || existingToken.IsRevoked || existingToken.Expires <= DateTime.UtcNow)
        {
            _logger.LogWarning("Invalid or expired refresh token used from IP {IpAddress}", ipAddress);
            throw new UnauthorizedAccessException("Invalid refresh token.");
        }

        var user = await _userManager.FindByIdAsync(existingToken.UserId);
        if (user == null)
        {
            _logger.LogWarning("Refresh token used for non-existent user {UserId}", existingToken.UserId);
            throw new UnauthorizedAccessException("Invalid refresh token.");
        }

        existingToken.IsRevoked = true;
        existingToken.RevokedAt = DateTime.UtcNow;

        var roles = await _userManager.GetRolesAsync(user);
        var jwtResult = _jwtService.GenerateAccessToken(user.Id, user.Email!, roles);
        var accessTokenExpires = DateTime.UtcNow.AddMinutes(10);

        var (refreshTokenRaw, refreshTokenEntity) = GenerateRefreshToken(user.Id);
        await _dbContext.RefreshTokens.AddAsync(refreshTokenEntity, cancellationToken);

        await _dbContext.SaveChangesAsync(cancellationToken);

        return new AuthResponseDto
        {
            AccessToken = jwtResult,
            AccessTokenExpiresAt = accessTokenExpires,
            RefreshToken = refreshTokenRaw,
            RefreshTokenExpiresAt = refreshTokenEntity.Expires,
            Roles = roles.ToList()
        };
    }

    public async Task LogoutAsync(LogoutRequestDto request, string? ipAddress, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(request.RefreshToken))
        {
            return;
        }

        var tokenHash = HashToken(request.RefreshToken);

        var existingToken = await _dbContext.RefreshTokens
            .AsTracking()
            .FirstOrDefaultAsync(x => x.Token == tokenHash, cancellationToken);

        if (existingToken == null || existingToken.IsRevoked)
        {
            return;
        }

        existingToken.IsRevoked = true;
        existingToken.RevokedAt = DateTime.UtcNow;

        await _dbContext.SaveChangesAsync(cancellationToken);

        _logger.LogInformation("Refresh token revoked during logout from IP {IpAddress} for user {UserId}", ipAddress, existingToken.UserId);
    }

    private static (string RawToken, RefreshToken Entity) GenerateRefreshToken(string userId)
    {
        var rawToken = Convert.ToBase64String(RandomNumberGenerator.GetBytes(64));
        var hashedToken = HashToken(rawToken);

        var entity = new RefreshToken
        {
            Token = hashedToken,
            UserId = userId,
            Expires = DateTime.UtcNow.AddDays(RefreshTokenDays),
            IsRevoked = false
        };

        return (rawToken, entity);
    }

    private static string HashToken(string token)
    {
        var bytes = Encoding.UTF8.GetBytes(token);
        var hashBytes = SHA256.HashData(bytes);
        return Convert.ToBase64String(hashBytes);
    }
}

