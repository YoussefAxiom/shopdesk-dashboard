using System.Collections.Concurrent;

namespace ShopDesk.Dashboard.Services;

/// <summary>
/// Locks an account for a while after repeated wrong passwords, so a slow online
/// guess cannot keep going forever. Held in memory: this app runs one instance.
/// </summary>
public interface ILoginThrottle
{
    bool IsLocked(string key, out TimeSpan remaining);
    void RecordFailure(string key);
    void Reset(string key);
}

public sealed class LoginThrottle : ILoginThrottle
{
    public const int MaxFailures = 5;
    public static readonly TimeSpan Lockout = TimeSpan.FromMinutes(15);

    private sealed record Attempts(int Count, DateTimeOffset? LockedUntil);

    private readonly ConcurrentDictionary<string, Attempts> _state = new(StringComparer.OrdinalIgnoreCase);
    private readonly TimeProvider _time;

    public LoginThrottle(TimeProvider? time = null) => _time = time ?? TimeProvider.System;

    public bool IsLocked(string key, out TimeSpan remaining)
    {
        remaining = TimeSpan.Zero;
        if (!_state.TryGetValue(key, out var attempts) || attempts.LockedUntil is null)
        {
            return false;
        }

        var now = _time.GetUtcNow();
        if (attempts.LockedUntil > now)
        {
            remaining = attempts.LockedUntil.Value - now;
            return true;
        }

        _state.TryRemove(key, out _);
        return false;
    }

    public void RecordFailure(string key)
    {
        var now = _time.GetUtcNow();
        _state.AddOrUpdate(
            key,
            _ => new Attempts(1, null),
            (_, existing) =>
            {
                if (existing.LockedUntil is not null && existing.LockedUntil <= now)
                {
                    return new Attempts(1, null);
                }

                var count = existing.Count + 1;
                return count >= MaxFailures
                    ? new Attempts(count, now + Lockout)
                    : new Attempts(count, null);
            });
    }

    public void Reset(string key) => _state.TryRemove(key, out _);
}
