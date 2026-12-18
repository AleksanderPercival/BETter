namespace BETter.Wallet.Services;

public sealed record AuthResult(
    Guid UserId,
    Guid WalletId,
    string Username,
    string Email,
    string AccessToken);
