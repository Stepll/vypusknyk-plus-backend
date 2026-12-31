using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using VypusknykPlus.Application.Data;
using VypusknykPlus.Application.Entities;

namespace VypusknykPlus.Application.Services.Telegram;

public record BotBuyer(string FullName, string? Phone, string? Email, bool IsEmailVerified);
public record BotAdmin(string Name, bool IsSuperAdmin, IReadOnlyCollection<string> Pages);
/// <summary>Who writes to the bot. Account is null without an account in the shop, Admin is null for everybody but admins.</summary>
public record BotProfile(BotBuyer? Account, BotAdmin? Admin, string ShopUrl, string? AdminUrl);

public record BotHelloRequest(string? Name, string? Username);
/// <param name="PhoneVerified">The phone came as the person's own Telegram contact, it was not typed.</param>
public record BotRegisterRequest(string? FullName, string? Phone, bool PhoneVerified, string? Email);
public record BotLinkRequest(string? Code, bool Confirmed);
/// <summary>Shown before connecting: a link sent by somebody else would connect this Telegram to a stranger's account.</summary>
/// <param name="OrderId">The link is about this one order, it gives nobody anything else, so there is nothing to ask about.</param>
public record BotLinkResponse(bool IsAdmin, string Name, string? Email, bool Done, long? OrderId = null);

/// <param name="IsAvailable">False until the bot is set up on the server.</param>
public record TelegramConnection(bool IsAvailable, bool IsConnected, string? Name = null, string? Username = null);
public record TelegramLinkResponse(string Url);
/// <summary>For the page of an order made without an account. Url is null when there is nothing to connect.</summary>
public record TelegramInvite(bool IsConnected, string? Url);
public record ConnectAdminTelegramRequest(string? Password);

