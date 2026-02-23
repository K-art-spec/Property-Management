using PropertyManagement.Domain.Entities;

namespace PropertyManagement.Application.Abstractions.Repositories;

public interface ITenantRepository : IRepository<Tenant>
{
    Task<(IReadOnlyList<Tenant> Items, int TotalCount)> GetFilteredAsync(
        string? search,
        int pageNumber,
        int pageSize,
        CancellationToken cancellationToken = default);

    Task<bool> AnyTenantAssignedToPropertyAsync(Guid propertyId, CancellationToken cancellationToken = default);
}

