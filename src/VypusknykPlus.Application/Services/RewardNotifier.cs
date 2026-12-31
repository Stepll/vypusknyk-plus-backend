using System.Net;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using VypusknykPlus.Application.Data;
using VypusknykPlus.Application.DTOs.Promotions;
using VypusknykPlus.Application.Entities;
using VypusknykPlus.Application.Services.Telegram;

namespace VypusknykPlus.Application.Services;

/// <summary>Tells the buyer about the discounts they earned with tasks: by e-mail and in Telegram, about each one once.</summary>
public interface IRewardNotifier
{
    /// <param name="afterOrder">The address has just been used for an order. Otherwise the letter waits until the address is confirmed:
    /// anybody can register with somebody else's one.</param>
    Task AnnounceAsync(long userId, bool afterOrder);
}

public class RewardNotifier(AppDbContext db, IPromotionService promotions, IEmailService email, ITelegramNotifier telegram,
    IOptions<EmailSettings> addresses) : IRewardNotifier
{
    public async Task AnnounceAsync(long userId, bool afterOrder)
    {
        var user = await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == userId);
        if (user is null or { IsGuest: true }) return; // a guest has no page with discounts
        var page = $"{addresses.Value.FrontendUrl.TrimEnd('/')}/account?tab=discounts";

        var rewards = await NewAsync(userId);
        foreach (var (done, card) in rewards)
            await telegram.ToUserAsync(userId, $"🎁 Завдання «{TelegramNotifier.E(done.Task.Name)}» виконано! Ваша знижка: <b>{Discount(card)}</b>{Terms(card)}.\n"
                + "Вона вже у вашому кабінеті, виберіть її під час оформлення замовлення на сайті.", [new("Мої знижки", Url: page)], key: $"task:{done.Id}");

        if (rewards.Count == 0 || user.Email is null || !user.IsEmailVerified && !afterOrder) return;
        await using (var transaction = await RowLock.BeginAsync(db))
        {
            // Of two events at once only one sends the letter
            await RowLock.UserAsync(db, userId);
            var ids = rewards.Select(r => r.Done.Id).ToList();
            var free = await db.UserTaskProgresses.Where(p => ids.Contains(p.Id) && p.EmailedAt == null).ToListAsync();
            rewards = rewards.Where(r => free.Contains(r.Done)).ToList();
            foreach (var (done, _) in rewards) done.EmailedAt = DateTime.UtcNow;
            await db.SaveChangesAsync();
            if (transaction is not null) await transaction.CommitAsync();
        }
        if (rewards.Count == 0) return;

        try
        {
            await email.SendRawEmailAsync(user.Email, Subject(rewards.Select(r => r.Card).ToList()), Body(user.FullName, rewards.Select(r => (r.Done.Task.Name, r.Card)), page));
        }
        catch
        {
            foreach (var (done, _) in rewards) done.EmailedAt = null; // the next event tries again
            await db.SaveChangesAsync();
            throw;
        }
    }

    // Only what still works: a code may be finished, turned off or already used
    private async Task<List<(UserTaskProgress Done, PromoCodeCardResponse Card)>> NewAsync(long userId)
    {
        var done = await db.UserTaskProgresses.Include(p => p.Task)
            .Where(p => p.UserId == userId && p.CompletedAt != null && p.EmailedAt == null).OrderBy(p => p.Id).ToListAsync();
        if (done.Count == 0) return [];
        var cards = (await promotions.GetMyCardsAsync(userId)).ToDictionary(c => c.Id);
        return done.Where(p => cards.ContainsKey(p.Task.RewardPromoCodeId)).Select(p => (p, cards[p.Task.RewardPromoCodeId])).ToList();
    }

    private static string Subject(List<PromoCodeCardResponse> cards) =>
        cards.Count == 1 ? $"Ваша знижка {Discount(cards[0])} — Випускник+" : "Ваші знижки за виконані завдання — Випускник+";

    public static string Body(string? name, IEnumerable<(string Task, PromoCodeCardResponse Card)> rewards, string url)
    {
        var lines = string.Join("\n", rewards.Select(r =>
            $"<p>Завдання «{WebUtility.HtmlEncode(r.Task)}» виконано. Ваша знижка: <strong>{Discount(r.Card)}</strong>{Terms(r.Card)}.</p>"));
        return $"""
            <div style="font-family: Arial, sans-serif; max-width: 600px; margin: 0 auto;">
                <h2 style="color: #e91e8c;">Випускник+</h2>
                <p>{EmailService.Greeting(name)}</p>
                {lines}
                <p>Усі ваші знижки є в кабінеті. Потрібну можна вибрати, коли оформлюєте замовлення на сайті.</p>
                <p style="text-align: center; margin: 30px 0;">
                    <a href="{url}"
                       style="background-color: #e91e8c; color: white; padding: 12px 30px;
                              text-decoration: none; border-radius: 6px; font-size: 16px;">
                        Мої знижки
                    </a>
                </p>
                <p style="color: #666; font-size: 14px; margin-top: 30px;">
                    З повагою,<br/>Команда Випускник+
                </p>
            </div>
            """;
    }

    private static string Discount(PromoCodeCardResponse card) =>
        card.DiscountType == nameof(DiscountType.Percentage) ? $"{card.DiscountValue:0.##}%" : $"{card.DiscountValue:0.##} грн";

    private static string Terms(PromoCodeCardResponse card)
    {
        var terms = new List<string>();
        if (card.MinOrderAmount is > 0) terms.Add($"для замовлень від {card.MinOrderAmount:0.##} грн");
        if (card.EndsAt is { } end) terms.Add($"до {KyivTime.From(end):dd.MM.yyyy}");
        return terms.Count == 0 ? "" : $" ({string.Join(", ", terms)})";
    }
}
