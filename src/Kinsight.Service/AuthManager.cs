using System.Collections.Concurrent;
using System.Security.Cryptography;
using Kinsight.Core;

namespace Kinsight.Service;

/// <summary>
/// Password check and short-lived session tokens for the dashboard.
/// Repeated wrong passwords lock the login with an increasing delay.
/// </summary>
internal sealed class AuthManager(ConfigStore config, Database db)
{
    private static readonly TimeSpan TokenLifetime = TimeSpan.FromHours(8);
    private const int FreeAttempts = 5;

    private readonly ConcurrentDictionary<string, DateTime> _tokens = new();
    private readonly Lock _lock = new();
    private int _failures;
    private DateTime _lockedUntil = DateTime.MinValue;

    public bool PasswordSet => !string.IsNullOrEmpty(config.Current.PasswordHash);

    public static string? ValidateNewPassword(string? password)
    {
        if (string.IsNullOrEmpty(password) || password.Length < 6) return "Password must be at least 6 characters.";
        if (password.Length > 256) return "Password is too long.";
        return null;
    }

    public (string? Token, string? Error) Setup(string? password)
    {
        lock (_lock)
        {
            if (PasswordSet) return (null, "A password has already been set.");
            if (ValidateNewPassword(password) is { } error) return (null, error);
            config.Update(c => c.PasswordHash = PasswordHasher.Hash(password!));
            return (IssueToken(), null);
        }
    }

    public (string? Token, string? Error, int RetryAfterSeconds) Login(string? password)
    {
        lock (_lock)
        {
            if (!PasswordSet) return (null, "No password has been set yet.", 0);
            var now = DateTime.UtcNow;
            if (now < _lockedUntil)
            {
                var wait = (int)Math.Ceiling((_lockedUntil - now).TotalSeconds);
                return (null, $"Too many wrong attempts. Try again in {wait} seconds.", wait);
            }

            if (password is not null && PasswordHasher.Verify(password, config.Current.PasswordHash!))
            {
                _failures = 0;
                db.InsertEvent(new ActivityEvent { Time = Now(), Kind = EventKinds.Login, Detail = "Dashboard unlocked" });
                return (IssueToken(), null, 0);
            }

            _failures++;
            db.InsertEvent(new ActivityEvent { Time = Now(), Kind = EventKinds.LoginFailed, Detail = $"Wrong password (attempt {_failures})" });
            if (_failures >= FreeAttempts)
            {
                var seconds = Math.Min(900, 30 * (1 << Math.Min(5, _failures - FreeAttempts)));
                _lockedUntil = now.AddSeconds(seconds);
                return (null, $"Too many wrong attempts. Try again in {seconds} seconds.", seconds);
            }
            return (null, "Wrong password.", 0);
        }
    }

    public bool Validate(string? token)
    {
        if (string.IsNullOrEmpty(token) || !_tokens.TryGetValue(token, out var expires)) return false;
        if (DateTime.UtcNow > expires)
        {
            _tokens.TryRemove(token, out _);
            return false;
        }
        return true;
    }

    public void Logout(string? token)
    {
        if (token is not null) _tokens.TryRemove(token, out _);
    }

    public string? ChangePassword(string? current, string? next)
    {
        lock (_lock)
        {
            if (current is null || !PasswordHasher.Verify(current, config.Current.PasswordHash ?? ""))
                return "Current password is wrong.";
            if (ValidateNewPassword(next) is { } error) return error;
            config.Update(c => c.PasswordHash = PasswordHasher.Hash(next!));
            _tokens.Clear();
            return null;
        }
    }

    public bool CheckPassword(string? password) =>
        password is not null && PasswordHasher.Verify(password, config.Current.PasswordHash ?? "");

    private string IssueToken()
    {
        var token = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        _tokens[token] = DateTime.UtcNow + TokenLifetime;
        return token;
    }

    private static long Now() => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
}
