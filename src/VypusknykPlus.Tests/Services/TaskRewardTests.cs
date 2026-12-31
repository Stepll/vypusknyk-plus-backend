using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Moq;
using VypusknykPlus.Application.Data;
using VypusknykPlus.Application.DTOs.Tasks;
using VypusknykPlus.Application.Entities;
using VypusknykPlus.Application.Services;
using VypusknykPlus.Application.Services.Telegram;
using Xunit;

namespace VypusknykPlus.Tests.Services;

public class TaskRewardTests
{
    private const long Buyer = 1, Guest = 2;
    private static readonly TaskTrigger Registered = new() { IsRegistration = true, IsProfileUpdated = true }, Confirmed = new() { IsEmailVerified = true },
        Ordered = new() { IsOrderPlaced = true, OrderAmount = 500 };

    private readonly AppDbContext _db = new(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
    private readonly Mock<IEmailService> _email = new();
    private readonly List<(string To, string Subject, string Body)> _letters = [];
    private readonly User _buyer = new() { Id = Buyer, FullName = "<b>Оля</b>", Email = "olia@example.com" };
    private readonly PromoCode _welcome = new() { Id = 1, DisplayName = "Вітальна", DiscountType = DiscountType.Percentage, DiscountValue = 10, MinOrderAmount = 500, IsOneTimePerUser = true, EndsAt = new DateTime(2099, 5, 31, 20, 59, 0, DateTimeKind.Utc) };
    private readonly TaskService _tasks;

    public TaskRewardTests()
    {
        _db.Users.AddRange(_buyer, new User { Id = Guest, FullName = "Гість", IsGuest = true });
        _db.PromoCodes.AddRange(_welcome, new PromoCode { Id = 2, DisplayName = "За замовлення", DiscountType = DiscountType.FixedAmount, DiscountValue = 75.5m });
        _db.UserTasks.AddRange(new UserTask { Id = 1, Name = "Зареєструватись <на сайті>", TaskType = TaskType.Registration, TargetValue = 1, RewardPromoCodeId = 1 },
            new UserTask { Id = 2, Name = "Перше замовлення", TaskType = TaskType.FirstOrder, TargetValue = 1, RewardPromoCodeId = 2 },
            new UserTask { Id = 3, Name = "Замовлення від 500 грн", TaskType = TaskType.OrderAmount, TargetValue = 500, RewardPromoCodeId = 1 });
        _db.TelegramAccounts.Add(new TelegramAccount { TelegramId = 7, UserId = Buyer, Name = "Оля", GuestToken = "g" });
        _db.SaveChanges();
        _email.Setup(e => e.SendRawEmailAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>()))
            .Callback((string to, string subject, string body) => _letters.Add((to, subject, body))).Returns(Task.CompletedTask);
        var telegram = new TelegramNotifier(_db, Mock.Of<IAdminAccessService>(), Options.Create(new TelegramSettings { BotKey = new('k', 32), BotUsername = "bot" }));
        _tasks = new(_db, new RewardNotifier(_db, new PromotionService(_db), _email.Object, telegram, Options.Create(new EmailSettings { FrontendUrl = "https://shop/" })));
    }

    private Task<List<TelegramMessage>> Telegram() => _db.TelegramMessages.OrderBy(m => m.Id).ToListAsync();

    [Fact]
    public async Task Registration_WritesToTelegramAtOnce_AndByEmailAfterTheAddressIsConfirmed()
    {
        await _tasks.CheckAndAwardAsync(Buyer, Registered);
        Assert.Empty(_letters); // anybody can register with somebody else's address
        var message = Assert.Single(await Telegram());
        Assert.Contains("«Зареєструватись &lt;на сайті&gt;» виконано! Ваша знижка: <b>10%</b> (для замовлень від 500 грн, до 31.05.2099)", message.Text);
        Assert.Contains("https://shop/account?tab=discounts", message.Buttons);

        _buyer.IsEmailVerified = true;
        await _db.SaveChangesAsync();
        for (var i = 0; i < 2; i++) await _tasks.CheckAndAwardAsync(Buyer, Confirmed);
        var (to, subject, body) = Assert.Single(_letters);
        Assert.Equal(("olia@example.com", "Ваша знижка 10% — Випускник+"), (to, subject));
        Assert.Contains("<strong>10%</strong> (для замовлень від 500 грн, до 31.05.2099)", body);
        Assert.DoesNotContain("<b>Оля", body);
        Assert.DoesNotContain("<на сайті>", body);
        Assert.Single(await Telegram());
    }

    [Fact]
    public async Task Order_TellsAboutAllRewardsInOneLetter_AndGivesOneCardPerCode()
    {
        await _tasks.CheckAndAwardAsync(Buyer, Ordered);
        Assert.Equal("Ваші знижки за виконані завдання — Випускник+", Assert.Single(_letters).Subject);
        Assert.Contains($"{75.5m} грн", _letters[0].Body);
        Assert.Equal(2, (await Telegram()).Count);

        // The code of this task is already in the account: it used to fail here every time
        await _tasks.CheckAndAwardAsync(Buyer, Registered);
        Assert.Equal(2, await _db.UserPromoCodeCards.CountAsync());
        Assert.Equal(3, await _db.UserTaskProgresses.CountAsync(p => p.CompletedAt != null && p.AwardedCardId != null));
    }

    [Fact]
    public async Task NothingIsSaid_ToAGuest_OrAboutACodeThatDoesNotWork()
    {
        await _tasks.CheckAndAwardAsync(Guest, Ordered);
        _welcome.IsActive = false;
        _buyer.IsEmailVerified = true;
        await _db.SaveChangesAsync();
        await _tasks.CheckAndAwardAsync(Buyer, Registered);
        Assert.Empty(_letters);
        Assert.Empty(await Telegram());

        // Turned on later: the next event brings the news
        _welcome.IsActive = true;
        await _db.SaveChangesAsync();
        await _tasks.CheckAndAwardAsync(Buyer, new() { IsProfileUpdated = true });
        Assert.Single(_letters);
    }

    [Fact]
    public async Task ALetterThatWasNotSent_IsTriedAgain()
    {
        _buyer.IsEmailVerified = true;
        await _db.SaveChangesAsync();
        _email.Setup(e => e.SendRawEmailAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>())).ThrowsAsync(new IOException());
        await Assert.ThrowsAsync<IOException>(() => _tasks.CheckAndAwardAsync(Buyer, Registered));
        Assert.Null((await _db.UserTaskProgresses.SingleAsync()).EmailedAt);
        Assert.Single(await _db.UserPromoCodeCards.ToListAsync());

        _email.Setup(e => e.SendRawEmailAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>())).Returns(Task.CompletedTask);
        await _tasks.CheckAndAwardAsync(Buyer, Confirmed);
        Assert.NotNull((await _db.UserTaskProgresses.SingleAsync()).EmailedAt);
    }
}
