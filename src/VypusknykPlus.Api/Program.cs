using System.Text;
using System.Text.Json.Serialization;
using FluentValidation;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;
using Microsoft.OpenApi.Models;
using Minio;
using Serilog;
using VypusknykPlus.Api.Hubs;
using VypusknykPlus.Api.Mcp;
using VypusknykPlus.Api.Middleware;
using VypusknykPlus.Application.Data;
using VypusknykPlus.Application.Services;
using VypusknykPlus.Application.Services.Ads;
using VypusknykPlus.Application.Services.Telegram;

using VypusknykPlus.Application.Services.AuditLogs;
using VypusknykPlus.Api.Infrastructure;

Log.Logger = new LoggerConfiguration()
    .ReadFrom.Configuration(new ConfigurationBuilder()
        .AddJsonFile("appsettings.json")
        .AddJsonFile($"appsettings.{Environment.GetEnvironmentVariable("ASPNETCORE_ENVIRONMENT") ?? "Production"}.json", optional: true)
        .AddEnvironmentVariables()
        .Build())
    .CreateBootstrapLogger();

try
{

var builder = WebApplication.CreateBuilder(args);

builder.Host.UseSerilog((context, services, configuration) => configuration
    .ReadFrom.Configuration(context.Configuration)
    .ReadFrom.Services(services));

// --- Startup validation ---
var jwtKey = builder.Configuration["Jwt:Key"];
var connectionString = builder.Configuration.GetConnectionString("DefaultConnection");
if (string.IsNullOrWhiteSpace(jwtKey))
    throw new InvalidOperationException("JWT key is not configured. Set Jwt__Key environment variable.");
if (string.IsNullOrWhiteSpace(connectionString))
    throw new InvalidOperationException("Database connection string is not configured. Set ConnectionStrings__DefaultConnection environment variable.");
if (string.IsNullOrWhiteSpace(builder.Configuration["Minio:Endpoint"]))
    throw new InvalidOperationException("MinIO endpoint is not configured. Set Minio__Endpoint environment variable.");

// --- Database ---
builder.Services.AddHttpContextAccessor();
builder.Services.AddMemoryCache();
// No request logging: the label URL contains the Nova Poshta key
builder.Services.AddHttpClient<INovaPoshtaService, NovaPoshtaService>(c => c.Timeout = TimeSpan.FromSeconds(20)).RemoveAllLoggers();
// No request logging: the check URL contains the buyer's Google token
builder.Services.AddHttpClient<IGoogleAccounts, GoogleAccounts>(c => c.Timeout = TimeSpan.FromSeconds(10)).RemoveAllLoggers();
// No request logging: the sign-in request contains a signed token
builder.Services.AddHttpClient<IGoogleServiceAccount, GoogleServiceAccount>(c => c.Timeout = TimeSpan.FromSeconds(30)).RemoveAllLoggers();
builder.Services.AddScoped<IGoogleAds, GoogleAds>();
builder.Services.AddScoped<IGoogleSearch, GoogleSearch>();
builder.Services.AddScoped<IAdsService, AdsService>();
builder.Services.AddHttpClient<IHumanCheck, HumanCheck>(c => c.Timeout = TimeSpan.FromSeconds(5)).RemoveAllLoggers();
builder.Services.AddHttpClient<IRemoteImages, RemoteImages>(c =>
{
    c.Timeout = TimeSpan.FromSeconds(30);
    c.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0 (compatible; ImageImport/1.0)");
    c.DefaultRequestHeaders.Accept.ParseAdd("image/jpeg, image/png, image/webp, */*;q=0.1");
}).ConfigurePrimaryHttpMessageHandler(RemoteImages.CreateHandler).RemoveAllLoggers();
builder.Services.AddSingleton<AttemptLimiter>();
builder.Services.AddSingleton<AdminSecrets>();
builder.Services.AddRateLimits();
builder.Services.AddScoped<IWaybillService, WaybillService>();
builder.Services.AddScoped<ICustomerNotifier, CustomerNotifier>();
builder.Services.AddScoped<IOrderPaymentService, OrderPaymentService>();
builder.Services.AddHostedService<NovaPoshtaTracker>();
builder.Services.AddScoped<ICurrentAdminProvider, CurrentAdminProvider>();
builder.Services.AddScoped<AuditInterceptor>();
builder.Services.AddDbContext<AppDbContext>((sp, options) =>
    options.UseNpgsql(connectionString)
           .AddInterceptors(sp.GetRequiredService<AuditInterceptor>()));

// --- Validation ---
builder.Services.AddValidatorsFromAssemblyContaining<AppDbContext>();
builder.Services.AddScoped<ValidationActionFilter>();

// --- Controllers + JSON ---
builder.Services.AddControllers(options =>
    {
        options.Filters.Add<AdminPageFilter>();
        options.Filters.Add<ValidationActionFilter>();
        options.Filters.Add<PageLimits>();
    })
    .AddJsonOptions(options =>
    {
        options.JsonSerializerOptions.Converters.Add(new JsonStringEnumConverter());
        options.JsonSerializerOptions.DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull;
    });

// --- JWT Settings ---
builder.Services.Configure<JwtSettings>(builder.Configuration.GetSection("Jwt"));

// --- Email Settings ---
builder.Services.Configure<EmailSettings>(builder.Configuration.GetSection("Email"));

// --- MinIO Settings ---
builder.Services.Configure<MinioSettings>(builder.Configuration.GetSection("Minio"));

// --- MinIO Client (Singleton — thread-safe, manages connection pool internally) ---
builder.Services.AddSingleton<IMinioClient>(sp =>
{
    var settings = sp.GetRequiredService<IOptions<MinioSettings>>().Value;
    return new MinioClient()
        .WithEndpoint(settings.Endpoint)
        .WithCredentials(settings.AccessKey, settings.SecretKey)
        .WithSSL(settings.UseSSL)
        .Build();
});

// --- Services ---
builder.Services.AddScoped<IEmailService, EmailService>();
builder.Services.AddScoped<IImageService, ImageService>();
builder.Services.AddScoped<IPrivateFiles, PrivateFiles>();
builder.Services.AddScoped<IAuthService, AuthService>();
builder.Services.AddScoped<ISavedDeliveryService, SavedDeliveryService>();
builder.Services.AddScoped<IProductService, ProductService>();
builder.Services.AddScoped<IOrderService, OrderService>();
builder.Services.AddScoped<IDesignService, DesignService>();
builder.Services.AddScoped<IBadgeDesignService, BadgeDesignService>();
builder.Services.AddScoped<ICertificateDesignService, CertificateDesignService>();
builder.Services.AddScoped<ICartService, CartService>();
builder.Services.AddScoped<IAdminService, AdminService>();
builder.Services.AddScoped<IProductSheetService, ProductSheetService>();
builder.Services.AddScoped<IProductPriceService, ProductPriceService>();
builder.Services.AddScoped<ICorelService, CorelService>();
builder.Services.AddScoped<IAdminAuthService, AdminAuthService>();
builder.Services.AddScoped<IAdminMcpTokenService, AdminMcpTokenService>();
builder.Services.AddScoped<IWarehouseService, WarehouseService>();
builder.Services.AddScoped<IDeliveryService, DeliveryService>();
builder.Services.AddScoped<IAdminRoleService, AdminRoleService>();
builder.Services.AddScoped<IInfoPageService, InfoPageService>();
builder.Services.AddScoped<IDashboardService, DashboardService>();
builder.Services.AddScoped<IMetricsService, MetricsService>();
builder.Services.AddScoped<IProductCategoryService, ProductCategoryService>();
builder.Services.AddScoped<IChatService, ChatService>();
builder.Services.AddScoped<INotificationPushService, SignalRNotificationPushService>();
builder.Services.AddScoped<INotificationService, NotificationService>();
builder.Services.AddScoped<IPageContentService, PageContentService>();
builder.Services.AddScoped<IAuditLogService, AuditLogService>();
builder.Services.AddScoped<IPromotionService, PromotionService>();
builder.Services.AddScoped<ITaskService, TaskService>();
builder.Services.AddScoped<IRewardNotifier, RewardNotifier>();
builder.Services.AddScoped<IAppSettingsService, AppSettingsService>();

builder.Services.AddScoped<IAdminAccessService, AdminAccessService>();
builder.Services.AddScoped<IAdminProfileService, AdminProfileService>();
builder.Services.AddScoped<IOrderPricingService, OrderPricingService>();
builder.Services.AddScoped<IUserCartService, UserCartService>();
builder.Services.AddSingleton<IBackgroundTaskRunner, BackgroundTaskRunner>();

// --- Telegram bot (a separate project, vypusknyk-plus-bot) ---
builder.Services.Configure<TelegramSettings>(builder.Configuration.GetSection("Telegram"));
builder.Services.AddSingleton<TelegramLinks>();
builder.Services.AddScoped<ITelegramNotifier, TelegramNotifier>();
builder.Services.AddScoped<TelegramAccounts>();
builder.Services.AddScoped<TelegramOutbox>();
builder.Services.AddScoped<ShopBot>();
builder.Services.AddScoped<IChatRelay, ChatRelay>();
builder.Services.AddScoped<IChatPush, SignalRChatPush>();

// --- SignalR ---
builder.Services.AddResponseCompression(options => options.EnableForHttps = true);
builder.Services.AddSignalR();

// --- Tools for AI assistants of buyers ---
builder.Services.AddShopMcp();

// --- CORS ---
var allowedOrigins = builder.Configuration.GetSection("Cors:AllowedOrigins").Get<string[]>()
    ?? [ "http://localhost:5173" ];

builder.Services.AddCors(options =>
{
    options.AddPolicy("AllowFrontend", policy =>
    {
        policy.WithOrigins(allowedOrigins)
              .AllowAnyHeader()
              .AllowAnyMethod()
              .AllowCredentials();
    });
});

// --- JWT Authentication ---
var jwtConfig = builder.Configuration.GetSection("Jwt");
builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(options =>
    {
        options.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuer = true,
            ValidateAudience = true,
            ValidateIssuerSigningKey = true,
            ValidateLifetime = true,
            ValidIssuer = jwtConfig["Issuer"],
            ValidAudience = jwtConfig["Audience"],
            IssuerSigningKey = new SymmetricSecurityKey(
                Encoding.UTF8.GetBytes(jwtKey))
        };
        // SignalR passes JWT via query string
        options.Events = new JwtBearerEvents
        {
            OnMessageReceived = ctx =>
            {
                var token = ctx.Request.Query["access_token"];
                var path = ctx.HttpContext.Request.Path;
                if (!string.IsNullOrEmpty(token) && path.StartsWithSegments("/hubs"))
                    ctx.Token = token;
                return Task.CompletedTask;
            },
            // Admins and buyers have separate ID numbers: an admin token must not act as the buyer with the same number
            OnTokenValidated = ctx =>
            {
                var path = ctx.HttpContext.Request.Path;
                if (ctx.Principal!.IsInRole("Admin") && !path.StartsWithSegments("/api/v1/admin") && !path.StartsWithSegments("/hubs"))
                    ctx.Fail("Admin token outside the admin API");
                return Task.CompletedTask;
            }
        };
    })
    .AddScheme<AuthenticationSchemeOptions, AdminMcpAuth>(AdminMcpAuth.Scheme, null)
    .AddScheme<AuthenticationSchemeOptions, BotAuth>(BotAuth.Bot, null)
    .AddScheme<AuthenticationSchemeOptions, BotAuth>(BotAuth.BotAdmin, null);

