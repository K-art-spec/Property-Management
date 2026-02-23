using PropertyManagement.Domain.Entities;

namespace PropertyManagement.Application.Abstractions.Repositories;

public interface IPropertyRepository : IRepository<Property>
{
    Task<(IReadOnlyList<Property> Items, int TotalCount)> GetFilteredAsync(
        string? search,
        decimal? minPrice,
        decimal? maxPrice,
        string? landlordId,
        int pageNumber,
        int pageSize,
        CancellationToken cancellationToken = default);
}

