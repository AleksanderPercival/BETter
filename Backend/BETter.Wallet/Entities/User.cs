using BETter.Domain.Exceptions;

namespace BETter.Wallet.Entities;

public class User
{
    public Guid Id { get; private set; }
    public string Username { get; private set; } = string.Empty;
    public string Email { get; private set; } = string.Empty;
    public string PasswordHash { get; private set; } = string.Empty;
    public bool IsAdultConfirmed { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }

    private User() { }

    public User(
        Guid id,
        string username,
        string email,
        string passwordHash,
        bool isAdultConfirmed,
        DateTimeOffset createdAt)
    {
        if (id == Guid.Empty)
            throw new DomainException("User Id cannot be empty.");
        if (string.IsNullOrWhiteSpace(username))
            throw new DomainException("Username cannot be empty.");
        if (string.IsNullOrWhiteSpace(email) || !email.Contains('@'))
            throw new DomainException("A valid email address is required.");
        if (string.IsNullOrWhiteSpace(passwordHash))
            throw new DomainException("PasswordHash cannot be empty.");
        if (!isAdultConfirmed)
            throw new DomainException("Player must be at least 18 years old (adult confirmation required).");

        Id = id;
        Username = username.Trim();
        Email = email.Trim();
        PasswordHash = passwordHash;
        IsAdultConfirmed = true;
        CreatedAt = createdAt;
    }
}