builder.Services.AddAuthorization();

// --- Health Checks ---
builder.Services.AddHealthChecks();

// --- Swagger ---
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen(opt =>
{
    opt.SwaggerDoc("v1", new OpenApiInfo
    {
        Title = "Випускник+ API",
        Version = "v1",
        Description = "API для інтернет-магазину випускних стрічок та аксесуарів"
    });
    opt.AddSecurityDefinition("Bearer", new OpenApiSecurityScheme
    {
        In = ParameterLocation.Header,
        Description = "Введіть JWT токен",
        Name = "Authorization",
        Type = SecuritySchemeType.Http,
        BearerFormat = "JWT",
        Scheme = "Bearer"
    });
    opt.AddSecurityRequirement(new OpenApiSecurityRequirement
    {
        {
            new OpenApiSecurityScheme
            {
                Reference = new OpenApiReference
                {
                    Type = ReferenceType.SecurityScheme,
                    Id = "Bearer"
                }
            },
            Array.Empty<string>()
        }
    });
});

// Endpoints that take photos raise it themselves
builder.WebHost.ConfigureKestrel(o => o.Limits.MaxRequestBodySize = BuyerData.CommonBody);

var app = builder.Build();

// --- Run migrations and initialize infrastructure on startup ---
using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
    var imageService = scope.ServiceProvider.GetRequiredService<IImageService>();
    var startupLogger = scope.ServiceProvider.GetRequiredService<ILogger<Program>>();

    try
    {
        startupLogger.LogInformation("Applying pending EF Core migrations...");
        await db.Database.MigrateAsync();
        startupLogger.LogInformation("Migrations applied successfully");
        await InfoPageSeeder.SeedAsync(db);
        await PageContentSeeder.SeedAsync(db);
        await AppSettingSeeder.SeedAsync(db);
        startupLogger.LogInformation("Info page seed completed");

        startupLogger.LogInformation("Ensuring MinIO bucket exists...");
        await imageService.EnsureBucketAsync();
        await scope.ServiceProvider.GetRequiredService<IPrivateFiles>().EnsureBucketAsync();
        startupLogger.LogInformation("MinIO bucket ready");
    }
    catch (Exception ex)
    {
        startupLogger.LogCritical(ex, "Startup initialization failed");
        throw;
    }
}

// --- Middleware pipeline ---
app.UseForwardedHeaders();
app.Use(AdminMcpAuth.HideToken);
app.UseSerilogRequestLogging(o => o.GetLevel = RequestLog.Level);
app.UseMiddleware<ExceptionHandlingMiddleware>();
app.UseMiddleware<MaintenanceMiddleware>();

if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI();
}

app.MapHealthChecks("/healthz");
// Only the public list of products: it is long, and has nothing secret that could be guessed by its compressed size
app.UseWhen(context => context.Request.Path.StartsWithSegments("/api/v1/products"), products => products.UseResponseCompression());

app.UseCors("AllowFrontend");
app.UseRateLimiter();
app.UseAuthentication();
app.UseAuthorization();
app.MapControllers();
app.MapHub<ChatHub>("/hubs/chat");
app.MapShopMcp();

app.Run();

}
catch (Exception ex)
{
    Log.Fatal(ex, "Application terminated unexpectedly");
}
finally
{
    Log.CloseAndFlush();
}
