using AutVent.CorePlatform.Api.Common;
using AutVent.CorePlatform.Api.Infrastructure;
using AutVent.CorePlatform.Api.Common.Cloudinary;
using AutVent.CorePlatform.Api.Common.Email;
using AutVent.CorePlatform.Api.Infrastructure.Email;
using AutVent.CorePlatform.Api.Services;

namespace AutVent.CorePlatform.Api;

public static class DependencyInjection
{
    public static IServiceCollection AddApiServices(this IServiceCollection services, IConfiguration configuration)
    {
        services.Configure<EmailOptions>(configuration.GetSection("Email"));
        services.Configure<AppOptions>(configuration.GetSection("App"));
        services.Configure<CloudinaryOptions>(configuration.GetSection("Cloudinary"));
        services.AddHttpContextAccessor();
        services.AddScoped<IAccessContext, AccessContext>();
        services.AddScoped<IImageService, CloudinaryImageService>();
        services.AddHttpClient(nameof(ResendEmailProvider));
        services.Configure<AutVent.CorePlatform.Api.Infrastructure.Payments.PaystackOptions>(
            configuration.GetSection(AutVent.CorePlatform.Api.Infrastructure.Payments.PaystackOptions.SectionName));
        services.AddHttpClient(nameof(AutVent.CorePlatform.Api.Infrastructure.Payments.PaystackClient), c => c.Timeout = TimeSpan.FromSeconds(20));
        services.AddScoped<AutVent.CorePlatform.Api.Infrastructure.Payments.IPaystackClient, AutVent.CorePlatform.Api.Infrastructure.Payments.PaystackClient>();
        services.AddTransient<ResendEmailProvider>();
        services.AddScoped<IEmailProvider, EmailProviderFactory>();
        services.AddSingleton<IEmailDeliveryRecorder, EmailDeliveryRecorder>();
        services.AddScoped<IJwtTokenService, JwtTokenService>();
        services.AddScoped<IOnboardingService, OnboardingService>();
        services.AddScoped<IOnboardingProgressService, OnboardingProgressService>();
        services.AddScoped<IReferralService, ReferralService>();
        services.AddScoped<IAuthenticationService, AuthenticationService>();
        services.AddScoped<IUserService, UserService>();
        services.AddScoped<IAdminUserService, AdminUserService>();
        services.AddScoped<IBusinessService, BusinessService>();
        services.AddScoped<IPermissionAccessService, PermissionAccessService>();
        services.AddScoped<IOrgService, OrgService>();
        services.AddScoped<IOrgEmailService, OrgEmailService>();
        services.AddSingleton<OrgEmailQueue>();
        services.AddSingleton<IOrgEmailQueue>(sp => sp.GetRequiredService<OrgEmailQueue>());
        services.AddHostedService<OrgEmailDispatcher>();
        services.AddHostedService<OrgEmailScheduler>();
        services.AddHostedService<PlanLifecycleScheduler>();
        services.AddHostedService<RestrictionExpiryScheduler>();
        services.AddScoped<IRestrictionService, RestrictionService>();
        services.AddScoped<ISupportChatService, SupportChatService>();
        services.AddSingleton<AutVent.CorePlatform.Api.Realtime.ISupportChatNotifier, AutVent.CorePlatform.Api.Realtime.SupportChatNotifier>();
        services.AddScoped<IAdminBusinessService, AdminBusinessService>();
        services.AddScoped<IAdminWorkspaceService, AdminWorkspaceService>();
        services.AddScoped<IAdminOperatorService, AdminOperatorService>();
        services.AddScoped<IAdminAccessService, AdminAccessService>();
        services.AddScoped<IAdminProtectionService, AdminProtectionService>();
        services.AddScoped<IOrgTransactionService, OrgTransactionService>();
        services.AddScoped<ISubscriptionExtensionService, SubscriptionExtensionService>();
        services.AddScoped<IAdminMerchantService, AdminMerchantService>();
        services.AddScoped<IStoreService, StoreService>();
        services.AddScoped<IBankAccountService, BankAccountService>();
        services.AddScoped<IReconciliationService, ReconciliationService>();
        services.AddScoped<IAdminBillingService, AdminBillingService>();
        services.AddScoped<IPlatformSettingsService, PlatformSettingsService>();
        services.AddScoped<IAdminActivityService, AdminActivityService>();
        services.AddScoped<IProductService, ProductService>();
        services.AddScoped<ICategoryService, CategoryService>();
        services.AddScoped<IStaffRangeService, StaffRangeService>();
        services.AddScoped<IBusinessIndustryService, BusinessIndustryService>();
        services.AddScoped<IProductCategoryService, ProductCategoryService>();
        services.AddScoped<ICustomerService, CustomerService>();
        services.AddScoped<ISupplierService, SupplierService>();
        services.AddScoped<IPosService, PosService>();
        services.AddScoped<IInventoryService, InventoryService>();
        services.AddScoped<IStockTransferService, StockTransferService>();
        services.AddScoped<IStaffService, StaffService>();
        services.AddScoped<IJoinLinkService, JoinLinkService>();
        services.AddScoped<IDonationLinkService, DonationLinkService>();
        services.AddScoped<IMetricsService, MetricsService>();
        services.AddScoped<ISupportService, SupportService>();
        services.AddScoped<IBillingService, BillingService>();
        services.AddScoped<ISubscriptionPlanService, SubscriptionPlanService>();
        services.AddScoped<IInvoiceService, InvoiceService>();
        services.AddScoped<IOrgInvoiceService, OrgInvoiceService>();
        services.AddScoped<INotificationService, NotificationService>();
        services.AddScoped<IAuditLogService, AuditLogService>();
        services.AddScoped<IWaitlistService, WaitlistService>();
        services.AddScoped<BusinessIndustrySeeder>();
        services.AddScoped<StaffRangeSeeder>();
        services.AddScoped<StoreCategorySeeder>();
        services.AddScoped<ProductCategorySeeder>();
        services.AddScoped<RoleSeeder>();
        services.AddScoped<PermissionSeeder>();
        services.AddScoped<AdminUserSeeder>();
        services.AddScoped<SubscriptionPlanSeeder>();
        return services;
    }
}
