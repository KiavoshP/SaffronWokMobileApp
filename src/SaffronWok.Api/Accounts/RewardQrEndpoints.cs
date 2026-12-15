using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Npgsql;
using QRCoder;
using SaffronWok.Shared;

namespace SaffronWok.Api.Accounts;

internal sealed class RewardQrEndpoints
{
    private readonly NpgsqlDataSource database;
    private readonly byte[] posTokenHash;

    public RewardQrEndpoints(NpgsqlDataSource database, string posToken)
    {
        if (posToken.Length is < 32 or > 256 || posToken.Any(c => char.IsWhiteSpace(c) || char.IsControl(c)))
            throw new InvalidOperationException("Loyalty:PosToken must be a bearer credential of 32–256 characters.");
        this.database = database;
        posTokenHash = SHA256.HashData(Encoding.UTF8.GetBytes(posToken));
    }

    public void Map(WebApplication app, RouteGroupBuilder customers,
        Func<HttpContext, CancellationToken, Task<CustomerProfile?>> resolveProfile)
    {
        customers.MapPost("/rewards/qr", async (HttpContext context, RewardQrRequest body,
            PosLoyaltyClient pos, CancellationToken cancellation) =>
        {
            var profile = await resolveProfile(context, cancellation);
            return profile is null ? Results.Unauthorized() : await IssueAsync(pos, profile, body, cancellation);
        }).RequireRateLimiting("phone-verification");

        customers.MapGet("/rewards/qr/{id:guid}", async (HttpContext context, Guid id, CancellationToken cancellation) =>
        {
            var profile = await resolveProfile(context, cancellation);
            return profile is null ? Results.Unauthorized() : await StatusAsync(profile.Id, id, cancellation);
        });

        var integration = app.MapGroup("/api/integrations/pos/rewards");
        integration.AddEndpointFilter(async (context, next) =>
        {
            var response = context.HttpContext.Response;
            response.Headers.CacheControl = "no-store";
            if (!AuthenticationHeaderValue.TryParse(context.HttpContext.Request.Headers.Authorization, out var auth) ||
                !auth.Scheme.Equals("Bearer", StringComparison.OrdinalIgnoreCase) ||
                auth.Parameter is not { Length: >= 32 and <= 256 } token ||
                !CryptographicOperations.FixedTimeEquals(posTokenHash, SHA256.HashData(Encoding.UTF8.GetBytes(token))))
            {
                response.Headers.WWWAuthenticate = "Bearer";
                return Results.Unauthorized();
            }

            return await next(context);
        });
        integration.MapPost("/scan", ScanAsync);
        integration.MapPost("/{id:guid}/confirm", ConfirmAsync);
    }

    private async Task<IResult> IssueAsync(PosLoyaltyClient pos, CustomerProfile profile,
        RewardQrRequest request, CancellationToken cancellation)
    {
        if (request.TierId is < 1 or > 5)
            return Results.BadRequest(new { Code = "invalid_tier" });

        Guid customer;
        try
        {
            if (await pos.LookupAsync(profile.PhoneNumber, cancellation) is not { } match ||
                !(await pos.RewardsAsync(match, cancellation)).Rewards.Any(r => r.TierId == request.TierId && r.Eligible))
                return Results.Conflict(new { Code = "reward_unavailable" });
            customer = match;
        }
        catch (Exception exception) when (exception is HttpRequestException or JsonException or InvalidDataException ||
            exception is OperationCanceledException && !cancellation.IsCancellationRequested)
        {
            return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
        }

        var id = Guid.NewGuid();
        var token = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        using var data = QRCodeGenerator.GenerateQrCode(token, QRCodeGenerator.ECCLevel.M);
        using var qr = new PngByteQRCode(data);
        var png = Convert.ToBase64String(qr.GetGraphic(5));

        await using var command = database.CreateCommand("""
            INSERT INTO reward_qr_codes (id, customer_id, pos_customer_ref, tier_id, token_hash, expires_at)
            VALUES (@id, @customer, @pos, @tier, @hash, clock_timestamp() + interval '5 minutes')
            RETURNING expires_at
            """);
        command.Parameters.AddWithValue("id", id);
        command.Parameters.AddWithValue("customer", profile.Id);
        command.Parameters.AddWithValue("pos", customer);
        command.Parameters.AddWithValue("tier", request.TierId);
        command.Parameters.AddWithValue("hash", TokenHash(token));
        await using var reader = await command.ExecuteReaderAsync(cancellation);
        await reader.ReadAsync(cancellation);
        return Results.Ok(new RewardQrCode(id, reader.GetFieldValue<DateTimeOffset>(0), png));
    }

