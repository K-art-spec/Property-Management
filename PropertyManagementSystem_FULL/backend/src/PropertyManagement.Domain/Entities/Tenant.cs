
using PropertyManagement.Domain.Common;

namespace PropertyManagement.Domain.Entities;

public class Tenant : BaseEntity
{
    public string FullName { get; set; }
    public string Email { get; set; }
    public string Phone { get; set; }
    public Guid? PropertyId { get; set; }
}
