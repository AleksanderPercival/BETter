using BETter.Domain.Exceptions;
using BETter.Wallet.Entities;
using BETter.Wallet.Ports;

namespace BETter.Wallet.Services;

public class AuthService : IAuthService
{
    public const int MinPasswordLength = 8;
    public const decimal DefaultDailyDepositLimit = 50_000.00m;
    public const decimal DefaultSingleDepositMaxLimit = 10_000.00m;
    public const decimal DefaultMaxSingleStakeLimit = 10_000.00m;

    private readonly IUserRepository _userRepository;
    private readonly IWalletRepository _walletRepository;
    private readonly IPasswordHasher _passwordHasher;
    private readonly IJwtTokenGenerator _jwtTokenGenerator;
    private readonly TimeProvider _timeProvider;

    public AuthService(
        IUserRepository userRepository,
        IWalletRepository walletRepository,
        IPasswordHasher passwordHasher,
        IJwtTokenGenerator jwtTokenGenerator,
        TimeProvider? timeProvider = null)
    {
        ArgumentNullException.ThrowIfNull(userRepository);
        ArgumentNullException.ThrowIfNull(walletRepository);
        ArgumentNullException.ThrowIfNull(passwordHasher);
        ArgumentNullException.ThrowIfNull(jwtTokenGenerator);

        _userRepository = userRepository;
        _walletRepository = walletRepository;
        _passwordHasher = passwordHasher;
        _jwtTokenGenerator = jwtTokenGenerator;
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    public async Task<AuthResult> RegisterAsync(
        string username,
        string email,
        string password,
        bool isAdultConfirmed,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(username))
            throw new DomainException("Username cannot be empty.");
        if (string.IsNullOrWhiteSpace(email))
            throw new DomainException("Email cannot be empty.");
        if (string.IsNullOrWhiteSpace(password) || password.Length < MinPasswordLength)
            throw new DomainException($"Password must be at least {MinPasswordLength} characters long.");
        if (!isAdultConfirmed)
            throw new DomainException("Player must be at least 18 years old (adult confirmation required).");

        var normalizedUsername = username.Trim();
        var normalizedEmail = email.Trim().ToLowerInvariant();

        var userExists = await _userRepository.ExistsByEmailOrUsernameAsync(
            normalizedEmail,
            normalizedUsername,
            cancellationToken);

        if (userExists)
            throw new DomainException("A user with the given email or username already exists.");

        var passwordHash = _passwordHasher.Hash(password);
        if (string.IsNullOrWhiteSpace(passwordHash))
            throw new DomainException("Password hashing produced an empty hash.");

        var now = _timeProvider.GetUtcNow();
        var user = new User(
            Guid.NewGuid(),
            normalizedUsername,
            normalizedEmail,
            passwordHash,
            isAdultConfirmed,
            now);

        var walletId = Guid.NewGuid();
        var defaultLimits = new BettingLimits(
            Guid.NewGuid(),
            walletId,
            DefaultDailyDepositLimit,
            DefaultSingleDepositMaxLimit,
            DefaultMaxSingleStakeLimit,
            now);

        var wallet = new Entities.Wallet(
            walletId,
            user.Id,
            now,
            initialAvailableBalance: 0.00m,
            initialBonusBalance: 0.00m,
            bettingLimits: defaultLimits);

        await _userRepository.AddAsync(user, cancellationToken);
        await _walletRepository.AddAsync(wallet, cancellationToken);

        var token = _jwtTokenGenerator.GenerateToken(user);
        return new AuthResult(user.Id, wallet.Id, user.Username, user.Email, token);
    }

    public async Task<AuthResult> LoginAsync(
        string emailOrUsername,
        string password,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(emailOrUsername) || string.IsNullOrWhiteSpace(password))
            throw new DomainException("Invalid email/username or password.");

        var identifier = emailOrUsername.Trim();
        User? user;

        if (identifier.Contains('@'))
        {
            user = await _userRepository.GetByEmailAsync(identifier.ToLowerInvariant(), cancellationToken)
                ?? await _userRepository.GetByUsernameAsync(identifier, cancellationToken);
        }
        else
        {
            user = await _userRepository.GetByUsernameAsync(identifier, cancellationToken);
        }

        if (user is null || !_passwordHasher.Verify(password, user.PasswordHash))
            throw new DomainException("Invalid email/username or password.");

        var wallet = await _walletRepository.GetByUserIdAsync(user.Id, cancellationToken)
            ?? throw new DomainException($"Wallet for user {user.Id} was not found.");

        var token = _jwtTokenGenerator.GenerateToken(user);
        return new AuthResult(user.Id, wallet.Id, user.Username, user.Email, token);
    }
}
