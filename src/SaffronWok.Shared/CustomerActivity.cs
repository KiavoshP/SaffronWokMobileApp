namespace SaffronWok.Shared;

public sealed record CustomerOrderPage(IReadOnlyList<CustomerOrder> Orders, string? NextCursor);
public sealed record CustomerOrder(string OrderId, string? OrderNumber, DateTimeOffset PlacedAt, string Status,
    string Currency, int TotalCents, IReadOnlyList<CustomerOrderLine> Items);
public sealed record CustomerOrderLine(string LineId, string Name, int Quantity, string? Description,
    string? Notes, int UnitPriceCents, int TotalCents, string? PhotoUrl, string? ThumbnailUrl);
public sealed record CustomerRewards(int Points, IReadOnlyList<CustomerReward> Rewards, bool QrEnabled = false);
public sealed record CustomerReward(int TierId, string Name, string? Description, int PointsRequired, bool Eligible);
public sealed record RewardQrRequest(int TierId);
public sealed record RewardQrCode(Guid RedemptionRef, DateTimeOffset ExpiresAt, string PngBase64);
public sealed record RewardQrStatus(string State);
