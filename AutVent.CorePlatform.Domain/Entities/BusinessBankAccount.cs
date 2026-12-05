namespace AutVent.CorePlatform.Domain.Entities;

public class BusinessBankAccount : BaseEntity
{
    public long BusinessId { get; set; }
    public virtual Business Business { get; set; } = null!;

    public string BankName { get; set; } = string.Empty;
    public string AccountNumber { get; set; } = string.Empty;
    public string AccountName { get; set; } = string.Empty;

    /// <summary>Optional sort code / routing number (also used for Paystack DVA purpose tags).</summary>
    public string? SortCode { get; set; }

    /// <summary>When set, inbound transfers are attributed to this department/group/programme.</summary>
    public long? UnitId { get; set; }
    public virtual OrgUnit? Unit { get; set; }

    /// <summary>When set, inbound transfers are attributed to this event/meeting.</summary>
    public long? EventId { get; set; }
    public virtual OrgEvent? Event { get; set; }

    /// <summary>When true this account is shown first on invoices.</summary>
    public bool IsDefault { get; set; }
}
