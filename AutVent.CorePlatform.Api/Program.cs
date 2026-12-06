using System.Text;
using System.Text.Json.Serialization;
using System.Threading.RateLimiting;
using AutVent.CorePlatform.Api;
using AutVent.CorePlatform.Api.Common.Responses;
using AutVent.CorePlatform.Api.Common.Security;
using AutVent.CorePlatform.Api.Infrastructure;
using AutVent.CorePlatform.Api.Services;
using AutVent.CorePlatform.Infrastructure;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;
using Microsoft.OpenApi.Models;

var builder = WebApplication.CreateBuilder(args);

var jwtSettings = builder.Configuration.GetSection("Jwt").Get<JwtOptions>()
    ?? throw new InvalidOperationException("JWT settings are missing.");

// A weak or placeholder signing key lets anyone mint valid tokens (including admin
// ones). Refuse to boot with one anywhere but local development.
if (!builder.Environment.IsDevelopment())
{
    var jwtKey = jwtSettings.Key ?? string.Empty;
    var looksPlaceholder = System.Text.RegularExpressions.Regex.IsMatch(
        jwtKey, "change|your|placeholder|example|secret-key|super", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
    if (Encoding.UTF8.GetByteCount(jwtKey) < 32 || looksPlaceholder)
    {
        throw new InvalidOperationException(
            "Jwt:Key must be a random secret of at least 32 bytes (set it via environment/secret store, not appsettings.json).");
    }
}

builder.Services.AddExceptionHandler<GlobalExceptionHandler>();
builder.Services.AddProblemDetails();
builder.Services.Configure<ForwardedHeadersOptions>(options =>
{
    options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
    // Droplet / App Platform reverse proxies are not fixed IPs
    options.KnownIPNetworks.Clear();
    options.KnownProxies.Clear();
});
builder.Services.AddCors(options =>
{
    options.AddPolicy("AppCors", policy =>
    {
        var origins = builder.Configuration.GetSection("Cors:Origins").Get<string[]>()
            ??
            [
                "http://localhost:3000",
                "http://127.0.0.1:3000",
                "http://localhost:3001",
                "http://127.0.0.1:3001"
            ];
        policy
            .WithOrigins(origins)
            .AllowAnyMethod()
            .AllowAnyHeader()
            .AllowCredentials();
    });
});
builder.Services.AddInfrastructure(builder.Configuration);
builder.Services.AddApiServices(builder.Configuration);
builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(options =>
    {
        options.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuer = true,
            ValidateAudience = true,
            ValidateLifetime = true,
            ValidateIssuerSigningKey = true,
            ValidIssuer = jwtSettings.Issuer,
            ValidAudience = jwtSettings.Audience,
            IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwtSettings.Key)),
            ClockSkew = TimeSpan.Zero
        };
        options.Events = new JwtBearerEvents
        {
            // Browsers can't set headers on a WebSocket, so the chat hub takes its short-lived ticket
            // from the query string. Only on /hubs.
            OnMessageReceived = context =>
            {
                var accessToken = context.Request.Query["access_token"];
                if (!string.IsNullOrEmpty(accessToken) && context.HttpContext.Request.Path.StartsWithSegments("/hubs"))
                {
                    context.Token = accessToken;
                }
                return Task.CompletedTask;
            },
            // A realtime ticket opens the hub and nothing else.
            OnTokenValidated = context =>
            {
                var scope = context.Principal?.FindFirst(JwtTokenService.ScopeClaim)?.Value
                    ?? context.Principal?.FindFirst("http://schemas.microsoft.com/identity/claims/scope")?.Value;
                if (scope == JwtTokenService.RealtimeScope && !context.HttpContext.Request.Path.StartsWithSegments("/hubs"))
                {
                    context.Fail("This token only opens the realtime connection.");
                }
                return Task.CompletedTask;
            }
        };
    });
builder.Services.AddSignalR();
builder.Services.AddAuthorization(options =>
{
    options.AddPolicy("PlatformAdminOnly", policy =>
        policy.RequireAssertion(ctx =>
            ctx.User.Claims.Any(c =>
                (c.Type == System.Security.Claims.ClaimTypes.Role || c.Type == "role") &&
                c.Value.StartsWith("BackOffice", StringComparison.Ordinal))));
});
builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    // Per signed-in user, falling back to client IP. A single global window
    // throttled the whole platform at 100 calls a minute, and every server-side
    // call arrives from the web app's one IP, so the user id is the real key.
    options.AddPolicy("fixed", httpContext =>
    {
        var userId = httpContext.User.FindFirst(System.IdentityModel.Tokens.Jwt.JwtRegisteredClaimNames.Sub)?.Value
            ?? httpContext.User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value;
        var key = userId is not null
            ? $"user:{userId}"
            : $"ip:{httpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown"}";
        return RateLimitPartition.GetFixedWindowLimiter(key, _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = userId is not null ? 600 : 200,
            Window = TimeSpan.FromMinutes(1),
            QueueProcessingOrder = QueueProcessingOrder.OldestFirst,
            QueueLimit = 0
        });
    });
    // Per client IP, so one caller brute-forcing credentials can't lock everyone else out.
    options.AddPolicy("auth", httpContext =>
        RateLimitPartition.GetFixedWindowLimiter(
            httpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown",
            _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = 20,
                Window = TimeSpan.FromMinutes(1),
                QueueProcessingOrder = QueueProcessingOrder.OldestFirst,
                QueueLimit = 0
            }));
});
builder.Services.AddControllers()
    .AddJsonOptions(options =>
    {
        options.JsonSerializerOptions.Converters.Add(new JsonStringEnumConverter());
    });

