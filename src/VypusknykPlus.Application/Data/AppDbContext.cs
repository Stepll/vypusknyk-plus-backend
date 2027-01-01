using Microsoft.EntityFrameworkCore;
using VypusknykPlus.Application.Entities;

namespace VypusknykPlus.Application.Data;

public class AppDbContext : DbContext
{
    public AppDbContext(DbContextOptions<AppDbContext> options) : base(options) { }

    public DbSet<Product> Products => Set<Product>();
    public DbSet<ProductImage> ProductImages => Set<ProductImage>();
    public DbSet<User> Users => Set<User>();
    public DbSet<Order> Orders => Set<Order>();
    public DbSet<OrderItem> OrderItems => Set<OrderItem>();
    public DbSet<CustomerEmail> CustomerEmails => Set<CustomerEmail>();
    public DbSet<OrderPayment> OrderPayments => Set<OrderPayment>();
    public DbSet<OrderWaybill> OrderWaybills => Set<OrderWaybill>();
    public DbSet<OrderStatus> OrderStatuses => Set<OrderStatus>();
    public DbSet<SavedDesign> SavedDesigns => Set<SavedDesign>();
    public DbSet<SavedBadgeDesign> SavedBadgeDesigns => Set<SavedBadgeDesign>();
    public DbSet<CartItem> CartItems => Set<CartItem>();
    public DbSet<RefreshToken> RefreshTokens => Set<RefreshToken>();
    public DbSet<PasswordResetToken> PasswordResetTokens => Set<PasswordResetToken>();
    public DbSet<EmailVerificationToken> EmailVerificationTokens => Set<EmailVerificationToken>();
    public DbSet<Admin> Admins => Set<Admin>();
    public DbSet<AdminSecurity> AdminSecurities => Set<AdminSecurity>();
    public DbSet<AdminMcpToken> AdminMcpTokens => Set<AdminMcpToken>();
    public DbSet<TelegramAccount> TelegramAccounts => Set<TelegramAccount>();
    public DbSet<TelegramMessage> TelegramMessages => Set<TelegramMessage>();
    public DbSet<DailyCounter> DailyCounters => Set<DailyCounter>();
    public DbSet<AdsSettings> AdsSettings => Set<AdsSettings>();
    public DbSet<Role> Roles => Set<Role>();

    public DbSet<ProductCategory> ProductCategories => Set<ProductCategory>();
    public DbSet<ProductSubcategory> ProductSubcategories => Set<ProductSubcategory>();

    public DbSet<StockCategory> StockCategories => Set<StockCategory>();
    public DbSet<StockSubcategory> StockSubcategories => Set<StockSubcategory>();
    public DbSet<StockProduct> StockProducts => Set<StockProduct>();
    public DbSet<StockVariant> StockVariants => Set<StockVariant>();
    public DbSet<StockTransaction> StockTransactions => Set<StockTransaction>();

    public DbSet<Supplier> Suppliers => Set<Supplier>();
    public DbSet<Delivery> Deliveries => Set<Delivery>();
    public DbSet<DeliveryItem> DeliveryItems => Set<DeliveryItem>();

    public DbSet<DeliveryMethod> DeliveryMethods => Set<DeliveryMethod>();
    public DbSet<PaymentMethod> PaymentMethods => Set<PaymentMethod>();
    public DbSet<InfoPage> InfoPages => Set<InfoPage>();
    public DbSet<BadgeSize> BadgeSizes => Set<BadgeSize>();
    public DbSet<BadgeImage> BadgeImages => Set<BadgeImage>();
    public DbSet<BadgeTextColor> BadgeTextColors => Set<BadgeTextColor>();
    public DbSet<BadgeFont> BadgeFonts => Set<BadgeFont>();
    public DbSet<BadgeTextSize> BadgeTextSizes => Set<BadgeTextSize>();

    public DbSet<CertificateTemplate> CertificateTemplates => Set<CertificateTemplate>();
    public DbSet<CertificatePaperType> CertificatePaperTypes => Set<CertificatePaperType>();
    public DbSet<CertificateFont> CertificateFonts => Set<CertificateFont>();
    public DbSet<SavedCertificateDesign> SavedCertificateDesigns => Set<SavedCertificateDesign>();

