using AutVent.CorePlatform.Api.Common.Email;
using AutVent.CorePlatform.Api.Common.Requests;
using AutVent.CorePlatform.Api.Common.Responses;
using AutVent.CorePlatform.Api.Infrastructure.Email;
using AutVent.CorePlatform.Domain.Entities;
using AutVent.CorePlatform.Domain.Enums;
using AutVent.CorePlatform.Infrastructure.Persistence;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace AutVent.CorePlatform.Api.Services;

/// <summary>
/// Invoices for organizations (companies), which bill clients for services rather than
/// selling store products. They belong to the business, not a store; each line is free
/// text (a product is optional) and the bill goes to a client (an OrgPerson).
/// </summary>
public interface IOrgInvoiceService
{
    Task<ApiResponse<PagedResponse<InvoiceResponse>>> ListAsync(long userId, PagedQueryRequest request, CancellationToken cancellationToken = default);
    Task<ApiResponse<InvoiceResponse>> GetAsync(long userId, long invoiceId, CancellationToken cancellationToken = default);
    Task<ApiResponse<InvoiceResponse>> CreateAsync(long userId, CreateInvoiceRequest request, CancellationToken cancellationToken = default);
    Task<ApiResponse<InvoiceResponse>> UpdateAsync(long userId, long invoiceId, UpdateInvoiceRequest request, CancellationToken cancellationToken = default);
    Task<ApiResponse<InvoiceResponse>> MarkAsSentAsync(long userId, long invoiceId, MarkInvoiceAsSentRequest request, CancellationToken cancellationToken = default);
    Task<ApiResponse<InvoiceResponse>> RecordPaymentAsync(long userId, long invoiceId, RecordInvoicePaymentRequest request, CancellationToken cancellationToken = default);
    Task<ApiResponse<InvoiceResponse>> CancelAsync(long userId, long invoiceId, CancellationToken cancellationToken = default);
    Task<ApiResponse<bool>> DeleteAsync(long userId, long invoiceId, CancellationToken cancellationToken = default);
}