builder.Services.Configure<ApiBehaviorOptions>(options =>
{
    options.InvalidModelStateResponseFactory = context =>
    {
        var errors = context.ModelState
            .Where(e => e.Value?.Errors.Count > 0)
            .SelectMany(e => e.Value!.Errors.Select(err =>
                new ApiError(
                    Code: "ValidationError",
                    Message: err.ErrorMessage,
                    Field: e.Key)))
            .ToArray();

        var response = ApiResponse<object>.ValidationFailed(
            "One or more validation errors occurred",
            errors,
            traceId: context.HttpContext.TraceIdentifier);

        return new BadRequestObjectResult(response);
    };
});
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen(options =>
{
    options.AddSecurityDefinition("Bearer", new OpenApiSecurityScheme
    {
        Name = "Authorization",
        Type = SecuritySchemeType.Http,
        Scheme = "Bearer",
        BearerFormat = "JWT",
        In = ParameterLocation.Header,
        Description = "Enter your JWT token. The 'Bearer ' prefix is added automatically."
    });

    options.AddSecurityRequirement(new OpenApiSecurityRequirement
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
            []
        }
    });

    options.OperationFilter<AnonymousOperationFilter>();
});

var app = builder.Build();

using (var scope = app.Services.CreateScope())
{
    if (builder.Configuration.GetValue("Database:MigrateOnStartup", app.Environment.IsDevelopment()))
    {
        var db = scope.ServiceProvider.GetRequiredService<AutVent.CorePlatform.Infrastructure.Persistence.CorePlatformDbContext>();
        await db.Database.MigrateAsync();
    }

    if (builder.Configuration.GetValue("Database:SeedOnStartup", true))
    {
        var businessIndustrySeeder = scope.ServiceProvider.GetRequiredService<BusinessIndustrySeeder>();
        await businessIndustrySeeder.SeedAsync();

        var storeCategorySeeder = scope.ServiceProvider.GetRequiredService<StoreCategorySeeder>();
        await storeCategorySeeder.SeedAsync();

        var productCategorySeeder = scope.ServiceProvider.GetRequiredService<ProductCategorySeeder>();
        await productCategorySeeder.SeedAsync();

        var staffRangeSeeder = scope.ServiceProvider.GetRequiredService<StaffRangeSeeder>();
        await staffRangeSeeder.SeedAsync();

        var roleSeeder = scope.ServiceProvider.GetRequiredService<RoleSeeder>();
        await roleSeeder.SeedAsync();

        var permissionSeeder = scope.ServiceProvider.GetRequiredService<PermissionSeeder>();
        await permissionSeeder.SeedAsync();

        var adminUserSeeder = scope.ServiceProvider.GetRequiredService<AdminUserSeeder>();
        await adminUserSeeder.SeedAsync();

        var subscriptionPlanSeeder = scope.ServiceProvider.GetRequiredService<SubscriptionPlanSeeder>();
        await subscriptionPlanSeeder.SeedAsync();
    }
}

if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI();
}

app.UseForwardedHeaders();
app.UseExceptionHandler();
if (!app.Environment.IsProduction())
{
    app.UseHttpsRedirection();
}
app.UseCors("AppCors");
app.UseAuthentication();
// After authentication so the "fixed" policy can partition by user.
app.UseRateLimiter();
app.UseAuthorization();
app.UseMiddleware<AutVent.CorePlatform.Api.Infrastructure.ActiveAccountMiddleware>();

app.MapHealthChecks("/health", new HealthCheckOptions { Predicate = _ => true });
app.MapHealthChecks("/health/live", new HealthCheckOptions { Predicate = check => check.Tags.Contains("live") });
app.MapHealthChecks("/health/ready", new HealthCheckOptions { Predicate = check => check.Tags.Contains("ready") });

app.MapControllers().RequireRateLimiting("fixed");
app.MapHub<AutVent.CorePlatform.Api.Realtime.SupportChatHub>(AutVent.CorePlatform.Api.Realtime.SupportChatHub.Path);

app.Run();