    public DbSet<RibbonColor> RibbonColors => Set<RibbonColor>();
    public DbSet<RibbonMaterial> RibbonMaterials => Set<RibbonMaterial>();
    public DbSet<RibbonPrintColor> RibbonPrintColors => Set<RibbonPrintColor>();
    public DbSet<RibbonFont> RibbonFonts => Set<RibbonFont>();
    public DbSet<RibbonPrintType> RibbonPrintTypes => Set<RibbonPrintType>();
    public DbSet<RibbonEmblem> RibbonEmblems => Set<RibbonEmblem>();

    public DbSet<CorelFile> CorelFiles => Set<CorelFile>();
    public DbSet<CorelTemplate> CorelTemplates => Set<CorelTemplate>();

    public DbSet<ConstructorIncompatibility> ConstructorIncompatibilities => Set<ConstructorIncompatibility>();
    public DbSet<ConstructorIncompatibilityTarget> ConstructorIncompatibilityTargets => Set<ConstructorIncompatibilityTarget>();
    public DbSet<ConstructorForcedText> ConstructorForcedTexts => Set<ConstructorForcedText>();
    public DbSet<ConstructorForcedTextValue> ConstructorForcedTextValues => Set<ConstructorForcedTextValue>();

    public DbSet<ChatConversation> ChatConversations => Set<ChatConversation>();
    public DbSet<ChatMessage> ChatMessages => Set<ChatMessage>();

    public DbSet<NotificationTriggerConfig> NotificationTriggerConfigs => Set<NotificationTriggerConfig>();
    public DbSet<AdminNotification> AdminNotifications => Set<AdminNotification>();
    public DbSet<PageContent> PageContents => Set<PageContent>();
    public DbSet<AuditLog> AuditLogs => Set<AuditLog>();

    public DbSet<Promotion> Promotions => Set<Promotion>();
    public DbSet<PromotionTargetCategory> PromotionTargetCategories => Set<PromotionTargetCategory>();
    public DbSet<PromotionVolumeTier> PromotionVolumeTiers => Set<PromotionVolumeTier>();
    public DbSet<PromotionBundleItem> PromotionBundleItems => Set<PromotionBundleItem>();
    public DbSet<PromoCode> PromoCodes => Set<PromoCode>();
    public DbSet<UserPromoCodeCard> UserPromoCodeCards => Set<UserPromoCodeCard>();
    public DbSet<PromoCodeUsage> PromoCodeUsages => Set<PromoCodeUsage>();
    public DbSet<PromotionUsage> PromotionUsages => Set<PromotionUsage>();

    public DbSet<UserTask> UserTasks => Set<UserTask>();
    public DbSet<UserTaskProgress> UserTaskProgresses => Set<UserTaskProgress>();

    public DbSet<UserCart> UserCarts => Set<UserCart>();

