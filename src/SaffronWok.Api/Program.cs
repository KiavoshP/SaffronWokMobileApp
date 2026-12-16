using System.Threading.RateLimiting;
using Microsoft.AspNetCore.HttpOverrides;
using Npgsql;
using SaffronWok.Api.Accounts;
using SaffronWok.Api.Catalog;
using SaffronWok.Api.Verification;
using SaffronWok.Shared;

var builder = WebApplication.CreateBuilder(args);
var useSaffPosCatalog = SaffPosCatalog.Register(builder);
var useLoyalty = PosLoyaltyClient.Register(builder);
var loyaltyPosToken = builder.Configuration["Loyalty:PosToken"];
var useRewardQr = useLoyalty && !string.IsNullOrEmpty(loyaltyPosToken);
CatalogCache.Register(builder.Services);
builder.Services.AddCors(options => options.AddPolicy(CatalogCache.WebsiteCors, policy =>
    policy.WithOrigins("https://www.saffronwok.com").WithMethods("GET").WithHeaders("If-None-Match")));
builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.AddPolicy("phone-verification", context => RateLimitPartition.GetFixedWindowLimiter(
        context.Connection.RemoteIpAddress?.ToString() ?? "unknown", _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = 15,
            Window = TimeSpan.FromMinutes(1)
        }));
});

var connectionString = builder.Configuration.GetConnectionString("Verification");
byte[]? key = null;
if (!string.IsNullOrWhiteSpace(connectionString))
{
    key = Convert.FromBase64String(builder.Configuration["PhoneVerification:SigningKey"] ?? "");
    if (key.Length < 32)
        throw new InvalidOperationException("PhoneVerification:SigningKey must be at least 32 random bytes encoded as Base64.");
    builder.Services.AddSingleton(_ => NpgsqlDataSource.Create(connectionString));
}

var workerToken = builder.Configuration["SmsQueue:WorkerToken"];
if (workerToken is not null && (key is null || Convert.FromBase64String(workerToken).Length < 32))
    throw new InvalidOperationException("SMS queue configuration requires the verification database and a Base64 worker token of at least 32 random bytes.");

var useReverseProxy = builder.Configuration.GetValue<bool>("ReverseProxy:Enabled");
if (useReverseProxy)
{
    builder.Services.Configure<ForwardedHeadersOptions>(options =>
    {
        options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
        options.ForwardLimit = 1;
    });
}

var app = builder.Build();
if (useReverseProxy)
    app.UseForwardedHeaders();
app.UseRouting();
app.Use(async (context, next) =>
{
    if (context.GetEndpoint()?.Metadata.GetMetadata<Microsoft.AspNetCore.Cors.Infrastructure.IEnableCorsAttribute>()
        ?.PolicyName == CatalogCache.WebsiteCors)
    {
        context.Response.OnStarting(() =>
        {
            if (!context.Response.Headers.GetCommaSeparatedValues("Vary").Contains("Origin", StringComparer.OrdinalIgnoreCase))
                context.Response.Headers.AppendCommaSeparatedValues("Vary", "Origin");
            return Task.CompletedTask;
        });
    }
    await next(context);
});
app.UseCors();
app.UseRateLimiter();
app.UseOutputCache();

app.MapGet("/health", () => Results.Ok());
app.MapGet("/health/ready", async (HttpContext context, CancellationToken cancellation) =>
{
    var database = context.RequestServices.GetService<NpgsqlDataSource>();
    if (database is null)
        return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);

    using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
    timeout.CancelAfter(TimeSpan.FromSeconds(3));
    try
    {
        await using var command = database.CreateCommand("""
            SELECT to_regclass('phone_verification_challenges') IS NOT NULL
                AND to_regclass('phone_verification_receipts') IS NOT NULL
                AND to_regclass('phone_verification_sms_queue') IS NOT NULL
                AND to_regclass('phone_verification_sms_outcomes') IS NOT NULL
                AND to_regclass('customers') IS NOT NULL
                AND (NOT @reward_qr OR to_regclass('reward_qr_codes') IS NOT NULL)
                AND to_regclass('customer_sessions') IS NOT NULL
            """);
        command.Parameters.AddWithValue("reward_qr", useRewardQr);
        return await command.ExecuteScalarAsync(timeout.Token) is true
            ? Results.Ok()
            : Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
    }
    catch (Exception exception) when (exception is NpgsqlException or OperationCanceledException)
    {
        return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
    }
});

if (useSaffPosCatalog)
    SaffPosCatalog.Map(app);
else if (app.Environment.IsDevelopment())
{
    var catalog = app.MapGroup("/api").CacheCatalog();
    catalog.MapGet("/bootstrap", (string? eventId) =>
    {
        eventId ??= DevelopmentCatalog.Events.FirstOrDefault(item => item.IsServing)?.Id;
        var menu = eventId is null ? null : DevelopmentCatalog.Menus.GetValueOrDefault(eventId);
        return Results.Ok(new DiscoveryBootstrap(DevelopmentCatalog.Events, menu, DevelopmentCatalog.Specials, menu?.EventId));
    });
    catalog.MapGet("/events", () => Results.Ok(DevelopmentCatalog.Events)).RequireCors(CatalogCache.WebsiteCors);
    catalog.MapGet("/events/{eventId}/menu", (string eventId) =>
        DevelopmentCatalog.Menus.TryGetValue(eventId, out var menu)
            ? Results.Ok(menu)
            : Results.NotFound()).RequireCors(CatalogCache.WebsiteCors);
}
if (useSaffPosCatalog || app.Environment.IsDevelopment())
{
    foreach (var route in new[] { "/api/events", "/api/events/{eventId}/menu" })
        app.MapMethods(route, [HttpMethods.Options], () => Results.NoContent()).RequireCors(CatalogCache.WebsiteCors);
}

if (key is not null)
{
    var database = app.Services.GetRequiredService<NpgsqlDataSource>();
    if (app.Environment.IsDevelopment())
    {
        using var schema = typeof(PhoneVerificationEndpoints).Assembly
            .GetManifestResourceStream("SaffronWok.Api.Verification.schema.sql")!;
        using var reader = new StreamReader(schema);
        await using var create = database.CreateCommand(await reader.ReadToEndAsync());
        await create.ExecuteNonQueryAsync();
    }

    var allowLocalTest = app.Environment.IsDevelopment() &&
        app.Configuration.GetValue<bool>("PhoneVerification:EnableLocalTestCode");
    var rewardQr = useRewardQr ? new RewardQrEndpoints(database, loyaltyPosToken!) : null;
    new CustomerEndpoints(database, allowLocalTest).Map(app, useLoyalty, rewardQr);
    var smsQueue = workerToken is null ? null : new PhoneVerificationSmsQueue(database, key, workerToken);
    smsQueue?.Map(app);
    var endpoints = new PhoneVerificationEndpoints(database, key, smsQueue, allowLocalTest);
    var verification = app.MapGroup("/api/phone-verification").RequireRateLimiting("phone-verification");
    verification.AddEndpointFilter(async (context, next) =>
    {
        context.HttpContext.Response.Headers.CacheControl = "no-store";
        return await next(context);
    });
    verification.MapPost("/request", endpoints.RequestAsync);
    verification.MapPost("/confirm", endpoints.ConfirmAsync);
}

app.Run();
