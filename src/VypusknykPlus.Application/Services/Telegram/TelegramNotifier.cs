using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using VypusknykPlus.Application.Data;
using VypusknykPlus.Application.Entities;

namespace VypusknykPlus.Application.Services.Telegram;

/// <summary>
/// A button under a message: an address or an action the bot knows. Actions:
/// "o:{id}" the buyer's order, "ao:{number}" an order for an admin, "ap:{number}" record its payment, "ac:{conversation}" answer in the chat, "chat" write to a manager.
/// </summary>
public record TelegramButton(string Text, string? Action = null, string? Url = null);
/// <param name="Id">By which Telegram knows a file the bot has received. Null for a file of a chat message, which the bot takes from the API.</param>
/// <param name="Kind">"photo" or "document"</param>
public record TelegramFile(string? Id, string Kind, long? ChatMessageId = null);

/// <summary>Queues messages for the bot. Does nothing until the bot is set up.</summary>
public interface ITelegramNotifier
{
    /// <summary>To the buyer of the order, once per kind. Nothing happens if they do not use the bot.</summary>
    Task ToBuyerAsync(Order order, string kind, string html);
    /// <param name="key">A message with the same key is not sent to the person again.</param>
    /// <returns>Whether the user has the bot.</returns>
    Task<bool> ToUserAsync(long userId, string html, IEnumerable<TelegramButton> buttons, TelegramFile? file = null, string? key = null);
    /// <summary>To every admin who may open the page. Returns how many there are.</summary>
    Task<int> ToAdminsAsync(string page, string html, IEnumerable<TelegramButton> buttons, TelegramFile? file = null);
    /// <summary>To the chosen ones, if they are still connected admins.</summary>
    Task ToChosenAdminsAsync(IEnumerable<string> telegramIds, string html, IEnumerable<TelegramButton> buttons);
}

public class TelegramNotifier(AppDbContext db, IAdminAccessService access, IOptions<TelegramSettings> settings) : ITelegramNotifier
{
    /// <summary>For everything typed by people: the bot sends HTML.</summary>
    public static string E(string? text) => (text ?? "").Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;");

    public async Task ToBuyerAsync(Order order, string kind, string html)
    {
        if (!settings.Value.IsEnabled) return;
        var buyer = await db.TelegramAccounts.AsNoTracking().Where(a => !a.IsBlocked)
            .Where(a => order.UserId != null && a.UserId == order.UserId && !a.User!.IsGuest || order.GuestToken != null && a.GuestToken == order.GuestToken
                || a.TelegramId == order.TelegramId)
            .OrderByDescending(a => a.TelegramId == order.TelegramId)
            .Select(a => (long?)a.TelegramId).FirstOrDefaultAsync();
        if (buyer is { } id) await QueueAsync([id], html, [new("Відкрити замовлення", $"o:{order.Id}")], null, $"order:{order.Id}:{kind}");
    }

    public async Task<bool> ToUserAsync(long userId, string html, IEnumerable<TelegramButton> buttons, TelegramFile? file = null, string? key = null)
    {
        if (!settings.Value.IsEnabled) return false;
        var id = await db.TelegramAccounts.Where(a => a.UserId == userId && !a.IsBlocked).Select(a => (long?)a.TelegramId).FirstOrDefaultAsync();
        if (id is null) return false;
        await QueueAsync([id.Value], html, buttons, file, key);
        return true;
    }

    public async Task<int> ToAdminsAsync(string page, string html, IEnumerable<TelegramButton> buttons, TelegramFile? file = null)
    {
        var ids = await AdminsAsync(a => a.Can(page));
        await QueueAsync(ids, html, buttons, file, null);
        return ids.Count;
    }

    public async Task ToChosenAdminsAsync(IEnumerable<string> telegramIds, string html, IEnumerable<TelegramButton> buttons)
    {
        var chosen = telegramIds.ToHashSet();
        if (chosen.Count == 0) return;
        await QueueAsync((await AdminsAsync(_ => true)).Where(id => chosen.Contains(id.ToString())).ToList(), html, buttons, null, null);
    }

    private async Task<List<long>> AdminsAsync(Func<AdminAccess, bool> allowed)
    {
        if (!settings.Value.IsEnabled) return [];
        var result = new List<long>();
        foreach (var a in await db.TelegramAccounts.AsNoTracking().Where(a => a.AdminId != null && !a.IsBlocked).ToListAsync())
            if (await access.GetAsync(a.AdminId!.Value) is { } rights && rights.Stamp == a.AdminStamp && allowed(rights))
                result.Add(a.TelegramId);
        return result;
    }

    private async Task QueueAsync(List<long> to, string html, IEnumerable<TelegramButton> buttons, TelegramFile? file, string? key)
    {
        var rows = buttons.ToList();
        var now = DateTime.UtcNow;
        foreach (var id in to)
        {
            if (key is not null && await db.TelegramMessages.AnyAsync(m => m.TelegramId == id && m.Key == key)) continue;
            var message = new TelegramMessage
            {
                TelegramId = id, Text = html, Buttons = rows.Count > 0 ? JsonSerializer.Serialize(rows) : null,
                FileId = file?.Id, FileKind = file?.Kind, ChatMessageId = file?.ChatMessageId, Key = key, CreatedAt = now, NextTryAt = now,
            };
            db.TelegramMessages.Add(message);
            try { await db.SaveChangesAsync(); }
            // Two simultaneous calls about the same event: the unique index lets one through
            catch (DbUpdateException) when (key is not null) { db.Entry(message).State = EntityState.Detached; }
        }
    }
}
