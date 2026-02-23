
using PropertyManagement.Domain.Common;

namespace PropertyManagement.Domain.Entities;

public class Property : BaseEntity
{
    public string Title { get; set; }
    public string Description { get; set; }
    public string Address { get; set; }
    public decimal Price { get; set; }
    public string LandlordId { get; set; }
}
