namespace AutVent.CorePlatform.Domain.Entities;

public class OrgEventAssignment : BaseEntity
{
    public long BusinessId { get; set; }
    public long EventId { get; set; }
    public long PersonId { get; set; }
    public string? Duty { get; set; }
    public string? Notes { get; set; }

    public virtual Business Business { get; set; } = null!;
    public virtual OrgEvent Event { get; set; } = null!;
    public virtual OrgPerson Person { get; set; } = null!;
}
