using BETter.Wallet.Entities;

namespace BETter.Wallet.Ports;

public interface IJwtTokenGenerator
{
    string GenerateToken(User user);
}
