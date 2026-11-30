using BETter.Wallet.Ports;
using Microsoft.Extensions.Logging;

namespace BETter.Infrastructure.Adapters;

/// <summary>
/// Adapter symulatora zewnętrznego systemu płatności (AK-04) realizujący port IPaymentGatewayPort.
/// </summary>
public class SimulatedPaymentGatewayAdapter : IPaymentGatewayPort
{
    private readonly ILogger<SimulatedPaymentGatewayAdapter> _logger;

    public SimulatedPaymentGatewayAdapter(ILogger<SimulatedPaymentGatewayAdapter> logger)
    {
        _logger = logger;
    }

    public Task<bool> AuthorizeDepositAsync(
        Guid userId,
        decimal amount,
        CancellationToken cancellationToken = default)
    {
        var authorized = amount > 0m;
        _logger.LogInformation(
            "SimulatedPaymentGateway: deposit authorization for user {UserId}, amount {Amount:F2} PLN -> {Result}",
            userId,
            amount,
            authorized ? "APPROVED" : "DECLINED");

        return Task.FromResult(authorized);
    }

    public Task<bool> ProcessWithdrawalAsync(
        Guid userId,
        decimal amount,
        CancellationToken cancellationToken = default)
    {
        var processed = amount > 0m;
        _logger.LogInformation(
            "SimulatedPaymentGateway: withdrawal request for user {UserId}, amount {Amount:F2} PLN -> {Result}",
            userId,
            amount,
            processed ? "APPROVED" : "DECLINED");

        return Task.FromResult(processed);
    }
}
