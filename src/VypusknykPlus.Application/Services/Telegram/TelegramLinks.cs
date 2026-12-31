using System.Security.Cryptography;
using Microsoft.Extensions.Caching.Memory;

namespace VypusknykPlus.Application.Services.Telegram;

/// <summary>What a one-time link connects: an account of a buyer, an admin or one order made without an account.</summary>
public enum TelegramLinkKind { Buyer, Admin, Order }
public record TelegramLinkTarget(TelegramLinkKind Kind, long Id);

/// <summary>One-time codes of the links "connect Telegram". In memory: a restart only means pressing the button again.</summary>
public class TelegramLinks(IMemoryCache cache)
{
    public static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(10);
    private static readonly object Gate = new();

    public string Create(TelegramLinkTarget target)
    {
        // Telegram allows up to 64 letters, digits, _ and - after ?start=
        var code = Convert.ToHexString(RandomNumberGenerator.GetBytes(24)).ToLowerInvariant();
        cache.Set(Key(code), target, Lifetime);
        return code;
    }

    public TelegramLinkTarget? Peek(string? code) => cache.Get<TelegramLinkTarget>(Key(code));

    public TelegramLinkTarget? Take(string? code)
    {
        lock (Gate)
        {
            var target = Peek(code);
            cache.Remove(Key(code));
            return target;
        }
    }

    private static (string, string) Key(string? code) => ("telegram-link", code ?? "");
}
