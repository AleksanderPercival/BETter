namespace BETter.Wallet.Ports;

public interface IPaymentGatewayPort
{
    Task<bool> AuthorizeDepositAsync(Guid userId, decimal amount, CancellationToken cancellationToken = default);
    Task<bool> ProcessWithdrawalAsync(Guid userId, decimal amount, CancellationToken cancellationToken = default);
}
