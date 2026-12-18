namespace BETter.Wallet.Services;

public interface IAuthService
{
    Task<AuthResult> RegisterAsync(
        string username,
        string email,
        string password,
        bool isAdultConfirmed,
        CancellationToken cancellationToken = default);

    Task<AuthResult> LoginAsync(
        string emailOrUsername,
        string password,
        CancellationToken cancellationToken = default);
}