    private async Task<IResult> StatusAsync(Guid customer, Guid id, CancellationToken cancellation)
    {
        await using var command = database.CreateCommand("""
            SELECT CASE WHEN confirmed_at IS NOT NULL THEN 'redeemed'
                        WHEN expires_at <= clock_timestamp() THEN 'expired'
                        WHEN checkout_id IS NOT NULL THEN 'scanned'
                        ELSE 'ready' END
            FROM reward_qr_codes WHERE id = @id AND customer_id = @customer
            """);
        command.Parameters.AddWithValue("id", id);
        command.Parameters.AddWithValue("customer", customer);
        return await command.ExecuteScalarAsync(cancellation) is string state
            ? Results.Ok(new RewardQrStatus(state))
            : Results.NotFound();
    }

    private async Task<IResult> ScanAsync(ScanRequest request, CancellationToken cancellation)
    {
        if (request.QrToken is not { Length: 64 } token || !token.All(Uri.IsHexDigit) || request.PosOrderId == Guid.Empty)
            return Results.BadRequest(new { Code = "invalid_qr" });

        await using var command = database.CreateCommand("""
            UPDATE reward_qr_codes
            SET checkout_id = @checkout
            WHERE token_hash = @hash AND expires_at > clock_timestamp() AND confirmed_at IS NULL
                AND customer_id IS NOT NULL
                AND (checkout_id IS NULL OR checkout_id = @checkout)
            RETURNING id, pos_customer_ref, tier_id, expires_at
            """);
        command.Parameters.AddWithValue("hash", TokenHash(token));
        command.Parameters.AddWithValue("checkout", request.PosOrderId);
        await using var reader = await command.ExecuteReaderAsync(cancellation);
        if (!await reader.ReadAsync(cancellation))
            return Results.Conflict(new { Code = "qr_unavailable" });

        return Results.Ok(new { RedemptionRef = reader.GetGuid(0), CustomerRef = reader.GetGuid(1),
            TierId = reader.GetInt32(2), ExpiresAt = reader.GetFieldValue<DateTimeOffset>(3) });
    }

    private async Task<IResult> ConfirmAsync(Guid id, ConfirmRequest request, CancellationToken cancellation)
    {
        if (request.PosOrderId == Guid.Empty || request.PosRedemptionId == Guid.Empty)
            return Results.BadRequest(new { Code = "invalid_confirmation" });

        // A trusted POS reports a committed sale. Delivery of that report can arrive after expiry.
        await using var command = database.CreateCommand("""
            UPDATE reward_qr_codes
            SET pos_redemption_id = @redemption, confirmed_at = coalesce(confirmed_at, clock_timestamp())
            WHERE id = @id AND checkout_id = @checkout
                AND (pos_redemption_id IS NULL OR pos_redemption_id = @redemption)
            """);
        command.Parameters.AddWithValue("id", id);
        command.Parameters.AddWithValue("checkout", request.PosOrderId);
        command.Parameters.AddWithValue("redemption", request.PosRedemptionId);

        try
        {
            if (await command.ExecuteNonQueryAsync(cancellation) == 1)
                return Results.Ok(new { RedemptionRef = id, State = "redeemed" });
        }
        catch (PostgresException exception) when (exception.SqlState == PostgresErrorCodes.UniqueViolation)
        {
            // A POS redemption ID can confirm only one QR.
        }

        return Results.Conflict(new { Code = "confirmation_conflict" });
    }

    private static byte[] TokenHash(string token) => SHA256.HashData(Encoding.ASCII.GetBytes(token));
    internal sealed record ScanRequest(string? QrToken, Guid PosOrderId);
    internal sealed record ConfirmRequest(Guid PosOrderId, Guid PosRedemptionId);
}
