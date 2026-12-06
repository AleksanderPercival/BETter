using System.Text.Json;

namespace BETter.Api.Contracts;

public sealed record SportEventResponse(
    Guid Id,
    string ExternalId,
    string Sport,
    string League,
    string StartTime,
    DateTimeOffset StartTimeUtc,
    string HomeTeam,
    string AwayTeam,
    string Status,
    bool IsLive,
    int? HomeScore,
    int? AwayScore,
    IReadOnlyList<MarketResponse> Markets);

public sealed record MarketResponse(
    Guid Id,
    string Name,
    bool IsSuspended,
    IReadOnlyList<SelectionResponse> Selections);

public sealed record SelectionResponse(
    Guid Id,
    string Name,
    decimal Odds,
    bool IsSuspended);

public sealed record DepositRequest(
    decimal Amount,
    Guid? UserId = null);

public sealed record WithdrawRequest(
    decimal Amount,
    Guid? UserId = null);

public sealed record WalletBalanceResponse(
    Guid UserId,
    Guid WalletId,
    decimal AvailableBalance,
    decimal FrozenBalance,
    decimal BonusBalance);

public sealed record LedgerEntryResponse(
    Guid Id,
    Guid WalletId,
    Guid? BetSlipId,
    string Type,
    decimal Amount,
    decimal AvailableBalanceAfter,
    decimal FrozenBalanceAfter,
    decimal BonusBalanceAfter,
    string Description,
    DateTimeOffset CreatedAt);

public sealed record UpdateBettingLimitsRequest(
    decimal? DailyDepositLimit,
    decimal? SingleDepositMaxLimit,
    decimal? MaxSingleStakeLimit,
    Guid? UserId = null);

public sealed record BettingLimitsResponse(
    Guid WalletId,
    decimal? DailyDepositLimit,
    decimal? SingleDepositMaxLimit,
    decimal? MaxSingleStakeLimit,
    DateTimeOffset UpdatedAt);

public sealed record SlipSelectionInput(
    Guid SportEventId,
    Guid MarketId,
    Guid SelectionId,
    decimal? Odds = null,
    string? EventName = null,
    string? MarketName = null,
    string? SelectionName = null);

public sealed record CalculateSlipRequest(
    decimal? Stake,
    decimal? GrossStake,
    bool IsTaxFreePromo = false,
    IReadOnlyList<SlipSelectionInput>? Items = null)
{
    public decimal EffectiveGrossStake => Stake ?? GrossStake ?? 0m;
}

public sealed record CalculateSlipResponse(
    string SlipType,
    decimal GrossStake,
    decimal NetStake,
    decimal TaxMultiplier,
    decimal TotalOdds,
    decimal PotentialPayout,
    bool IsWithinLimits,
    string? ValidationError = null);

public sealed record PlaceSlipRequest(
    decimal? Stake,
    decimal? GrossStake,
    string? SlipType = null,
    bool IsTaxFreePromo = false,
    Guid? UserId = null,
    IReadOnlyList<SlipSelectionInput>? Items = null)
{
    public decimal EffectiveGrossStake => Stake ?? GrossStake ?? 0m;
}

public sealed record PlaceSlipResponse(
    Guid SlipId,
    string Status,
    string SlipType,
    decimal GrossStake,
    decimal NetStake,
    decimal TaxMultiplier,
    decimal TotalOdds,
    decimal PotentialPayout,
    DateTimeOffset CreatedAt,
    decimal AvailableBalance,
    decimal FrozenBalance,
    decimal BonusBalance);

public sealed record ExecuteCashOutRequest(
    decimal? ExpectedAmount = null,
    Guid? UserId = null);

public sealed record CashOutQuoteResponse(
    Guid SlipId,
    Guid BetSlipId,
    bool IsAvailable,
    decimal CashoutAmount,
    decimal Amount,
    decimal MarginMultiplier,
    string? Reason = null,
    string? Message = null);

public sealed record CashOutExecutedResponse(
    Guid SlipId,
    string Status,
    decimal SettledPayout,
    decimal CashoutAmount,
    decimal Amount,
    DateTimeOffset SettledAt,
    decimal AvailableBalance,
    decimal FrozenBalance,
    decimal BonusBalance);

public sealed record SimulateGoalRequest(
    string? Side = null,
    string? Team = null);

public sealed record SimulateSuspendRequest(
    bool? IsSuspended = null,
    Guid? MarketId = null);

public sealed record SimulateFinishRequest(
    string? Status = null,
    string? Action = null,
    bool? IsVoid = null,
    int? HomeScore = null,
    int? AwayScore = null);

public static class OptionalJsonRequestReader
{
    private static readonly JsonSerializerOptions WebJsonOptions = new(JsonSerializerDefaults.Web);

    public static async Task<T?> ReadOptionalAsync<T>(HttpRequest request, CancellationToken cancellationToken = default)
        where T : class
    {
        if (request.ContentLength == 0)
        {
            return null;
        }

        request.EnableBuffering();
        using var reader = new StreamReader(request.Body, leaveOpen: true);
        var raw = await reader.ReadToEndAsync(cancellationToken);
        request.Body.Position = 0;

        if (string.IsNullOrWhiteSpace(raw))
        {
            return null;
        }

        return JsonSerializer.Deserialize<T>(raw, WebJsonOptions);
    }
}
