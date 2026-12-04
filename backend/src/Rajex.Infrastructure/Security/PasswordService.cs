using Microsoft.AspNetCore.Identity;
using Rajex.Domain.Common;
using Rajex.Domain.Identity;

namespace Rajex.Infrastructure.Security;

/// <summary>PBKDF2 (HMAC-SHA512, 100k iterations, per-password salt) via ASP.NET Core Identity's hasher.</summary>
public class PasswordService
{
    private readonly PasswordHasher<User> _hasher = new();

    public string Hash(User user, string password) => _hasher.HashPassword(user, password);

    /// <returns>(valid, needsRehash)</returns>
    public (bool Valid, bool NeedsRehash) Verify(User user, string password)
    {
        if (string.IsNullOrEmpty(user.PasswordHash)) return (false, false);
        var r = _hasher.VerifyHashedPassword(user, user.PasswordHash, password);
        return (r != PasswordVerificationResult.Failed, r == PasswordVerificationResult.SuccessRehashNeeded);
    }

    public static void EnsureStrong(string password)
    {
        if (password.Length < 10)
            throw new BusinessRuleException("password.too_short", "Password must be at least 10 characters.");
        if (password.Length > 128)
            throw new BusinessRuleException("password.too_long", "Password must be at most 128 characters.");
        var classes = new[] { password.Any(char.IsLower), password.Any(char.IsUpper), password.Any(char.IsDigit), password.Any(c => !char.IsLetterOrDigit(c)) }.Count(x => x);
        if (classes < 3)
            throw new BusinessRuleException("password.too_weak", "Password must contain at least three of: lowercase, uppercase, digit, symbol.");
    }
}
