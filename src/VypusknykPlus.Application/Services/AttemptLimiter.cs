using Microsoft.Extensions.Caching.Memory;

namespace VypusknykPlus.Application.Services;

public class TooManyRequestsException(string message = TooManyRequestsException.Text) : Exception(message)
{
    public const string Text = "Забагато спроб. Зачекайте кілька хвилин і спробуйте ще раз";
}

/// <summary>
/// Counts attempts per key (an e-mail, a user) in memory. The limits per IP address are in the API project;
/// this one also stops guessing one account's password from many addresses.
/// </summary>
public class AttemptLimiter(IMemoryCache cache)
{
    private sealed class Counter { public int Value; }

    private static readonly object Gate = new();

    /// <summary>Counts one more attempt. False when there have been more than <paramref name="max"/> since the window began.</summary>
    public bool TryAdd(string action, string who, int max, TimeSpan window)
    {
        Counter counter;
        lock (Gate)
        {
            counter = cache.GetOrCreate(Key(action, who), e =>
            {
                e.AbsoluteExpirationRelativeToNow = window;
                return new Counter();
            })!;
        }
        return Interlocked.Increment(ref counter.Value) <= max;
    }

    /// <summary>Password check: count before checking, forget after a success.</summary>
    public void AddLogin(string action, string who)
    {
        if (!TryAdd(action, who, 15, TimeSpan.FromMinutes(15))) throw new TooManyRequestsException();
    }

    public void Reset(string action, string who) => cache.Remove(Key(action, who));

    private static (string, string) Key(string action, string who) => ("attempts:" + action, who.Trim().ToLowerInvariant());
}
