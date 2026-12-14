namespace AutVent.CorePlatform.Api.Common.Requests;

public sealed class PauseEmailJobRequest
{
    /// <summary>Why, for the other admins. Optional.</summary>
    public string? Reason { get; set; }
}

public sealed class HeldEmailQuery
{
    /// <summary>held (default), released, discarded or all.</summary>
    public string? Status { get; set; }
    public string? Job { get; set; }
    public string? Search { get; set; }
    public int PageNumber { get; set; } = 1;
    public int PageSize { get; set; } = 50;
}

public sealed class HeldEmailDecisionRequest
{
    /// <summary>The held emails to act on. Leave empty and set Job (or "all") to act on every one still held.</summary>
    public List<long>? Ids { get; set; }
    public string? Job { get; set; }
}
