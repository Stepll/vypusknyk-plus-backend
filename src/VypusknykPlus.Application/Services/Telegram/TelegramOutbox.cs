using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using VypusknykPlus.Application.Data;

namespace VypusknykPlus.Application.Services.Telegram;

public record OutgoingMessage(long Id, long TelegramId, string Text, List<TelegramButton> Buttons, string? FileId, string? FileKind);
/// <param name="Blocked">The person stopped the bot or deleted the account.</param>
/// <param name="RetryAfter">Seconds, when Telegram asks to wait.</param>
public record DeliveryResult(long Id, bool Ok, bool Blocked = false, int? RetryAfter = null);

/// <summary>The other end of the queue: the bot takes messages from here and reports what happened to them.</summary>
public class TelegramOutbox(AppDbContext db, ILogger<TelegramOutbox> logger)
{
    private const int MaxAttempts = 6;
    // "Your order is being made" two days later only confuses
    private static readonly TimeSpan Stale = TimeSpan.FromDays(2);

    public async Task<List<OutgoingMessage>> NextAsync(int limit)
    {
        var now = DateTime.UtcNow;
        var found = await db.TelegramMessages.AsNoTracking().Where(m => m.SentAt == null && m.NextTryAt <= now)
            .OrderBy(m => m.Id).Take(Math.Clamp(limit, 1, 100)).ToListAsync();
        var old = found.Where(m => now - m.CreatedAt > Stale).Select(m => m.Id).ToList();
        if (old.Count > 0)
        {
            db.TelegramMessages.RemoveRange(await db.TelegramMessages.Where(m => old.Contains(m.Id)).ToListAsync());
            await db.SaveChangesAsync();
            logger.LogWarning("Dropped {Count} Telegram messages that waited too long", old.Count);
        }
        return found.Where(m => !old.Contains(m.Id)).Select(m => new OutgoingMessage(m.Id, m.TelegramId, m.Text,
            m.Buttons is null ? [] : JsonSerializer.Deserialize<List<TelegramButton>>(m.Buttons)!, m.FileId, m.FileKind)).ToList();
    }

    public async Task ReportAsync(List<DeliveryResult> results)
    {
        var ids = results.Select(r => r.Id).ToList();
        var messages = await db.TelegramMessages.Where(m => ids.Contains(m.Id) && m.SentAt == null).ToListAsync();
        foreach (var message in messages)
        {
            var result = results.First(r => r.Id == message.Id);
            if (result.Ok)
            {
                // The key stays to stop a repeat, the text about a person does not
                if (message.Key is null) db.TelegramMessages.Remove(message);
                else (message.SentAt, message.Text, message.Buttons, message.FileId) = (DateTime.UtcNow, "", null, null);
            }
            else if (result.Blocked)
            {
                if (await db.TelegramAccounts.FirstOrDefaultAsync(a => a.TelegramId == message.TelegramId) is { } account) account.IsBlocked = true;
                db.TelegramMessages.Remove(message);
            }
            else if (result.RetryAfter is { } wait)
                message.NextTryAt = DateTime.UtcNow.AddSeconds(Math.Clamp(wait, 1, 3600));
            else if (++message.Attempts >= MaxAttempts)
            {
                db.TelegramMessages.Remove(message);
                logger.LogError("Telegram message {Id} was not delivered after {Attempts} attempts", message.Id, message.Attempts);
            }
            else message.NextTryAt = DateTime.UtcNow.AddSeconds(15 * Math.Pow(2, message.Attempts));
        }
        await db.SaveChangesAsync();
    }
}
