using AutVent.CorePlatform.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace AutVent.CorePlatform.Infrastructure.Persistence;

public sealed class CorePlatformDbContext(DbContextOptions<CorePlatformDbContext> options) : DbContext(options)
{
    public DbSet<User> Users => Set<User>();
    public DbSet<Otp> Otps => Set<Otp>();
    public DbSet<Business> Businesses => Set<Business>();
    public DbSet<BusinessIndustry> BusinessIndustries => Set<BusinessIndustry>();
    public DbSet<StaffRange> StaffRanges => Set<StaffRange>();
    public DbSet<Store> Stores => Set<Store>();
    public DbSet<StoreCategory> StoreCategories => Set<StoreCategory>();
    public DbSet<Product> Products => Set<Product>();
    public DbSet<ProductCategory> ProductCategories => Set<ProductCategory>();
    public DbSet<BusinessProductCategory> BusinessProductCategories => Set<BusinessProductCategory>();
    public DbSet<Customer> Customers => Set<Customer>();
    public DbSet<Sale> Sales => Set<Sale>();
    public DbSet<SaleItem> SaleItems => Set<SaleItem>();
    public DbSet<PasswordResetToken> PasswordResetTokens => Set<PasswordResetToken>();
    public DbSet<RefreshToken> RefreshTokens => Set<RefreshToken>();
    public DbSet<SignInChallenge> SignInChallenges => Set<SignInChallenge>();
    public DbSet<InboundTransfer> InboundTransfers => Set<InboundTransfer>();
    public DbSet<OrgPayout> OrgPayouts => Set<OrgPayout>();
    public DbSet<ReferralRecord> ReferralRecords => Set<ReferralRecord>();
    public DbSet<Supplier> Suppliers => Set<Supplier>();
    public DbSet<StockTransfer> StockTransfers => Set<StockTransfer>();
    public DbSet<StockTransferItem> StockTransferItems => Set<StockTransferItem>();
    public DbSet<Role> Roles => Set<Role>();
    public DbSet<Permission> Permissions => Set<Permission>();
    public DbSet<RolePermission> RolePermissions => Set<RolePermission>();
    public DbSet<UserPermission> UserPermissions => Set<UserPermission>();
    public DbSet<Staff> Staff => Set<Staff>();
    public DbSet<StaffStoreAccess> StaffStoreAccess => Set<StaffStoreAccess>();
    public DbSet<SupportRequest> SupportRequests => Set<SupportRequest>();
    public DbSet<SubscriptionPlanDefinition> SubscriptionPlanDefinitions => Set<SubscriptionPlanDefinition>();
    public DbSet<BusinessSubscription> BusinessSubscriptions => Set<BusinessSubscription>();
    public DbSet<BillingSubscriptionTransaction> BillingSubscriptionTransactions => Set<BillingSubscriptionTransaction>();
    public DbSet<Invoice> Invoices => Set<Invoice>();
    public DbSet<InvoiceItem> InvoiceItems => Set<InvoiceItem>();
    public DbSet<Notification> Notifications => Set<Notification>();
    public DbSet<BusinessBankAccount> BusinessBankAccounts => Set<BusinessBankAccount>();
    public DbSet<AuditLog> AuditLogs => Set<AuditLog>();
    public DbSet<WaitlistEntry> WaitlistEntries => Set<WaitlistEntry>();
    public DbSet<OrgPerson> OrgPeople => Set<OrgPerson>();
    public DbSet<OrgUnit> OrgUnits => Set<OrgUnit>();
    public DbSet<OrgEvent> OrgEvents => Set<OrgEvent>();
    public DbSet<OrgAttendance> OrgAttendance => Set<OrgAttendance>();
    public DbSet<OrgEventAssignment> OrgEventAssignments => Set<OrgEventAssignment>();
    public DbSet<OrgUnitMembership> OrgUnitMemberships => Set<OrgUnitMembership>();
    public DbSet<OrgLedgerEntry> OrgLedgerEntries => Set<OrgLedgerEntry>();
    public DbSet<OrgProject> OrgProjects => Set<OrgProject>();
    public DbSet<OrgCustomField> OrgCustomFields => Set<OrgCustomField>();
    public DbSet<OrgAnnouncement> OrgAnnouncements => Set<OrgAnnouncement>();
    public DbSet<OrgEmailLog> OrgEmailLogs => Set<OrgEmailLog>();
    public DbSet<EmailDelivery> EmailDeliveries => Set<EmailDelivery>();
    public DbSet<EmailJobPause> EmailJobPauses => Set<EmailJobPause>();
    public DbSet<HeldEmail> HeldEmails => Set<HeldEmail>();
    public DbSet<TrialCoupon> TrialCoupons => Set<TrialCoupon>();
    public DbSet<TrialCouponRedemption> TrialCouponRedemptions => Set<TrialCouponRedemption>();
    public DbSet<StaffInvite> StaffInvites => Set<StaffInvite>();
    public DbSet<WorkspaceInviteLink> WorkspaceInviteLinks => Set<WorkspaceInviteLink>();
    public DbSet<WorkspaceJoinRequest> WorkspaceJoinRequests => Set<WorkspaceJoinRequest>();
    public DbSet<OrgDonationLink> OrgDonationLinks => Set<OrgDonationLink>();
    public DbSet<OrgDonation> OrgDonations => Set<OrgDonation>();
    public DbSet<BusinessShopSlug> BusinessShopSlugs => Set<BusinessShopSlug>();
    public DbSet<ShopOrder> ShopOrders => Set<ShopOrder>();
    public DbSet<ShopOrderItem> ShopOrderItems => Set<ShopOrderItem>();
    public DbSet<ShopDeliveryArea> ShopDeliveryAreas => Set<ShopDeliveryArea>();
    public DbSet<ShopDiscountCode> ShopDiscountCodes => Set<ShopDiscountCode>();
    public DbSet<SchoolProfile> SchoolProfiles => Set<SchoolProfile>();
    public DbSet<SchoolCampus> SchoolCampuses => Set<SchoolCampus>();
    public DbSet<SchoolDepartment> SchoolDepartments => Set<SchoolDepartment>();
    public DbSet<SchoolSubject> SchoolSubjects => Set<SchoolSubject>();
    public DbSet<SchoolClass> SchoolClasses => Set<SchoolClass>();
    public DbSet<SchoolClassSubject> SchoolClassSubjects => Set<SchoolClassSubject>();
    public DbSet<SchoolStudent> SchoolStudents => Set<SchoolStudent>();
    public DbSet<SchoolGuardian> SchoolGuardians => Set<SchoolGuardian>();
    public DbSet<SchoolStudentGuardian> SchoolStudentGuardians => Set<SchoolStudentGuardian>();
    public DbSet<SchoolPortalInvite> SchoolPortalInvites => Set<SchoolPortalInvite>();
    public DbSet<SchoolApprovalAction> SchoolApprovalActions => Set<SchoolApprovalAction>();
    public DbSet<SchoolCurriculum> SchoolCurriculums => Set<SchoolCurriculum>();
    public DbSet<SchoolQuestion> SchoolQuestions => Set<SchoolQuestion>();
    public DbSet<SchoolAssessment> SchoolAssessments => Set<SchoolAssessment>();
    public DbSet<SchoolAttempt> SchoolAttempts => Set<SchoolAttempt>();
    public DbSet<SchoolTutorial> SchoolTutorials => Set<SchoolTutorial>();
    public DbSet<SchoolReportCard> SchoolReportCards => Set<SchoolReportCard>();
    public DbSet<SchoolFeeItem> SchoolFeeItems => Set<SchoolFeeItem>();
    public DbSet<SchoolFeeBill> SchoolFeeBills => Set<SchoolFeeBill>();
    public DbSet<SchoolFeePayment> SchoolFeePayments => Set<SchoolFeePayment>();
    public DbSet<SchoolSalary> SchoolSalaries => Set<SchoolSalary>();
    public DbSet<SchoolPayrollRun> SchoolPayrollRuns => Set<SchoolPayrollRun>();
    public DbSet<SchoolPayslip> SchoolPayslips => Set<SchoolPayslip>();
    public DbSet<SchoolStaffPromotion> SchoolStaffPromotions => Set<SchoolStaffPromotion>();
    public DbSet<SchoolMessageThread> SchoolMessageThreads => Set<SchoolMessageThread>();
    public DbSet<SchoolMessage> SchoolMessages => Set<SchoolMessage>();
    public DbSet<EduExam> EduExams => Set<EduExam>();
    public DbSet<EduSubject> EduSubjects => Set<EduSubject>();
    public DbSet<EduExamSubject> EduExamSubjects => Set<EduExamSubject>();
    public DbSet<EduTopic> EduTopics => Set<EduTopic>();
    public DbSet<EduQuestion> EduQuestions => Set<EduQuestion>();
    public DbSet<EduProfile> EduProfiles => Set<EduProfile>();
    public DbSet<EduTutor> EduTutors => Set<EduTutor>();
    public DbSet<EduSession> EduSessions => Set<EduSession>();
    public DbSet<EduCourse> EduCourses => Set<EduCourse>();
    public DbSet<EduEnrollment> EduEnrollments => Set<EduEnrollment>();
    public DbSet<EduPracticeSet> EduPracticeSets => Set<EduPracticeSet>();
    public DbSet<EduCertificate> EduCertificates => Set<EduCertificate>();
    public DbSet<EduParentLink> EduParentLinks => Set<EduParentLink>();
    public DbSet<EduPayment> EduPayments => Set<EduPayment>();
    public DbSet<EduPayLink> EduPayLinks => Set<EduPayLink>();
    public DbSet<EduEarning> EduEarnings => Set<EduEarning>();
    public DbSet<EduBroadcast> EduBroadcasts => Set<EduBroadcast>();
    public DbSet<EduReview> EduReviews => Set<EduReview>();
    public DbSet<EduWithdrawal> EduWithdrawals => Set<EduWithdrawal>();
    public DbSet<EduPayoutAccount> EduPayoutAccounts => Set<EduPayoutAccount>();
    public DbSet<EduSeen> EduSeenRecords => Set<EduSeen>();
    public DbSet<EduQuestionReport> EduQuestionReports => Set<EduQuestionReport>();
    public DbSet<EduConversation> EduConversations => Set<EduConversation>();
    public DbSet<EduMessage> EduMessages => Set<EduMessage>();
    public DbSet<EduCounselRequest> EduCounselRequests => Set<EduCounselRequest>();
    public DbSet<EduCourseGuide> EduCourseGuides => Set<EduCourseGuide>();
    public DbSet<EduCourseGuideRequest> EduCourseGuideRequests => Set<EduCourseGuideRequest>();
    public DbSet<EduOrganisation> EduOrganisations => Set<EduOrganisation>();
    public DbSet<EduOrganisationMember> EduOrganisationMembers => Set<EduOrganisationMember>();
    public DbSet<EduOrganisationNotice> EduOrganisationNotices => Set<EduOrganisationNotice>();
    public DbSet<EduOrganisationInvite> EduOrganisationInvites => Set<EduOrganisationInvite>();
    public DbSet<EduOrganisationMessage> EduOrganisationMessages => Set<EduOrganisationMessage>();
    public DbSet<EduOrganisationStaff> EduOrganisationStaff => Set<EduOrganisationStaff>();
    public DbSet<StaffPermissionRestriction> StaffPermissionRestrictions => Set<StaffPermissionRestriction>();
    public DbSet<UserNotificationPreference> UserNotificationPreferences => Set<UserNotificationPreference>();
    public DbSet<PlatformSetting> PlatformSettings => Set<PlatformSetting>();
    public DbSet<SupportConversation> SupportConversations => Set<SupportConversation>();
    public DbSet<SupportMessage> SupportMessages => Set<SupportMessage>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<User>(entity =>
        {
            entity.Property(x => x.FullName).HasMaxLength(200).IsRequired();
            entity.Property(x => x.EmailAddress).HasMaxLength(200).IsRequired();
            entity.Property(x => x.PhoneNumber).HasMaxLength(20).IsRequired();
            entity.Property(x => x.Password).HasMaxLength(500).IsRequired();
            entity.Property(x => x.ReferralCode).HasMaxLength(50);
            entity.Property(x => x.ProfilePhotoUrl).HasMaxLength(1000);
            entity.Property(x => x.SignUpApp).HasMaxLength(20);
            entity.HasIndex(x => x.EmailAddress).IsUnique();
            entity.HasIndex(x => x.PhoneNumber).IsUnique();
            entity.HasIndex(x => x.ReferralCode).IsUnique();
            entity.HasOne(x => x.Role)
                  .WithMany()
                  .HasForeignKey(x => x.RoleId)
                  .OnDelete(DeleteBehavior.SetNull);
        });