public sealed class OrgInvoiceService(
    IUnitOfWork unitOfWork,
    IPermissionAccessService permissionAccess,
    INotificationService notificationService,
    IEmailProvider emailProvider,
    IOptions<EmailOptions> emailOptions,
    ILogger<OrgInvoiceService> logger) : IOrgInvoiceService
{
    private const string SystemActor = "system";
    private const long MaxFileSizeBytes = 5 * 1024 * 1024;

    public async Task<ApiResponse<PagedResponse<InvoiceResponse>>> ListAsync(
        long userId, PagedQueryRequest request, CancellationToken cancellationToken = default)
    {
        var (business, error) = await ResolveAsync<PagedResponse<InvoiceResponse>>(userId, OrgPermissionNames.View, cancellationToken);
        if (error is not null) return error;

        var query = WithDetails().Where(x => x.BusinessId == business.Id && !x.IsDeleted);
        if (!string.IsNullOrWhiteSpace(request.Search))
        {
            var term = request.Search.Trim().ToLower();
            query = query.Where(x =>
                x.InvoiceNumber.ToLower().Contains(term) ||
                (x.Client != null && x.Client.FullName.ToLower().Contains(term)));
        }

        var page = Math.Max(1, request.PageNumber);
        var size = Math.Clamp(request.PageSize, 1, 200);
        var total = await query.CountAsync(cancellationToken);
        var rows = await query.OrderByDescending(x => x.Id)
            .Skip((page - 1) * size).Take(size)
            .ToListAsync(cancellationToken);

        return ApiResponse<PagedResponse<InvoiceResponse>>.Ok(new PagedResponse<InvoiceResponse>
        {
            PageNumber = page,
            PageSize = size,
            TotalCount = total,
            TotalPages = (int)Math.Ceiling(total / (double)size),
            Items = rows.Select(x => InvoiceService.MapToResponse(x, null)).ToList()
        });
    }

    public async Task<ApiResponse<InvoiceResponse>> GetAsync(long userId, long invoiceId, CancellationToken cancellationToken = default)
    {
        var (business, error) = await ResolveAsync<InvoiceResponse>(userId, OrgPermissionNames.View, cancellationToken);
        if (error is not null) return error;

        var invoice = await FindAsync(business.Id, invoiceId, cancellationToken);
        return invoice is null ? NotFound() : ApiResponse<InvoiceResponse>.Ok(InvoiceService.MapToResponse(invoice, null));
    }

    public async Task<ApiResponse<InvoiceResponse>> CreateAsync(long userId, CreateInvoiceRequest request, CancellationToken cancellationToken = default)
    {
        var (business, error) = await ResolveAsync<InvoiceResponse>(userId, OrgPermissionNames.Create, cancellationToken);
        if (error is not null) return error;

        var invalid = await ValidateAsync(business.Id, request.ClientId, request.Items, cancellationToken);
        if (invalid is not null) return invalid;

        var invoice = new Invoice
        {
            InvoiceNumber = await NextNumberAsync(business.Id, cancellationToken),
            BusinessId = business.Id,
            ClientId = request.ClientId,
            IssueDate = request.IssueDate.ToUniversalTime(),
            DueDate = request.DueDate.ToUniversalTime(),
            PaymentTerms = request.PaymentTerms,
            DiscountType = request.DiscountType,
            DiscountValue = request.DiscountValue,
            PaymentMethod = request.PaymentMethod,
            VatRate = request.TaxAmount,
            Status = InvoiceStatus.Draft,
            Notes = request.Notes?.Trim(),
            CreatedBy = userId.ToString(),
            DateCreated = DateTime.UtcNow,
            IsActive = true,
            InvoiceItems = BuildItems(request.Items)
        };
        InvoiceService.ComputeTotals(invoice);

        await unitOfWork.CreateAsync(invoice, cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);

        var saved = await FindAsync(business.Id, invoice.Id, cancellationToken) ?? invoice;
        if (request.InvoiceDocument is not null)
            await EmailClientAsync(saved, request.InvoiceDocument, cancellationToken);

        return ApiResponse<InvoiceResponse>.Created(InvoiceService.MapToResponse(saved, null), "Invoice created successfully");
    }

    public async Task<ApiResponse<InvoiceResponse>> UpdateAsync(long userId, long invoiceId, UpdateInvoiceRequest request, CancellationToken cancellationToken = default)
    {
        var (business, error) = await ResolveAsync<InvoiceResponse>(userId, OrgPermissionNames.Edit, cancellationToken);
        if (error is not null) return error;

        var invoice = await unitOfWork.Query<Invoice>()
            .Include(x => x.InvoiceItems)
            .FirstOrDefaultAsync(x => x.Id == invoiceId && x.BusinessId == business.Id && !x.IsDeleted, cancellationToken);
        if (invoice is null) return NotFound();

        if (invoice.Status != InvoiceStatus.Draft)
            return Bad("InvalidStatus", "Only draft invoices can be updated", nameof(invoice.Status));

        var invalid = await ValidateAsync(business.Id, request.ClientId, request.Items, cancellationToken);
        if (invalid is not null) return invalid;

        invoice.ClientId = request.ClientId;
        invoice.IssueDate = request.IssueDate.ToUniversalTime();
        invoice.DueDate = request.DueDate.ToUniversalTime();
        invoice.PaymentTerms = request.PaymentTerms;
        invoice.DiscountType = request.DiscountType;
        invoice.DiscountValue = request.DiscountValue;
        invoice.PaymentMethod = request.PaymentMethod;
        invoice.VatRate = request.TaxAmount;
        invoice.Notes = request.Notes?.Trim();
        invoice.UpdatedBy = userId.ToString();
        invoice.DateUpdated = DateTime.UtcNow;

        foreach (var item in invoice.InvoiceItems.ToList())
            unitOfWork.Delete(item);
        invoice.InvoiceItems = BuildItems(request.Items);
        InvoiceService.ComputeTotals(invoice);

        await unitOfWork.SaveChangesAsync(cancellationToken);

        var saved = await FindAsync(business.Id, invoice.Id, cancellationToken) ?? invoice;
        return ApiResponse<InvoiceResponse>.Ok(InvoiceService.MapToResponse(saved, null));
    }

    public async Task<ApiResponse<InvoiceResponse>> MarkAsSentAsync(long userId, long invoiceId, MarkInvoiceAsSentRequest request, CancellationToken cancellationToken = default)
    {
        var (business, error) = await ResolveAsync<InvoiceResponse>(userId, OrgPermissionNames.Edit, cancellationToken);
        if (error is not null) return error;

        var invoice = await FindAsync(business.Id, invoiceId, cancellationToken);
        if (invoice is null) return NotFound();
        if (invoice.Status != InvoiceStatus.Draft)
            return Bad("InvalidStatus", "Only draft invoices can be marked as sent", nameof(invoice.Status));

        invoice.Status = InvoiceStatus.Sent;
        invoice.DateUpdated = DateTime.UtcNow;
        await unitOfWork.SaveChangesAsync(cancellationToken);

        if (request.InvoiceDocument is not null)
            await EmailClientAsync(invoice, request.InvoiceDocument, cancellationToken);

        await NotifyOwnerAsync(business, NotificationType.InvoiceSent, "Invoice sent",
            $"Invoice {invoice.InvoiceNumber} has been marked as sent.", invoice.Id, cancellationToken);

        return ApiResponse<InvoiceResponse>.Ok(InvoiceService.MapToResponse(invoice, null));
    }

    public async Task<ApiResponse<InvoiceResponse>> RecordPaymentAsync(long userId, long invoiceId, RecordInvoicePaymentRequest request, CancellationToken cancellationToken = default)
    {
        var (business, error) = await ResolveAsync<InvoiceResponse>(userId, OrgPermissionNames.Edit, cancellationToken);
        if (error is not null) return error;

        var invoice = await FindAsync(business.Id, invoiceId, cancellationToken);
        if (invoice is null) return NotFound();
        if (invoice.Status is InvoiceStatus.Paid or InvoiceStatus.Cancelled)
            return Bad("InvalidStatus", "Cannot record payment for a paid or cancelled invoice", nameof(invoice.Status));
        if (request.AmountPaid > invoice.BalanceRemaining)
            return Bad("OverPayment", "Amount paid exceeds the remaining balance", nameof(request.AmountPaid));

        invoice.AmountPaid += request.AmountPaid;
        invoice.BalanceRemaining = invoice.TotalAmount - invoice.AmountPaid;
        invoice.PaymentMethod = request.PaymentMethod;
        invoice.Status = invoice.BalanceRemaining == 0 ? InvoiceStatus.Paid : InvoiceStatus.PartiallyPaid;
        invoice.DateUpdated = DateTime.UtcNow;
        await unitOfWork.SaveChangesAsync(cancellationToken);

        var isPaid = invoice.Status == InvoiceStatus.Paid;
        await NotifyOwnerAsync(business,
            isPaid ? NotificationType.InvoicePaid : NotificationType.InvoiceSent,
            isPaid ? "Invoice fully paid" : "Invoice partial payment received",
            isPaid
                ? $"Invoice {invoice.InvoiceNumber} has been fully paid (₦{invoice.TotalAmount:N2})."
                : $"Invoice {invoice.InvoiceNumber}: ₦{request.AmountPaid:N2} received. Balance remaining: ₦{invoice.BalanceRemaining:N2}.",
            invoice.Id, cancellationToken);

        return ApiResponse<InvoiceResponse>.Ok(InvoiceService.MapToResponse(invoice, null));
    }

    public async Task<ApiResponse<InvoiceResponse>> CancelAsync(long userId, long invoiceId, CancellationToken cancellationToken = default)
    {
        var (business, error) = await ResolveAsync<InvoiceResponse>(userId, OrgPermissionNames.Edit, cancellationToken);
        if (error is not null) return error;

        var invoice = await FindAsync(business.Id, invoiceId, cancellationToken);
        if (invoice is null) return NotFound();
        if (invoice.Status is InvoiceStatus.Paid)
            return Bad("InvalidStatus", "Paid invoices cannot be cancelled", nameof(invoice.Status));

        invoice.Status = InvoiceStatus.Cancelled;
        invoice.DateUpdated = DateTime.UtcNow;
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return ApiResponse<InvoiceResponse>.Ok(InvoiceService.MapToResponse(invoice, null));
    }

    public async Task<ApiResponse<bool>> DeleteAsync(long userId, long invoiceId, CancellationToken cancellationToken = default)
    {
        var (business, error) = await ResolveAsync<bool>(userId, OrgPermissionNames.Delete, cancellationToken);
        if (error is not null) return error;

        var invoice = await unitOfWork.Query<Invoice>()
            .FirstOrDefaultAsync(x => x.Id == invoiceId && x.BusinessId == business.Id && !x.IsDeleted, cancellationToken);
        if (invoice is null)
            return ApiResponse<bool>.Failed(StatusCodes.Status404NotFound, "Invoice not found",
                [new ApiError("InvoiceNotFound", "No invoice found for this id", nameof(invoiceId))]);
        if (invoice.Status is InvoiceStatus.Paid)
            return ApiResponse<bool>.Failed(StatusCodes.Status400BadRequest, "Paid invoices cannot be deleted",
                [new ApiError("InvalidStatus", "Invoice is paid and cannot be deleted", nameof(invoice.Status))]);

        invoice.IsDeleted = true;
        invoice.DateUpdated = DateTime.UtcNow;
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return ApiResponse<bool>.Ok(true, "Invoice deleted successfully");
    }

    private IQueryable<Invoice> WithDetails() =>
        unitOfWork.Query<Invoice>()
            .Include(x => x.Client)
            .Include(x => x.InvoiceItems).ThenInclude(x => x.Product);

    private Task<Invoice?> FindAsync(long businessId, long invoiceId, CancellationToken cancellationToken) =>
        WithDetails().FirstOrDefaultAsync(x => x.Id == invoiceId && x.BusinessId == businessId && !x.IsDeleted, cancellationToken);

    /// <summary>The client must be one of this organization's people; every line needs words or a product.</summary>
    private async Task<ApiResponse<InvoiceResponse>?> ValidateAsync(
        long businessId, long? clientId, List<CreateInvoiceItemRequest> items, CancellationToken cancellationToken)
    {
        if (clientId.HasValue)
        {
            var clientOk = await unitOfWork.Query<OrgPerson>()
                .AnyAsync(x => x.Id == clientId.Value && x.BusinessId == businessId && !x.IsDeleted, cancellationToken);
            if (!clientOk)
                return ApiResponse<InvoiceResponse>.Failed(StatusCodes.Status404NotFound, "Client not found",
                    [new ApiError("ClientNotFound", "That client isn't in your organization", "clientId")]);
        }

        if (items.Any(i => !i.ProductId.HasValue && string.IsNullOrWhiteSpace(i.Description)))
            return Bad("DescriptionRequired", "Describe what each line is for", nameof(CreateInvoiceRequest.Items));

        // Organizations have no store, so products only make sense if they're the business's own.
        var productIds = items.Where(i => i.ProductId.HasValue).Select(i => i.ProductId!.Value).Distinct().ToList();
        if (productIds.Count > 0)
        {
            var found = await unitOfWork.Query<Product>()
                .Where(x => productIds.Contains(x.Id) && !x.IsDeleted && x.Store.BusinessId == businessId)
                .CountAsync(cancellationToken);
            if (found != productIds.Count)
                return Bad("ProductNotFound", "One or more products not found", nameof(CreateInvoiceRequest.Items));
        }

        return null;
    }

    private static List<InvoiceItem> BuildItems(IEnumerable<CreateInvoiceItemRequest> items) =>
        items.Select(i => new InvoiceItem
        {
            ProductId = i.ProductId,
            Description = string.IsNullOrWhiteSpace(i.Description) ? null : i.Description.Trim(),
            Quantity = i.Quantity,
            UnitPrice = i.UnitPrice,
            Discount = i.Discount,
            LineTotal = (i.Quantity * i.UnitPrice) - i.Discount,
            CreatedBy = SystemActor,
            DateCreated = DateTime.UtcNow,
            IsActive = true
        }).ToList();

    /// <summary>Invoice numbers are unique across the platform, so a business's carry a "B" prefix.</summary>
    private async Task<string> NextNumberAsync(long businessId, CancellationToken cancellationToken)
    {
        var count = await unitOfWork.Query<Invoice>().CountAsync(x => x.BusinessId == businessId, cancellationToken);
        return $"INV-B{businessId:D4}-{count + 1:D5}";
    }

    private async Task<(Business Business, ApiResponse<T>? Error)> ResolveAsync<T>(
        long userId, string permission, CancellationToken cancellationToken)
    {
        var business = await permissionAccess.ResolveBusinessAsync(userId, cancellationToken);
        if (business is null)
            return (null!, ApiResponse<T>.Failed(StatusCodes.Status404NotFound, "Organization not found",
                [new ApiError("BusinessNotFound", "No organization found for this user", null)]));

        if (!await permissionAccess.HasPermissionAsync(userId, business.Id, permission, cancellationToken))
            return (null!, ApiResponse<T>.Failed(StatusCodes.Status403Forbidden, "Permission denied",
                [new ApiError("PermissionDenied", $"Missing permission: {permission}", "permission")]));

        return (business, null);
    }

    private async Task NotifyOwnerAsync(
        Business business, NotificationType type, string title, string message, long invoiceId, CancellationToken cancellationToken)
    {
        await notificationService.CreateAsync(new CreateNotificationRequest
        {
            UserId = business.UserId,
            Type = type,
            Title = title,
            Message = message,
            ActionUrl = $"/invoice/{invoiceId}"
        }, cancellationToken);
    }

    /// <summary>Emails the invoice to the client when they have an address. Never fails the request.</summary>
    private async Task EmailClientAsync(Invoice invoice, IFormFile document, CancellationToken cancellationToken)
    {
        var client = invoice.Client;
        if (client is null || string.IsNullOrWhiteSpace(client.Email)) return;
        if (document.Length == 0 || document.Length > MaxFileSizeBytes) return;

        try
        {
            using var memoryStream = new MemoryStream();
            await document.CopyToAsync(memoryStream, cancellationToken);

            var message = EmailTemplates.InvoiceNotification(
                toEmail: client.Email,
                customerName: client.FullName,
                invoiceNumber: invoice.InvoiceNumber,
                totalAmount: invoice.TotalAmount,
                dueDate: invoice.DueDate,
                attachments:
                [
                    new EmailAttachment
                    {
                        Filename = string.IsNullOrWhiteSpace(document.FileName) ? $"Invoice_{invoice.InvoiceNumber}.pdf" : document.FileName,
                        Content = Convert.ToBase64String(memoryStream.ToArray()),
                        ContentType = document.ContentType ?? "application/pdf"
                    }
                ],
                options: emailOptions);

            await emailProvider.SendAsync(message, cancellationToken);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Could not email invoice {InvoiceNumber} to its client.", invoice.InvoiceNumber);
        }
    }

    private static ApiResponse<InvoiceResponse> NotFound() =>
        ApiResponse<InvoiceResponse>.Failed(StatusCodes.Status404NotFound, "Invoice not found",
            [new ApiError("InvoiceNotFound", "Invoice not found", "invoiceId")]);

    private static ApiResponse<InvoiceResponse> Bad(string code, string message, string field) =>
        ApiResponse<InvoiceResponse>.Failed(StatusCodes.Status400BadRequest, message,
            [new ApiError(code, message, field)]);
}
