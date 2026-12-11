namespace AutVent.CorePlatform.Domain.Enums;

/// <summary>
/// Where an AutShop order stands. Getting the goods to the customer is the business's job, so
/// statuses describe the order, not logistics.
/// </summary>
public enum ShopOrderStatus
{
    /// <summary>Created at checkout; the customer hasn't paid yet.</summary>
    AwaitingPayment = 1,
    /// <summary>Paid and recorded as a sale.</summary>
    Paid = 2,
    /// <summary>The business says the customer has the goods.</summary>
    Fulfilled = 3,
    /// <summary>The business cancelled it (any refund is arranged outside AutVent in phase 1).</summary>
    Cancelled = 4,
    /// <summary>Paystack says the payment failed or was abandoned.</summary>
    PaymentFailed = 5,
    /// <summary>Paid, but stock ran out before it could be recorded. The owner must sort it out with the customer.</summary>
    NeedsAttention = 6
}