        modelBuilder.Entity<Otp>(entity =>
        {
            entity.Property(x => x.Code).HasMaxLength(50).IsRequired();
            entity.Property(x => x.EmailAddress).HasMaxLength(200).IsRequired();
            entity.Property(x => x.PhoneNumber).HasMaxLength(20);
        });

        modelBuilder.Entity<Business>(entity =>
        {
            entity.Property(x => x.BusinessName).HasMaxLength(200).IsRequired();
            entity.Property(x => x.OrganizationType).HasConversion<string>().HasMaxLength(50).IsRequired();
            entity.Property(x => x.LogoUrl).HasMaxLength(1000);
            entity.Property(x => x.Email).HasMaxLength(200);
            entity.Property(x => x.PhoneNumber).HasMaxLength(20);
            entity.Property(x => x.Website).HasMaxLength(500);
            entity.Property(x => x.Category).HasMaxLength(120);
            entity.Property(x => x.Address).HasMaxLength(500);
            entity.Property(x => x.City).HasMaxLength(100);
            entity.Property(x => x.State).HasMaxLength(100);
            entity.Property(x => x.Country).HasMaxLength(100);
            entity.Property(x => x.AccessForce).HasMaxLength(32);
            entity.Property(x => x.RestrictionReason).HasMaxLength(500);
            entity.Property(x => x.ShopSlug).HasMaxLength(40);
            entity.HasIndex(x => x.ShopSlug).IsUnique().HasFilter("\"ShopSlug\" IS NOT NULL");
            entity.Property(x => x.ShopDescription).HasMaxLength(1000);
            entity.Property(x => x.ShopPickupNote).HasMaxLength(300);
            entity.Property(x => x.ShopSettlementBankCode).HasMaxLength(20);
            entity.Property(x => x.ShopSettlementBankName).HasMaxLength(120);
            entity.Property(x => x.ShopSettlementAccountNumber).HasMaxLength(20);
            entity.Property(x => x.ShopSettlementAccountName).HasMaxLength(200);
            entity.Property(x => x.PaystackSubaccountCode).HasMaxLength(60);
            entity.HasOne(x => x.ShopStore)
                .WithMany()
                .HasForeignKey(x => x.ShopStoreId)
                .OnDelete(DeleteBehavior.SetNull);

            entity.HasOne(x => x.User)
                .WithMany()
                .HasForeignKey(x => x.UserId)
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasOne(x => x.BusinessIndustry)
                .WithMany()
                .HasForeignKey(x => x.BusinessIndustryId)
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasOne(x => x.StaffRange)
                .WithMany(x => x.Businesses)
                .HasForeignKey(x => x.StaffRangeId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<StaffRange>(entity =>
        {
            entity.Property(x => x.Name).HasMaxLength(50).IsRequired();
            entity.HasIndex(x => x.Name).IsUnique();
        });

        modelBuilder.Entity<BusinessIndustry>(entity =>
        {
            entity.Property(x => x.Name).HasMaxLength(200).IsRequired();
            entity.HasIndex(x => x.Name).IsUnique();
        });

        modelBuilder.Entity<Store>(entity =>
        {
            entity.Property(x => x.Name).HasMaxLength(200).IsRequired();
            entity.Property(x => x.EmailAddress).HasMaxLength(200).IsRequired();
            entity.Property(x => x.PhoneNumber).HasMaxLength(20).IsRequired();
            entity.Property(x => x.Address).HasMaxLength(500);
            entity.Property(x => x.City).HasMaxLength(100);
            entity.Property(x => x.State).HasMaxLength(100);
            entity.Property(x => x.Country).HasMaxLength(100);

            entity.HasOne(x => x.StoreCategory)
                .WithMany()
                .HasForeignKey(x => x.StoreCategoryId)
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasOne(x => x.Business)
                .WithMany(x => x.Stores)
                .HasForeignKey(x => x.BusinessId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<StoreCategory>(entity =>
        {
            entity.Property(x => x.Name).HasMaxLength(200).IsRequired();
            entity.HasIndex(x => x.Name).IsUnique();
        });

        modelBuilder.Entity<Product>(entity =>
        {
            entity.Property(x => x.Name).HasMaxLength(200).IsRequired();
            entity.Property(x => x.Price).HasMaxLength(50).IsRequired();
            entity.Property(x => x.Description).HasMaxLength(1000);
            entity.Property(x => x.Sku).HasMaxLength(100);
            entity.Property(x => x.Barcode).HasMaxLength(100);
            entity.Property(x => x.CostPrice).HasMaxLength(50);
            entity.Property(x => x.CompareAtPrice).HasMaxLength(50);
            entity.Property(x => x.ProductImagesJson);
            entity.Property(x => x.ProductVariantsJson);
            entity.Property(x => x.TagsJson);

            entity.HasOne<Supplier>(x => x.Supplier)
                .WithMany()
                .HasForeignKey(x => x.SupplierId)
                .IsRequired(false)
                .OnDelete(DeleteBehavior.SetNull);

            entity.HasOne(x => x.ProductCategory)
                .WithMany()
                .HasForeignKey(x => x.ProductCategoryId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<ProductCategory>(entity =>
        {
            entity.Property(x => x.Name).HasMaxLength(200).IsRequired();
            // Name is globally unique across the catalog
            entity.HasIndex(x => x.Name).IsUnique();

            entity.HasOne(x => x.CreatedByBusiness)
                .WithMany()
                .HasForeignKey(x => x.CreatedByBusinessId)
                .IsRequired(false)
                .OnDelete(DeleteBehavior.SetNull);
        });

        modelBuilder.Entity<BusinessProductCategory>(entity =>
        {
            // One business-category pair per business
            entity.HasIndex(x => new { x.BusinessId, x.ProductCategoryId }).IsUnique();

            entity.HasOne(x => x.Business)
                .WithMany()
                .HasForeignKey(x => x.BusinessId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(x => x.ProductCategory)
                .WithMany(x => x.BusinessMappings)
                .HasForeignKey(x => x.ProductCategoryId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<PasswordResetToken>(entity =>
        {
            entity.Property(x => x.Token).HasMaxLength(500).IsRequired();
            entity.HasIndex(x => x.Token).IsUnique();

            entity.HasOne(x => x.User)
                .WithMany()
                .HasForeignKey(x => x.UserId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<Customer>(entity =>
        {
            entity.Property(x => x.FullName).HasMaxLength(200).IsRequired();
            entity.Property(x => x.PhoneNumber).HasMaxLength(20).IsRequired();
            entity.Property(x => x.Email).HasMaxLength(200);
            entity.Property(x => x.Address).HasMaxLength(500);
            entity.HasIndex(x => new { x.PhoneNumber, x.StoreId }).IsUnique();
            entity.HasIndex(x => new { x.Email, x.StoreId }).IsUnique();

            entity.HasOne(x => x.Store)
                .WithMany()
                .HasForeignKey(x => x.StoreId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<Sale>(entity =>
        {
            entity.Property(x => x.SaleNumber).HasMaxLength(100).IsRequired();
            entity.Property(x => x.PaymentMethod).HasConversion<string>().HasMaxLength(50).IsRequired();
            entity.Property(x => x.Status).HasConversion<string>().HasMaxLength(20).IsRequired();
            entity.Property(x => x.DiscountType).HasConversion<string>().HasMaxLength(20);
            entity.Property(x => x.Notes).HasMaxLength(500);
            entity.HasIndex(x => x.SaleNumber).IsUnique();

            entity.HasOne(x => x.Store)
                .WithMany()
                .HasForeignKey(x => x.StoreId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(x => x.Customer)
                .WithMany()
                .HasForeignKey(x => x.CustomerId)
                .OnDelete(DeleteBehavior.SetNull);

            entity.HasOne(x => x.Staff)
                .WithMany()
                .HasForeignKey(x => x.StaffId)
                .OnDelete(DeleteBehavior.SetNull);
        });

        modelBuilder.Entity<SaleItem>(entity =>
        {
            entity.HasOne(x => x.Sale)
                .WithMany(x => x.SaleItems)
                .HasForeignKey(x => x.SaleId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(x => x.Product)
                .WithMany()
                .HasForeignKey(x => x.ProductId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<Invoice>(entity =>
        {
            entity.Property(x => x.InvoiceNumber).HasMaxLength(100).IsRequired();
            entity.Property(x => x.PaymentTerms).HasConversion<string>().HasMaxLength(20).IsRequired();
            entity.Property(x => x.PaymentMethod).HasConversion<string>().HasMaxLength(50).IsRequired();
            entity.Property(x => x.Status).HasConversion<string>().HasMaxLength(20).IsRequired();
            entity.Property(x => x.DiscountType).HasConversion<string>().HasMaxLength(20);
            entity.Property(x => x.VatRate).HasColumnType("decimal(5,2)");
            entity.Property(x => x.Notes).HasMaxLength(500);
            entity.HasIndex(x => x.InvoiceNumber).IsUnique();

            entity.HasOne(x => x.Store)
                .WithMany()
                .HasForeignKey(x => x.StoreId)
                .IsRequired(false)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(x => x.Business)
                .WithMany()
                .HasForeignKey(x => x.BusinessId)
                .IsRequired(false)
                .OnDelete(DeleteBehavior.Cascade);
            entity.HasIndex(x => x.BusinessId);

            entity.HasOne(x => x.Customer)
                .WithMany()
                .HasForeignKey(x => x.CustomerId)
                .OnDelete(DeleteBehavior.SetNull);

            entity.HasOne(x => x.Client)
                .WithMany()
                .HasForeignKey(x => x.ClientId)
                .IsRequired(false)
                .OnDelete(DeleteBehavior.SetNull);
        });

        modelBuilder.Entity<InvoiceItem>(entity =>
        {
            entity.HasOne(x => x.Invoice)
                .WithMany(x => x.InvoiceItems)
                .HasForeignKey(x => x.InvoiceId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(x => x.Product)
                .WithMany()
                .HasForeignKey(x => x.ProductId)
                .IsRequired(false)
                .OnDelete(DeleteBehavior.Restrict);

            entity.Property(x => x.Description).HasMaxLength(300);
        });

        modelBuilder.Entity<BusinessBankAccount>(entity =>
        {
            entity.Property(x => x.BankName).HasMaxLength(200).IsRequired();
            entity.Property(x => x.AccountNumber).HasMaxLength(50).IsRequired();
            entity.Property(x => x.AccountName).HasMaxLength(200).IsRequired();
            entity.Property(x => x.SortCode).HasMaxLength(50);

            entity.HasOne(x => x.Business)
                .WithMany()
                .HasForeignKey(x => x.BusinessId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(x => x.Unit)
                .WithMany()
                .HasForeignKey(x => x.UnitId)
                .OnDelete(DeleteBehavior.SetNull);

            entity.HasOne(x => x.Event)
                .WithMany()
                .HasForeignKey(x => x.EventId)
                .OnDelete(DeleteBehavior.SetNull);

            entity.HasIndex(x => new { x.BusinessId, x.UnitId });
            entity.HasIndex(x => new { x.BusinessId, x.EventId });
        });

        ConfigureBaseEntityProperties(modelBuilder);

        modelBuilder.Entity<Notification>(entity =>
        {
            entity.Property(x => x.Type).HasConversion<string>().HasMaxLength(50).IsRequired();
            entity.Property(x => x.Channel).HasConversion<string>().HasMaxLength(20).IsRequired();
            entity.Property(x => x.Title).HasMaxLength(200).IsRequired();
            entity.Property(x => x.Message).HasMaxLength(1000).IsRequired();
            entity.Property(x => x.ActionUrl).HasMaxLength(500);
            entity.HasIndex(x => new { x.UserId, x.IsRead });
            entity.HasIndex(x => new { x.UserId, x.StoreId, x.IsRead });

            entity.HasOne(x => x.User)
                .WithMany()
                .HasForeignKey(x => x.UserId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(x => x.Business)
                .WithMany()
                .HasForeignKey(x => x.BusinessId)
                .OnDelete(DeleteBehavior.SetNull);

            entity.HasOne(x => x.Store)
                .WithMany()
                .HasForeignKey(x => x.StoreId)
                .OnDelete(DeleteBehavior.SetNull);
        });

        modelBuilder.Entity<ReferralRecord>(entity =>
        {
            entity.Property(x => x.ReferralCode).HasMaxLength(50).IsRequired();
            entity.HasIndex(x => new { x.ReferrerId, x.ReferredUserId }).IsUnique();

            entity.HasOne(x => x.Referrer)
                .WithMany()
                .HasForeignKey(x => x.ReferrerId)
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasOne(x => x.ReferredUser)
                .WithMany()
                .HasForeignKey(x => x.ReferredUserId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<RefreshToken>(entity =>
        {
            entity.Property(x => x.Token).HasMaxLength(200).IsRequired();

            entity.HasOne(x => x.User)
                .WithMany()
                .HasForeignKey(x => x.UserId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<SignInChallenge>(entity =>
        {
            entity.Property(x => x.TokenHash).HasMaxLength(200).IsRequired();
            entity.Property(x => x.CodeHash).HasMaxLength(200).IsRequired();
            entity.HasIndex(x => x.TokenHash).IsUnique();

            entity.HasOne(x => x.User)
                .WithMany()
                .HasForeignKey(x => x.UserId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<InboundTransfer>(entity =>
        {
            entity.Property(x => x.Reference).HasMaxLength(100).IsRequired();
            entity.Property(x => x.AccountNumber).HasMaxLength(30).IsRequired();
            entity.Property(x => x.Amount).HasColumnType("decimal(18,2)");
            entity.Property(x => x.Fee).HasColumnType("decimal(18,2)");
            entity.Property(x => x.NetAmount).HasColumnType("decimal(18,2)");
            entity.Property(x => x.Currency).HasMaxLength(10).IsRequired();
            entity.Property(x => x.Channel).HasMaxLength(50);
            entity.Property(x => x.SenderName).HasMaxLength(200);
            entity.Property(x => x.SenderBank).HasMaxLength(200);
            entity.Property(x => x.SenderAccountNumber).HasMaxLength(30);
            entity.Property(x => x.Note).HasMaxLength(500);
            entity.HasIndex(x => x.Reference).IsUnique();
            entity.HasIndex(x => new { x.Status, x.ReceivedAtUtc });
            entity.HasIndex(x => x.BusinessId);

            entity.HasOne(x => x.Business).WithMany().HasForeignKey(x => x.BusinessId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne(x => x.BankAccount).WithMany().HasForeignKey(x => x.BankAccountId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne(x => x.LedgerEntry).WithMany().HasForeignKey(x => x.LedgerEntryId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<OrgPayout>(entity =>
        {
            entity.Property(x => x.BankName).HasMaxLength(200).IsRequired();
            entity.Property(x => x.BankCode).HasMaxLength(20).IsRequired();
            entity.Property(x => x.AccountNumber).HasMaxLength(30).IsRequired();
            entity.Property(x => x.AccountName).HasMaxLength(200).IsRequired();
            entity.Property(x => x.Amount).HasColumnType("decimal(18,2)");
            entity.Property(x => x.Fee).HasColumnType("decimal(18,2)");
            entity.Property(x => x.Currency).HasMaxLength(10).IsRequired();
            entity.Property(x => x.Reference).HasMaxLength(60).IsRequired();
            entity.Property(x => x.RecipientCode).HasMaxLength(60);
            entity.Property(x => x.TransferCode).HasMaxLength(60);
            entity.Property(x => x.FailureReason).HasMaxLength(500);
            entity.Property(x => x.Note).HasMaxLength(500);
            entity.HasIndex(x => x.Reference).IsUnique();
            entity.HasIndex(x => new { x.BusinessId, x.Status });

            entity.HasOne(x => x.Business).WithMany().HasForeignKey(x => x.BusinessId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne(x => x.BankAccount).WithMany().HasForeignKey(x => x.BankAccountId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<StockTransfer>(entity =>
        {
            entity.Property(x => x.TransferNumber).HasMaxLength(50).IsRequired();
            entity.Property(x => x.Notes).HasMaxLength(500);

            entity.HasOne(x => x.SourceStore)
                .WithMany()
                .HasForeignKey(x => x.SourceStoreId)
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasOne(x => x.DestinationStore)
                .WithMany()
                .HasForeignKey(x => x.DestinationStoreId)
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasMany(x => x.Items)
                .WithOne(x => x.StockTransfer)
                .HasForeignKey(x => x.StockTransferId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<StockTransferItem>(entity =>
        {
            entity.Property(x => x.Notes).HasMaxLength(500);

            entity.HasOne(x => x.SourceProduct)
                .WithMany()
                .HasForeignKey(x => x.SourceProductId)
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasOne(x => x.DestinationProduct)
                .WithMany()
                .HasForeignKey(x => x.DestinationProductId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<Role>(entity =>
        {
            entity.ToTable("Roles");
            entity.Property(x => x.Name).HasMaxLength(100).IsRequired();
            entity.Property(x => x.Description).HasMaxLength(300);
            // System role names are unique; each workspace's own role names are unique within it.
            entity.HasIndex(x => x.Name).IsUnique().HasFilter("\"BusinessId\" IS NULL");
            entity.HasIndex(x => new { x.BusinessId, x.Name }).IsUnique().HasFilter("\"BusinessId\" IS NOT NULL AND \"IsDeleted\" = false");
            entity.HasOne(x => x.Business)
                .WithMany()
                .HasForeignKey(x => x.BusinessId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<StaffPermissionRestriction>(entity =>
        {
            entity.HasIndex(x => new { x.StaffId, x.PermissionId }).IsUnique();
            entity.HasOne(x => x.Staff)
                .WithMany()
                .HasForeignKey(x => x.StaffId)
                .OnDelete(DeleteBehavior.Cascade);
            entity.HasOne(x => x.Permission)
                .WithMany()
                .HasForeignKey(x => x.PermissionId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<Permission>(entity =>
        {
            entity.Property(x => x.Name).HasMaxLength(100).IsRequired();
            entity.Property(x => x.Description).HasMaxLength(300);
            entity.Property(x => x.Group).HasMaxLength(100).IsRequired();
            entity.HasIndex(x => x.Name).IsUnique();
        });

        modelBuilder.Entity<RolePermission>(entity =>
        {
            entity.HasOne(x => x.Role)
                .WithMany(x => x.RolePermissions)
                .HasForeignKey(x => x.RoleId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(x => x.Permission)
                .WithMany(x => x.RolePermissions)
                .HasForeignKey(x => x.PermissionId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasIndex(x => new { x.RoleId, x.PermissionId }).IsUnique();
        });

        modelBuilder.Entity<UserPermission>(entity =>
        {
            entity.HasOne(x => x.User)
                .WithMany()
                .HasForeignKey(x => x.UserId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(x => x.Permission)
                .WithMany()
                .HasForeignKey(x => x.PermissionId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasIndex(x => new { x.UserId, x.PermissionId }).IsUnique();
        });

        modelBuilder.Entity<Staff>(entity =>
        {
            entity.Property(x => x.RestrictionMode).HasMaxLength(20);
            entity.Property(x => x.RestrictionReason).HasMaxLength(500);
            entity.Property(x => x.FullName).HasMaxLength(200).IsRequired();
            entity.Property(x => x.EmailAddress).HasMaxLength(200).IsRequired();
            entity.Property(x => x.PhoneNumber).HasMaxLength(20);
            entity.Property(x => x.Notes).HasMaxLength(500);
            entity.Property(x => x.InviteStatus).HasMaxLength(50).IsRequired();
            entity.Property(x => x.JobTitle).HasMaxLength(120);

            // Departments and managers are soft-deleted; the services clear these links when they go.
            entity.HasOne(x => x.Department)
                .WithMany()
                .HasForeignKey(x => x.DepartmentId)
                .OnDelete(DeleteBehavior.SetNull);

            entity.HasOne(x => x.Manager)
                .WithMany()
                .HasForeignKey(x => x.ManagerId)
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasOne(x => x.Business)
                .WithMany()
                .HasForeignKey(x => x.BusinessId)
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasOne(x => x.Role)
                .WithMany(x => x.StaffMembers)
                .HasForeignKey(x => x.RoleId)
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasOne(x => x.User)
                .WithMany()
                .HasForeignKey(x => x.UserId)
                .OnDelete(DeleteBehavior.SetNull);

            entity.HasMany(x => x.StoreAccess)
                .WithOne(x => x.Staff)
                .HasForeignKey(x => x.StaffId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasMany(x => x.Invites)
                .WithOne(x => x.Staff)
                .HasForeignKey(x => x.StaffId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<StaffInvite>(entity =>
        {
            entity.Property(x => x.Token).HasMaxLength(128).IsRequired();
            entity.Property(x => x.EmailAddress).HasMaxLength(200).IsRequired();
            entity.HasIndex(x => x.Token).IsUnique();
            entity.HasOne(x => x.Business)
                .WithMany()
                .HasForeignKey(x => x.BusinessId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<WorkspaceInviteLink>(entity =>
        {
            entity.Property(x => x.Token).HasMaxLength(128).IsRequired();
            entity.Property(x => x.Title).HasMaxLength(150).IsRequired();
            entity.Property(x => x.Description).HasMaxLength(1000);
            entity.Property(x => x.Currency).HasMaxLength(3);
            entity.Property(x => x.FeeAmount).HasPrecision(18, 2);
            entity.Property(x => x.CustomFieldsJson).HasColumnType("text");
            entity.HasIndex(x => x.Token).IsUnique();
            entity.HasOne(x => x.Role)
                .WithMany()
                .HasForeignKey(x => x.RoleId)
                .OnDelete(DeleteBehavior.SetNull);
            entity.HasIndex(x => x.BusinessId);
            entity.HasOne(x => x.Business)
                .WithMany()
                .HasForeignKey(x => x.BusinessId)
                .OnDelete(DeleteBehavior.Cascade);
            entity.HasOne(x => x.Unit)
                .WithMany()
                .HasForeignKey(x => x.UnitId)
                .OnDelete(DeleteBehavior.SetNull);
        });

        modelBuilder.Entity<OrgDonationLink>(entity =>
        {
            entity.Property(x => x.Token).HasMaxLength(64).IsRequired();
            entity.Property(x => x.Title).HasMaxLength(150).IsRequired();
            entity.Property(x => x.Description).HasMaxLength(2000);
            entity.Property(x => x.Currency).HasMaxLength(3);
            entity.Property(x => x.FixedAmount).HasPrecision(18, 2);
            entity.Property(x => x.GoalAmount).HasPrecision(18, 2);
            entity.Property(x => x.SuggestedAmounts).HasMaxLength(200);
            entity.HasIndex(x => x.Token).IsUnique();
            entity.HasIndex(x => x.BusinessId);
            entity.HasOne(x => x.Business).WithMany().HasForeignKey(x => x.BusinessId).OnDelete(DeleteBehavior.Cascade);
            entity.HasOne(x => x.Unit).WithMany().HasForeignKey(x => x.UnitId).OnDelete(DeleteBehavior.SetNull);
        });

        modelBuilder.Entity<OrgDonation>(entity =>
        {
            entity.Property(x => x.DonorName).HasMaxLength(200).IsRequired();
            entity.Property(x => x.DonorEmail).HasMaxLength(200).IsRequired();
            entity.Property(x => x.DonorPhone).HasMaxLength(40);
            entity.Property(x => x.Message).HasMaxLength(500);
            entity.Property(x => x.Currency).HasMaxLength(3);
            entity.Property(x => x.Amount).HasPrecision(18, 2);
            entity.Property(x => x.PaymentReference).HasMaxLength(100).IsRequired();
            entity.HasIndex(x => x.PaymentReference).IsUnique();
            entity.HasIndex(x => new { x.LinkId, x.Status });
            entity.HasOne(x => x.Link).WithMany(x => x.Donations).HasForeignKey(x => x.LinkId).OnDelete(DeleteBehavior.Cascade);
            entity.HasOne(x => x.Business).WithMany().HasForeignKey(x => x.BusinessId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<BusinessShopSlug>(entity =>
        {
            entity.Property(x => x.Slug).HasMaxLength(40).IsRequired();
            entity.HasIndex(x => x.Slug).IsUnique();
            entity.HasOne(x => x.Business).WithMany().HasForeignKey(x => x.BusinessId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<ShopDeliveryArea>(entity =>
        {
            entity.Property(x => x.Name).HasMaxLength(80).IsRequired();
            entity.Property(x => x.Fee).HasPrecision(18, 2);
            entity.HasIndex(x => x.BusinessId);
            entity.HasOne(x => x.Business).WithMany().HasForeignKey(x => x.BusinessId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<ShopDiscountCode>(entity =>
        {
            entity.Property(x => x.Code).HasMaxLength(24).IsRequired();
            entity.Property(x => x.Type).HasConversion<string>().HasMaxLength(16);
            entity.Property(x => x.Value).HasPrecision(18, 2);
            entity.Property(x => x.MinimumOrder).HasPrecision(18, 2);
            entity.HasIndex(x => new { x.BusinessId, x.Code }).IsUnique().HasFilter("NOT \"IsDeleted\"");
            entity.HasOne(x => x.Business).WithMany().HasForeignKey(x => x.BusinessId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<ShopOrder>(entity =>
        {
            entity.Property(x => x.DiscountCode).HasMaxLength(24);
            entity.Property(x => x.DiscountAmount).HasPrecision(18, 2);
            entity.Property(x => x.DeliveryMethod).HasConversion<string>().HasMaxLength(16);
            entity.Property(x => x.DeliveryArea).HasMaxLength(80);
            entity.Property(x => x.DeliveryFee).HasPrecision(18, 2);
            entity.HasOne(x => x.Discount).WithMany().HasForeignKey(x => x.DiscountCodeId).OnDelete(DeleteBehavior.SetNull);
            entity.Property(x => x.Reference).HasMaxLength(100).IsRequired();
            entity.HasIndex(x => x.Reference).IsUnique();
            entity.HasIndex(x => new { x.BusinessId, x.Status });
            entity.Property(x => x.CustomerName).HasMaxLength(200).IsRequired();
            entity.Property(x => x.CustomerEmail).HasMaxLength(200).IsRequired();
            entity.Property(x => x.CustomerPhone).HasMaxLength(40).IsRequired();
            entity.Property(x => x.CustomerAddress).HasMaxLength(500);
            entity.Property(x => x.CustomerNote).HasMaxLength(500);
            entity.Property(x => x.SubTotal).HasPrecision(18, 2);
            entity.Property(x => x.Total).HasPrecision(18, 2);
            entity.Property(x => x.AutVentFee).HasPrecision(18, 2);
            entity.Property(x => x.Currency).HasMaxLength(3);
            entity.Property(x => x.PaystackSubaccountCode).HasMaxLength(60);
            entity.Property(x => x.PaymentChannel).HasMaxLength(40);
            entity.Property(x => x.StatusNote).HasMaxLength(500);
            entity.Property(x => x.Status).HasConversion<string>().HasMaxLength(32);
            entity.HasIndex(x => x.SaleId).IsUnique().HasFilter("\"SaleId\" IS NOT NULL");
            entity.HasOne(x => x.Business).WithMany().HasForeignKey(x => x.BusinessId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne(x => x.Store).WithMany().HasForeignKey(x => x.StoreId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne(x => x.Sale).WithMany().HasForeignKey(x => x.SaleId).OnDelete(DeleteBehavior.SetNull);
        });

        modelBuilder.Entity<ShopOrderItem>(entity =>
        {
            entity.Property(x => x.ProductName).HasMaxLength(200).IsRequired();
            entity.Property(x => x.UnitPrice).HasPrecision(18, 2);
            entity.Property(x => x.LineTotal).HasPrecision(18, 2);
            entity.HasOne(x => x.ShopOrder).WithMany(x => x.Items).HasForeignKey(x => x.ShopOrderId).OnDelete(DeleteBehavior.Cascade);
            entity.HasOne(x => x.Product).WithMany().HasForeignKey(x => x.ProductId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<WorkspaceJoinRequest>(entity =>
        {
            entity.Property(x => x.FullName).HasMaxLength(200).IsRequired();
            entity.Property(x => x.EmailAddress).HasMaxLength(200).IsRequired();
            entity.Property(x => x.PhoneNumber).HasMaxLength(20);
            entity.Property(x => x.PaymentReference).HasMaxLength(100);
            entity.Property(x => x.AmountPaid).HasPrecision(18, 2);
            entity.Property(x => x.AnswersJson).HasColumnType("text");
            entity.HasIndex(x => x.PaymentReference).IsUnique();
            entity.HasIndex(x => new { x.LinkId, x.EmailAddress });
            entity.HasOne(x => x.Link)
                .WithMany(x => x.Requests)
                .HasForeignKey(x => x.LinkId)
                .OnDelete(DeleteBehavior.Cascade);
            entity.HasOne(x => x.Business)
                .WithMany()
                .HasForeignKey(x => x.BusinessId)
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasOne(x => x.Person)
                .WithMany()
                .HasForeignKey(x => x.PersonId)
                .OnDelete(DeleteBehavior.SetNull);
        });

        modelBuilder.Entity<StaffStoreAccess>(entity =>
        {
            entity.HasOne(x => x.Store)
                .WithMany()
                .HasForeignKey(x => x.StoreId)
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasIndex(x => new { x.StaffId, x.StoreId }).IsUnique();
        });

        modelBuilder.Entity<SupportRequest>(entity =>
        {
            entity.Property(x => x.FullName).HasMaxLength(200).IsRequired();
            entity.Property(x => x.Email).HasMaxLength(200).IsRequired();
            entity.Property(x => x.Message).HasMaxLength(2000).IsRequired();
        });

        modelBuilder.Entity<Supplier>(entity =>
        {
            entity.Property(x => x.Name).HasMaxLength(200).IsRequired();
            entity.Property(x => x.ContactEmail).HasMaxLength(200);
            entity.Property(x => x.ContactPhone).HasMaxLength(30);
        });

        modelBuilder.Entity<SubscriptionPlanDefinition>(entity =>
        {
            entity.Property(x => x.Plan).HasMaxLength(50).IsRequired();
            entity.Property(x => x.Name).HasMaxLength(100).IsRequired();
            entity.Property(x => x.Description).HasMaxLength(500);
            entity.Property(x => x.MonthlyPrice).HasColumnType("decimal(18,2)");
            entity.Property(x => x.AnnualPrice).HasColumnType("decimal(18,2)");
            entity.HasIndex(x => x.Plan).IsUnique();
        });

        modelBuilder.Entity<BusinessSubscription>(entity =>
        {
            entity.Property(x => x.Status).HasConversion<string>().HasMaxLength(50).IsRequired();

            entity.HasOne(x => x.Business)
                .WithMany()
                .HasForeignKey(x => x.BusinessId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(x => x.SubscriptionPlan)
                .WithMany()
                .HasForeignKey(x => x.SubscriptionPlanId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<BillingSubscriptionTransaction>(entity =>
        {
            entity.Property(x => x.TransactionReference).HasMaxLength(100).IsRequired();
            entity.Property(x => x.ProviderReference).HasMaxLength(100);
            entity.Property(x => x.Amount).HasColumnType("decimal(18,2)").IsRequired();
            entity.Property(x => x.Currency).HasMaxLength(10).IsRequired();
            entity.Property(x => x.BillingCycle).HasConversion<string>().HasMaxLength(20).IsRequired();
            entity.Property(x => x.VerificationStatus).HasConversion<string>().HasMaxLength(50).IsRequired();
            entity.Property(x => x.FailureReason).HasMaxLength(500);
            entity.Property(x => x.PlanChange).HasMaxLength(20);

            entity.HasIndex(x => x.TransactionReference).IsUnique();

            entity.HasOne(x => x.Business)
                .WithMany()
                .HasForeignKey(x => x.BusinessId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(x => x.SubscriptionPlan)
                .WithMany()
                .HasForeignKey(x => x.SubscriptionPlanId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<AuditLog>(entity =>
        {
            entity.Property(x => x.EntityType).HasMaxLength(100).IsRequired();
            entity.Property(x => x.Description).HasMaxLength(1000).IsRequired();
            entity.Property(x => x.IpAddress).HasMaxLength(50);
            entity.HasOne(x => x.User)
                  .WithMany()
                  .HasForeignKey(x => x.UserId)
                  .OnDelete(DeleteBehavior.Restrict);
            entity.HasOne(x => x.Business)
                  .WithMany()
                  .HasForeignKey(x => x.BusinessId)
                  .OnDelete(DeleteBehavior.SetNull);
        });

        SchoolModelConfiguration.Configure(modelBuilder);
        EduModelConfiguration.Configure(modelBuilder);
        base.OnModelCreating(modelBuilder);
        ConfigureWaitlistEntry(modelBuilder);
        ConfigureOrgEntities(modelBuilder);
    }

    private static void ConfigureOrgEntities(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<OrgPerson>(entity =>
        {
            entity.Property(x => x.FullName).HasMaxLength(200).IsRequired();
            entity.Property(x => x.Email).HasMaxLength(200);
            entity.Property(x => x.Phone).HasMaxLength(40);
            entity.Property(x => x.Tags).HasMaxLength(500);
            entity.Property(x => x.Notes).HasMaxLength(2000);
            entity.Property(x => x.Title).HasMaxLength(100);
            entity.Property(x => x.Occupation).HasMaxLength(150);
            entity.Property(x => x.Address).HasMaxLength(500);
            entity.Property(x => x.CustomFieldsJson).HasMaxLength(8000);
            entity.HasIndex(x => new { x.BusinessId, x.Role });
            entity.HasOne(x => x.Business).WithMany().HasForeignKey(x => x.BusinessId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<OrgUnit>(entity =>
        {
            entity.Property(x => x.Name).HasMaxLength(200).IsRequired();
            entity.Property(x => x.Description).HasMaxLength(1000);
            entity.HasIndex(x => new { x.BusinessId, x.Kind });
            entity.HasOne(x => x.Business).WithMany().HasForeignKey(x => x.BusinessId).OnDelete(DeleteBehavior.Cascade);
            entity.HasOne(x => x.HeadStaff).WithMany().HasForeignKey(x => x.HeadStaffId).OnDelete(DeleteBehavior.SetNull);
        });

        modelBuilder.Entity<OrgEvent>(entity =>
        {
            entity.Property(x => x.Title).HasMaxLength(200).IsRequired();
            entity.Property(x => x.Location).HasMaxLength(300);
            entity.Property(x => x.Notes).HasMaxLength(2000);
            entity.Property(x => x.MeetingUrl).HasMaxLength(500);
            entity.Property(x => x.RecipientPersonIds).HasMaxLength(4000);
            entity.Property(x => x.RecipientStaffIds).HasMaxLength(4000);
            entity.HasIndex(x => new { x.BusinessId, x.Kind, x.StartsAtUtc });
            entity.HasOne(x => x.Business).WithMany().HasForeignKey(x => x.BusinessId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<OrgAttendance>(entity =>
        {
            entity.Property(x => x.Notes).HasMaxLength(500);
            entity.HasIndex(x => new { x.EventId, x.PersonId }).IsUnique();
            entity.HasOne(x => x.Business).WithMany().HasForeignKey(x => x.BusinessId).OnDelete(DeleteBehavior.Cascade);
            entity.HasOne(x => x.Event).WithMany(x => x.Attendance).HasForeignKey(x => x.EventId).OnDelete(DeleteBehavior.Cascade);
            entity.HasOne(x => x.Person).WithMany().HasForeignKey(x => x.PersonId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<OrgEventAssignment>(entity =>
        {
            entity.Property(x => x.Duty).HasMaxLength(120);
            entity.Property(x => x.Notes).HasMaxLength(500);
            entity.HasIndex(x => new { x.EventId, x.PersonId }).IsUnique();
            entity.HasOne(x => x.Business).WithMany().HasForeignKey(x => x.BusinessId).OnDelete(DeleteBehavior.Cascade);
            entity.HasOne(x => x.Event).WithMany(x => x.Assignments).HasForeignKey(x => x.EventId).OnDelete(DeleteBehavior.Cascade);
            entity.HasOne(x => x.Person).WithMany().HasForeignKey(x => x.PersonId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<OrgUnitMembership>(entity =>
        {
            entity.Property(x => x.RoleLabel).HasMaxLength(120);
            entity.Property(x => x.Notes).HasMaxLength(500);
            entity.HasIndex(x => new { x.UnitId, x.PersonId }).IsUnique();
            entity.HasOne(x => x.Business).WithMany().HasForeignKey(x => x.BusinessId).OnDelete(DeleteBehavior.Cascade);
            entity.HasOne(x => x.Unit).WithMany(x => x.Memberships).HasForeignKey(x => x.UnitId).OnDelete(DeleteBehavior.Cascade);
            entity.HasOne(x => x.Person).WithMany().HasForeignKey(x => x.PersonId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<OrgLedgerEntry>(entity =>
        {
            entity.Property(x => x.Amount).HasPrecision(18, 2);
            entity.Property(x => x.Currency).HasMaxLength(10).IsRequired();
            entity.Property(x => x.Reference).HasMaxLength(100);
            entity.Property(x => x.Notes).HasMaxLength(2000);
            entity.HasIndex(x => new { x.BusinessId, x.EntryType, x.OccurredAtUtc });
            entity.HasOne(x => x.Business).WithMany().HasForeignKey(x => x.BusinessId).OnDelete(DeleteBehavior.Cascade);
            entity.HasOne(x => x.Person).WithMany().HasForeignKey(x => x.PersonId).OnDelete(DeleteBehavior.SetNull);
            entity.HasOne(x => x.Event).WithMany().HasForeignKey(x => x.EventId).OnDelete(DeleteBehavior.SetNull);
            entity.HasOne(x => x.Unit).WithMany().HasForeignKey(x => x.UnitId).OnDelete(DeleteBehavior.SetNull);
        });

        modelBuilder.Entity<SupportConversation>(entity =>
        {
            entity.Property(x => x.LastMessagePreview).HasMaxLength(200);
            entity.HasIndex(x => x.BusinessId).IsUnique();
            entity.HasIndex(x => x.LastMessageAt);
            entity.HasOne(x => x.Business).WithMany().HasForeignKey(x => x.BusinessId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<SupportMessage>(entity =>
        {
            entity.Property(x => x.Body).HasMaxLength(4000).IsRequired();
            entity.HasIndex(x => new { x.ConversationId, x.Id });
            entity.HasOne(x => x.Conversation).WithMany(x => x.Messages).HasForeignKey(x => x.ConversationId).OnDelete(DeleteBehavior.Cascade);
            entity.HasOne(x => x.SenderUser).WithMany().HasForeignKey(x => x.SenderUserId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<PlatformSetting>(entity =>
        {
            entity.Property(x => x.Key).HasMaxLength(100).IsRequired();
            entity.Property(x => x.ValueJson).HasColumnType("jsonb").IsRequired();
            entity.HasIndex(x => x.Key).IsUnique();
        });

        modelBuilder.Entity<UserNotificationPreference>(entity =>
        {
            entity.HasIndex(x => x.UserId).IsUnique();
            entity.HasOne(x => x.User).WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<OrgCustomField>(entity =>
        {
            entity.Property(x => x.Label).HasMaxLength(100).IsRequired();
            entity.Property(x => x.Options).HasMaxLength(2000);
            entity.HasIndex(x => new { x.BusinessId, x.AppliesTo });
            entity.HasOne(x => x.Business).WithMany().HasForeignKey(x => x.BusinessId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<OrgProject>(entity =>
        {
            entity.Property(x => x.Name).HasMaxLength(200).IsRequired();
            entity.Property(x => x.Description).HasMaxLength(2000);
            entity.HasIndex(x => new { x.BusinessId, x.Status });
            entity.HasOne(x => x.Business).WithMany().HasForeignKey(x => x.BusinessId).OnDelete(DeleteBehavior.Cascade);
            entity.HasOne(x => x.Unit).WithMany().HasForeignKey(x => x.UnitId).OnDelete(DeleteBehavior.SetNull);
        });

        modelBuilder.Entity<OrgAnnouncement>(entity =>
        {
            entity.Property(x => x.Title).HasMaxLength(200).IsRequired();
            entity.Property(x => x.Body).HasMaxLength(4000).IsRequired();
            entity.Property(x => x.RecipientPersonIds).HasMaxLength(4000);
            entity.HasIndex(x => new { x.BusinessId, x.PublishedAtUtc });
            entity.HasOne(x => x.Business).WithMany().HasForeignKey(x => x.BusinessId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<EmailJobPause>(entity =>
        {
            entity.Property(x => x.JobKey).HasMaxLength(60).IsRequired();
            entity.Property(x => x.Reason).HasMaxLength(500);
            entity.HasIndex(x => x.JobKey).IsUnique();
        });

        modelBuilder.Entity<HeldEmail>(entity =>
        {
            entity.Property(x => x.JobKey).HasMaxLength(60).IsRequired();
            entity.Property(x => x.Kind).HasMaxLength(60).IsRequired();
            entity.Property(x => x.ToEmail).HasMaxLength(256).IsRequired();
            entity.Property(x => x.Subject).HasMaxLength(300).IsRequired();
            entity.Property(x => x.TemplateAlias).HasMaxLength(100);
            entity.Property(x => x.FromName).HasMaxLength(200);
            entity.Property(x => x.ReplyTo).HasMaxLength(256);
            entity.Property(x => x.Status).HasConversion<string>().HasMaxLength(20).IsRequired();
            entity.HasIndex(x => new { x.Status, x.HeldAtUtc });
            entity.HasIndex(x => x.JobKey);
        });

        modelBuilder.Entity<OrgEmailLog>(entity =>
        {
            entity.Property(x => x.Kind).HasMaxLength(40).IsRequired();
            entity.Property(x => x.ToEmail).HasMaxLength(256).IsRequired();
            entity.HasIndex(x => new { x.BusinessId, x.Kind, x.EntityId });
        });

        modelBuilder.Entity<EmailDelivery>(entity =>
        {
            entity.Property(x => x.Kind).HasMaxLength(60).IsRequired();
            entity.Property(x => x.ToEmail).HasMaxLength(256).IsRequired();
            entity.Property(x => x.DeliveredTo).HasMaxLength(256);
            entity.Property(x => x.Subject).HasMaxLength(300).IsRequired();
            entity.Property(x => x.Error).HasMaxLength(1000);
            entity.Property(x => x.ProviderMessageId).HasMaxLength(100);
            entity.HasIndex(x => x.AttemptedAtUtc);
            entity.HasIndex(x => new { x.Status, x.AttemptedAtUtc });
            entity.HasIndex(x => x.BusinessId);
        });

        modelBuilder.Entity<TrialCoupon>(entity =>
        {
            entity.Property(x => x.Code).HasMaxLength(40).IsRequired();
            entity.Property(x => x.Description).HasMaxLength(300);
            entity.HasIndex(x => x.Code).IsUnique();
        });

        modelBuilder.Entity<TrialCouponRedemption>(entity =>
        {
            entity.HasOne(x => x.TrialCoupon)
                .WithMany(x => x.Redemptions)
                .HasForeignKey(x => x.TrialCouponId)
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasOne(x => x.Business)
                .WithMany()
                .HasForeignKey(x => x.BusinessId)
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasIndex(x => new { x.TrialCouponId, x.BusinessId }).IsUnique();
        });
    }

    private static void ConfigureBaseEntityProperties(ModelBuilder modelBuilder)
    {
        foreach (var entityType in modelBuilder.Model.GetEntityTypes()
                     .Where(x => typeof(BaseEntity).IsAssignableFrom(x.ClrType)))
        {
            modelBuilder.Entity(entityType.ClrType).Property(nameof(BaseEntity.CreatedBy)).HasMaxLength(200).IsRequired();
            modelBuilder.Entity(entityType.ClrType).Property(nameof(BaseEntity.UpdatedBy)).HasMaxLength(200);
            modelBuilder.Entity(entityType.ClrType).Property(nameof(BaseEntity.DateCreated)).IsRequired();
        }
    }

    private static void ConfigureWaitlistEntry(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<WaitlistEntry>(entity =>
        {
            entity.Property(x => x.FullName).HasMaxLength(200).IsRequired();
            entity.Property(x => x.EmailAddress).HasMaxLength(200).IsRequired();
            entity.Property(x => x.PhoneNumber).HasMaxLength(20);
            entity.Property(x => x.BusinessType).HasMaxLength(200);
            entity.Property(x => x.Notes).HasMaxLength(1000);
            entity.HasIndex(x => x.EmailAddress).IsUnique();
        });
    }
}
