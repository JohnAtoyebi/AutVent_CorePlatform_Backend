using AutVent.CorePlatform.Domain.Enums;

namespace AutVent.CorePlatform.Domain.Entities;

public class OrgLedgerEntry : BaseEntity
{
    public long BusinessId { get; set; }
    public OrgLedgerEntryType EntryType { get; set; }
    public decimal Amount { get; set; }
    public string Currency { get; set; } = "NGN";
    public DateTime OccurredAtUtc { get; set; }
    public long? PersonId { get; set; }
    public long? EventId { get; set; }
    public long? UnitId { get; set; }
    public string? Reference { get; set; }
    public string? Notes { get; set; }
    public OrgLedgerEntryStatus Status { get; set; } = OrgLedgerEntryStatus.Recorded;

    public virtual Business Business { get; set; } = null!;
    public virtual OrgPerson? Person { get; set; }
    public virtual OrgEvent? Event { get; set; }
    public virtual OrgUnit? Unit { get; set; }
}