    public DbSet<AppSetting> AppSettings => Set<AppSetting>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(AppDbContext).Assembly);

        // Global query filter for soft delete
        modelBuilder.Entity<User>().HasQueryFilter(e => !e.IsDeleted);
        modelBuilder.Entity<Order>().HasQueryFilter(e => !e.IsDeleted);
        modelBuilder.Entity<CustomerEmail>().HasQueryFilter(e => !e.Order.IsDeleted);
        modelBuilder.Entity<OrderPayment>().HasQueryFilter(e => !e.Order.IsDeleted);
        modelBuilder.Entity<OrderWaybill>().HasQueryFilter(e => !e.Order.IsDeleted);
        modelBuilder.Entity<OrderItem>().HasQueryFilter(e => !e.IsDeleted);
        modelBuilder.Entity<SavedDesign>().HasQueryFilter(e => !e.IsDeleted);
        modelBuilder.Entity<SavedBadgeDesign>().HasQueryFilter(e => !e.IsDeleted);
        modelBuilder.Entity<CartItem>().HasQueryFilter(e => !e.IsDeleted);
        modelBuilder.Entity<UserCart>().HasQueryFilter(e => !e.User.IsDeleted);
        modelBuilder.Entity<Product>().HasQueryFilter(e => !e.IsDeleted);
        modelBuilder.Entity<Admin>().HasQueryFilter(e => !e.IsDeleted);
        modelBuilder.Entity<Supplier>().HasQueryFilter(e => !e.IsDeleted);
        modelBuilder.Entity<Delivery>().HasQueryFilter(e => !e.IsDeleted);
        modelBuilder.Entity<Role>().HasQueryFilter(e => !e.IsDeleted);
        modelBuilder.Entity<InfoPage>().HasQueryFilter(e => !e.IsDeleted);
        modelBuilder.Entity<OrderStatus>().HasQueryFilter(e => !e.IsDeleted);
        modelBuilder.Entity<DeliveryMethod>().HasQueryFilter(e => !e.IsDeleted);
        modelBuilder.Entity<PaymentMethod>().HasQueryFilter(e => !e.IsDeleted);
        modelBuilder.Entity<BadgeSize>().HasQueryFilter(e => !e.IsDeleted);
        modelBuilder.Entity<BadgeImage>().HasQueryFilter(e => !e.IsDeleted);
        modelBuilder.Entity<BadgeTextColor>().HasQueryFilter(e => !e.IsDeleted);
        modelBuilder.Entity<BadgeFont>().HasQueryFilter(e => !e.IsDeleted);
        modelBuilder.Entity<BadgeTextSize>().HasQueryFilter(e => !e.IsDeleted);
        modelBuilder.Entity<CertificateTemplate>().HasQueryFilter(e => !e.IsDeleted);
        modelBuilder.Entity<CertificatePaperType>().HasQueryFilter(e => !e.IsDeleted);
        modelBuilder.Entity<CertificateFont>().HasQueryFilter(e => !e.IsDeleted);
        modelBuilder.Entity<SavedCertificateDesign>().HasQueryFilter(e => !e.IsDeleted);
        modelBuilder.Entity<RibbonColor>().HasQueryFilter(e => !e.IsDeleted);
        modelBuilder.Entity<RibbonMaterial>().HasQueryFilter(e => !e.IsDeleted);
        modelBuilder.Entity<RibbonPrintColor>().HasQueryFilter(e => !e.IsDeleted);
        modelBuilder.Entity<RibbonFont>().HasQueryFilter(e => !e.IsDeleted);
        modelBuilder.Entity<RibbonPrintType>().HasQueryFilter(e => !e.IsDeleted);
        modelBuilder.Entity<RibbonEmblem>().HasQueryFilter(e => !e.IsDeleted);
        modelBuilder.Entity<RibbonEmblem>().HasIndex(e => e.SortOrder).IsUnique();
        modelBuilder.Entity<ConstructorIncompatibility>().HasQueryFilter(e => !e.IsDeleted);
        modelBuilder.Entity<ConstructorForcedText>().HasQueryFilter(e => !e.IsDeleted);
        modelBuilder.Entity<ChatConversation>().HasQueryFilter(e => !e.IsDeleted);
        modelBuilder.Entity<ChatMessage>().HasQueryFilter(e => !e.IsDeleted);
        modelBuilder.Entity<Promotion>().HasQueryFilter(e => !e.IsDeleted);
        modelBuilder.Entity<PromoCode>().HasQueryFilter(e => !e.IsDeleted);
        modelBuilder.Entity<UserTask>().HasQueryFilter(e => !e.IsDeleted);

        modelBuilder.Entity<NotificationTriggerConfig>().HasKey(c => c.TriggerType);
        modelBuilder.Entity<AppSetting>().HasKey(s => s.Key);

        modelBuilder.Entity<AdminNotification>()
            .HasOne(n => n.Admin)
            .WithMany()
            .HasForeignKey(n => n.AdminId)
            .OnDelete(DeleteBehavior.Cascade);

        modelBuilder.Entity<ConstructorIncompatibilityTarget>()
            .HasOne(t => t.Rule)
            .WithMany(r => r.Targets)
            .HasForeignKey(t => t.RuleId)
            .OnDelete(DeleteBehavior.Cascade);

        modelBuilder.Entity<ConstructorForcedTextValue>()
            .HasOne(v => v.Rule)
            .WithMany(r => r.Values)
            .HasForeignKey(v => v.RuleId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}
