using System.Collections.Concurrent;

namespace SmartNutrition.Auth;

// Remembers the Auth project's Google provider status (GET /auth/v1/settings) briefly,
// so sign-in screens do not call Supabase on every readiness request. Registered as a
// singleton because the typed SupabaseAuthService client is transient.
public sealed class SupabaseProviderStatusCache
{
    public static readonly TimeSpan KnownStatusLifetime = TimeSpan.FromSeconds(60);
    public static readonly TimeSpan UnknownStatusLifetime = TimeSpan.FromSeconds(10);

    private readonly ConcurrentDictionary<string, Entry> _entries = new(StringComparer.Ordinal);
    private readonly TimeProvider _clock;

    public SupabaseProviderStatusCache(TimeProvider? clock = null)
    {
        _clock = clock ?? TimeProvider.System;
    }

    public bool TryGet(Uri authBaseUri, out bool? googleEnabled)
    {
        if (_entries.TryGetValue(authBaseUri.AbsoluteUri, out var entry) && entry.ExpiresAt > _clock.GetUtcNow())
        {
            googleEnabled = entry.GoogleEnabled;
            return true;
        }

        googleEnabled = null;
        return false;
    }

    // Returns true when the status changed since the last stored value.
    public bool Store(Uri authBaseUri, bool? googleEnabled)
    {
        var lifetime = googleEnabled is null ? UnknownStatusLifetime : KnownStatusLifetime;
        var next = new Entry(googleEnabled, _clock.GetUtcNow() + lifetime);
        var changed = true;
        _entries.AddOrUpdate(
            authBaseUri.AbsoluteUri,
            next,
            (_, previous) =>
            {
                changed = previous.GoogleEnabled != googleEnabled;
                return next;
            });
        return changed;
    }

    private sealed record Entry(bool? GoogleEnabled, DateTimeOffset ExpiresAt);
}