/// <summary>Who is who: connects people in Telegram with accounts of the shop and with admins.</summary>
public class TelegramAccounts(AppDbContext db, IAdminAccessService access, IAdminAuthService adminAuth, IAuthService auth, IOrderService orders,
    TelegramLinks links, AttemptLimiter attempts, IOptions<TelegramSettings> settings, IOptions<EmailSettings> addresses)
{
    // ─── In the bot ───────────────────────────────────────────────────────────

    public async Task<BotProfile> HelloAsync(long telegramId, BotHelloRequest request)
    {
        var account = await FindAsync(telegramId);
        if (account is null)
        {
            account = new TelegramAccount
            {
                TelegramId = telegramId, CreatedAt = DateTime.UtcNow, GuestToken = Guid.NewGuid().ToString(),
            };
            db.TelegramAccounts.Add(account);
        }
        (account.Name, account.Username, account.IsBlocked) = (Cut(request.Name, 200) ?? "Telegram", Cut(request.Username, 64), false);
        try { await db.SaveChangesAsync(); }
        catch (DbUpdateException)
        {
            // Two first messages at once: the other one has just added the same person
            db.Entry(account).State = EntityState.Detached;
            account = await FindAsync(telegramId) ?? throw new InvalidOperationException("Telegram account was not saved");
        }
        return await ProfileAsync(account);
    }

    public async Task<TelegramAccount> GetAsync(long telegramId) =>
        await FindAsync(telegramId) ?? throw new KeyNotFoundException("Натисніть /start, щоб почати");

    public async Task<BotLinkResponse> LinkAsync(long telegramId, BotLinkRequest request)
    {
        var account = await GetAsync(telegramId);
        var target = (request.Confirmed ? links.Take(request.Code) : links.Peek(request.Code))
            ?? throw new ArgumentException("Посилання вже не діє. Створіть нове на сайті: воно працює 10 хвилин і лише один раз");
        return target.Kind switch
        {
            TelegramLinkKind.Admin => await LinkAdminAsync(account, target.Id, request.Confirmed),
            TelegramLinkKind.Order => await LinkOrderAsync(account, target.Id, request.Confirmed),
            _ => await LinkBuyerAsync(account, target.Id, request.Confirmed),
        };
    }

    private async Task<BotLinkResponse> LinkOrderAsync(TelegramAccount account, long orderId, bool confirmed)
    {
        var order = await db.Orders.FirstOrDefaultAsync(o => o.Id == orderId) ?? throw new KeyNotFoundException("Замовлення не знайдено");
        if (confirmed)
        {
            order.TelegramId = account.TelegramId;
            await db.SaveChangesAsync();
        }
        return new(false, order.OrderNumber, null, confirmed, order.Id);
    }

    private async Task<BotLinkResponse> LinkBuyerAsync(TelegramAccount account, long userId, bool confirmed)
    {
        var user = await db.Users.FirstOrDefaultAsync(u => u.Id == userId && !u.IsGuest) ?? throw new KeyNotFoundException("Акаунт не знайдено");
        if (confirmed)
        {
            foreach (var other in await db.TelegramAccounts.Where(a => a.UserId == userId && a.TelegramId != account.TelegramId).ToListAsync()) other.UserId = null;
            await db.SaveChangesAsync(); // the index allows one Telegram per account
            await MoveChatAsync(account.User, userId);
            account.UserId = userId;
            await db.SaveChangesAsync();
            await orders.ClaimGuestOrdersAsync(userId, account.GuestToken, account.TelegramId);
        }
        return new(false, user.FullName, Mask(user.Email), confirmed);
    }

    private async Task<BotLinkResponse> LinkAdminAsync(TelegramAccount account, long adminId, bool confirmed)
    {
        var rights = await access.GetAsync(adminId) ?? throw new KeyNotFoundException("Адміна не знайдено");
        var name = await AdminNameAsync(adminId);
        if (confirmed)
        {
            foreach (var other in await db.TelegramAccounts.Where(a => a.AdminId == adminId && a.TelegramId != account.TelegramId).ToListAsync())
                (other.AdminId, other.AdminStamp) = (null, null);
            await db.SaveChangesAsync();
            (account.AdminId, account.AdminStamp) = (adminId, rights.Stamp);
            await LogAsync(adminId, name, null, Title(account));
            await db.SaveChangesAsync();
        }
        return new(true, name, null, confirmed);
    }

    public async Task<BotProfile> RegisterAsync(long telegramId, BotRegisterRequest request)
    {
        var account = await GetAsync(telegramId);
        if (account.User is { IsGuest: false }) throw new ArgumentException("Ви вже маєте акаунт");
        if (!attempts.TryAdd("telegram-register", telegramId.ToString(), 10, TimeSpan.FromHours(1))) throw new TooManyRequestsException();
        var user = await auth.RegisterFromTelegramAsync(account.User, request.FullName, request.Phone, request.PhoneVerified, request.Email);
        account.UserId = user.Id;
        account.User = user;
        await db.SaveChangesAsync();
        await orders.ClaimGuestOrdersAsync(user.Id, account.GuestToken, account.TelegramId);
        return await ProfileAsync(account);
    }

    public async Task DisconnectBuyerAsync(long telegramId)
    {
        var account = await GetAsync(telegramId);
        (account.UserId, account.User) = (null, null);
        await db.SaveChangesAsync();
    }

    /// <summary>Rights of the admin behind this Telegram, or null when it opens nothing.</summary>
    public async Task<(AdminAccess Access, string Name)?> AdminAsync(long telegramId) =>
        await db.TelegramAccounts.AsNoTracking().FirstOrDefaultAsync(a => a.TelegramId == telegramId) is { } account ? await AdminAsync(account) : null;

    private async Task<(AdminAccess, string)?> AdminAsync(TelegramAccount account) =>
        account.AdminId is { } id && await access.GetAsync(id) is { } rights && rights.Stamp == account.AdminStamp ? (rights, await AdminNameAsync(id)) : null;

    /// <summary>The chat needs a user: without an account it is a guest, as after an order without an account.</summary>
    public async Task<long> ChatUserAsync(TelegramAccount account)
    {
        if (account.UserId is { } id) return id;
        var now = DateTime.UtcNow;
        account.User = new User { IsGuest = true, FullName = account.Name, CreatedAt = now, UpdatedAt = now };
        await db.SaveChangesAsync();
        return account.UserId!.Value;
    }

    // ─── On the site and in the panel ─────────────────────────────────────────

    public async Task<TelegramConnection> BuyerConnectionAsync(long userId) =>
        Connection(await db.TelegramAccounts.AsNoTracking().FirstOrDefaultAsync(a => a.UserId == userId));

    public TelegramLinkResponse CreateBuyerLink(long userId) => Link(new(TelegramLinkKind.Buyer, userId));

    /// <summary>
    /// For an order made without an account. The token proves that it is their own, like on the page with orders of the device.
    /// Only this order: others from the same device may be somebody else's, a school computer has many users.
    /// </summary>
    public async Task<TelegramInvite> InviteAsync(string guestToken, long orderId)
    {
        var order = await db.Orders.AsNoTracking().Confirmed(db).FirstOrDefaultAsync(o => o.Id == orderId && o.GuestToken == guestToken)
            ?? throw new KeyNotFoundException("Замовлення не знайдено");
        if (!settings.Value.IsEnabled) return new(false, null);
        return order.TelegramId is null ? new(false, Link(new(TelegramLinkKind.Order, orderId)).Url) : new(true, null);
    }

    public async Task DisconnectUserAsync(long userId)
    {
        foreach (var account in await db.TelegramAccounts.Where(a => a.UserId == userId).ToListAsync()) account.UserId = null;
        await db.SaveChangesAsync();
    }

    public async Task<TelegramConnection> AdminConnectionAsync(long adminId)
    {
        var account = await db.TelegramAccounts.AsNoTracking().FirstOrDefaultAsync(a => a.AdminId == adminId);
        return Connection(account is not null && await AdminAsync(account) is not null ? account : null);
    }

    public async Task<TelegramLinkResponse> CreateAdminLinkAsync(long adminId, string? password)
    {
        // It works much longer than a session, so an open panel alone must not be enough
        await adminAuth.CheckPasswordAsync(adminId, password);
        return Link(new(TelegramLinkKind.Admin, adminId));
    }

    public async Task DisconnectAdminAsync(long adminId)
    {
        foreach (var account in await db.TelegramAccounts.Where(a => a.AdminId == adminId).ToListAsync())
        {
            await LogAsync(adminId, await AdminNameAsync(adminId), Title(account), null);
            (account.AdminId, account.AdminStamp) = (null, null);
        }
        await db.SaveChangesAsync();
    }

    /// <summary>Telegram ids of connected admins by admin id, to choose who gets notifications.</summary>
    public async Task<Dictionary<long, long>> AdminTelegramsAsync()
    {
        var result = new Dictionary<long, long>();
        foreach (var account in await db.TelegramAccounts.AsNoTracking().Where(a => a.AdminId != null).ToListAsync())
            if (await AdminAsync(account) is not null) result[account.AdminId!.Value] = account.TelegramId;
        return result;
    }

    // ─── Small things ─────────────────────────────────────────────────────────

    private Task<TelegramAccount?> FindAsync(long telegramId) => db.TelegramAccounts.Include(a => a.User).FirstOrDefaultAsync(a => a.TelegramId == telegramId);

    private async Task<BotProfile> ProfileAsync(TelegramAccount account)
    {
        var admin = await AdminAsync(account);
        return new(
            account.User is { IsGuest: false } u ? new(u.FullName, u.Phone, u.Email, u.IsEmailVerified) : null,
            admin is var (rights, name) ? new(name, rights.IsSuperAdmin, rights.Pages) : null,
            addresses.Value.FrontendUrl.TrimEnd('/'), admin is null ? null : addresses.Value.AdminPanelUrl.TrimEnd('/'));
    }

    /// <summary>What a person wrote before connecting the account must not be lost.</summary>
    private async Task MoveChatAsync(User? guest, long userId)
    {
        if (guest is not { IsGuest: true }) return;
        var from = await db.ChatConversations.FirstOrDefaultAsync(c => c.UserId == guest.Id);
        if (from is null) return;
        var to = await db.ChatConversations.FirstOrDefaultAsync(c => c.UserId == userId);
        if (to is null) from.UserId = userId;
        else
        {
            foreach (var message in await db.ChatMessages.Where(m => m.ConversationId == from.Id).ToListAsync()) message.ConversationId = to.Id;
            to.LastMessageAt = to.LastMessageAt > from.LastMessageAt ? to.LastMessageAt : from.LastMessageAt;
            from.IsDeleted = true;
        }
        await db.SaveChangesAsync();
    }

    private TelegramLinkResponse Link(TelegramLinkTarget target) => settings.Value.IsEnabled
        ? new(settings.Value.Link(links.Create(target)))
        : throw new ArgumentException("Telegram-бот ще не налаштований");

    private TelegramConnection Connection(TelegramAccount? account) => new(settings.Value.IsEnabled, account is not null, account?.Name, account?.Username);

    private async Task<string> AdminNameAsync(long adminId) =>
        adminId == 0 ? "Super Admin" : await db.Admins.Where(a => a.Id == adminId).Select(a => a.FullName).FirstOrDefaultAsync() ?? "";

    private Task LogAsync(long adminId, string name, string? before, string? after)
    {
        db.AuditLogs.Add(new AuditLog
        {
            AdminId = adminId, AdminName = name, EntityType = nameof(Admin), EntityId = adminId, Action = "Update",
            ChangesJson = JsonSerializer.Serialize(new[] { new { field = "Telegram", old = before, @new = after } }), CreatedAt = DateTime.UtcNow,
        });
        return Task.CompletedTask;
    }

    private static string Title(TelegramAccount account) => account.Username is null ? account.Name : $"{account.Name} (@{account.Username})";
    private static string? Cut(string? text, int length) => string.IsNullOrWhiteSpace(text) ? null : text.Trim() is var t && t.Length > length ? t[..length] : t;
    private static string? Mask(string? email) => email?.IndexOf('@') is { } at and > 0 ? $"{email[0]}•••{email[at..]}" : null;
}
