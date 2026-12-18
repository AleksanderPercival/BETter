using BETter.Domain.Entities;

namespace BETter.Domain.Services;

public interface ICashOutService
{
    Task<CashOutOffer> CalculateCashOutOfferAsync(
        Guid betSlipId,
        CancellationToken cancellationToken = default);

    Task<BetSlip> ExecuteCashOutAsync(
        Guid userId,
        Guid betSlipId,
        decimal expectedAmount,
        CancellationToken cancellationToken = default);
}
