namespace BETter.Domain.Services;

public sealed record CashOutOffer(
    Guid BetSlipId,
    bool IsAvailable,
    decimal CashOutAmount,
    decimal MarginMultiplier,
    string? UnavailableReason = null)
{
    public static CashOutOffer Available(Guid betSlipId, decimal cashOutAmount, decimal marginMultiplier) =>
        new(betSlipId, IsAvailable: true, cashOutAmount, marginMultiplier);

    public static CashOutOffer Unavailable(Guid betSlipId, decimal marginMultiplier, string reason) =>
        new(betSlipId, IsAvailable: false, CashOutAmount: 0.00m, marginMultiplier, reason);
}
