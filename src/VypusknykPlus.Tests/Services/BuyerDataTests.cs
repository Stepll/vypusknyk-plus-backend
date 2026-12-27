using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Moq;
using VypusknykPlus.Application.Data;
using VypusknykPlus.Application.DTOs.Designs;
using VypusknykPlus.Application.DTOs.Orders;
using VypusknykPlus.Application.Entities;
using VypusknykPlus.Application.Services;
using VypusknykPlus.Application.ValueObjects;
using Xunit;

namespace VypusknykPlus.Tests.Services;

public class BuyerDataTests
{
    private const string Storage = "https://shop.example/storage/products/";
    private readonly AppDbContext _db = new(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
    private static IImageService Images => Mock.Of<IImageService>(i => i.StorageUrl == Storage);

    [Theory]
    [InlineData(null, true)]
    [InlineData("", true)]
    [InlineData("data:image/png;base64,iVBORw0KGgo=", true)]
    [InlineData(Storage + "badge-images/1.jpg", true)]
    [InlineData(Storage + "../../admin", false)]
    [InlineData("https://shop.example.evil.com/storage/products/1.jpg", false)]
    [InlineData("https://evil.example/pixel.png", false)]
    [InlineData("//evil.example/pixel.png", false)]
    [InlineData("javascript:alert(1)", false)]
    [InlineData("data:text/html;base64,PHNjcmlwdD4=", false)]
    [InlineData("data:image/svg+xml;base64,PHN2Zz4=", false)]
    [InlineData("data:image/png;base64,iVBO\" onerror=\"alert(1)", false)]
    public void Photo_OnlyOwnOrInline(string? url, bool ok) => Assert.Equal(ok, BuyerData.IsSafePhoto(url, Storage));

    [Fact]
    public void Limits_LetARealSchoolThrough_ButNotAFlood()
    {
        var names = string.Join('\n', Enumerable.Repeat("Білозерська-Кропивницька Олександра Володимирівна", 1000));
        CreateOrderItemRequest Item(int classes) => new()
        {
            Name = "Стрічка", Qty = 1, NamesData = new() { School = "Ліцей", Groups = Enumerable.Range(0, classes).Select(_ => new ClassGroup { ClassName = "11-А", Names = names }).ToList() },
        };
        Assert.Null(BuyerData.TooLong(Item(5)));
        Assert.NotNull(BuyerData.TooLong(Item(6)));
        Assert.NotNull(BuyerData.TooLong(new CreateOrderItemRequest { RibbonCustomization = new() { MainText = new('а', 501) } }));
        Assert.NotNull(BuyerData.TooLong(new CreateOrderItemRequest { BadgeCustomization = new() { Names = [new('а', 201)] } }));
        Assert.NotNull(BuyerData.TooLong(new CreateOrderItemRequest { CertificateCustomization = new() { BodyText = new('а', 3001) } }));
        Assert.Null(BuyerData.TooLong(new CreateOrderItemRequest { BadgeCustomization = new() { Names = null!, TopText = null! } }));

        var tooMany = new CreateOrderRequest { Items = Enumerable.Repeat(new CreateOrderItemRequest { Name = "a", Qty = 1, Price = 1 }, 201).ToList() };
        Assert.Contains(new CreateOrderRequestValidator().Validate(tooMany).Errors, e => e.ErrorMessage.Contains("200"));
    }

    [Theory]
    [InlineData("""{"photoUrl":"https://evil.example/1.png"}""")]
    [InlineData("""{"photoUrl":"https://evil.example/1.png","photoUrl":null}""")]
    [InlineData("""{"PhotoUrl":"https://evil.example/1.png"}""")]
    [InlineData("""{"photoUrl":{"a":1}}""")]
    [InlineData("""[1]""")]
    public async Task Design_WithForeignPhoto_IsRefused(string state) =>
        await Assert.ThrowsAsync<ArgumentException>(() => new BadgeDesignService(_db, Images).SaveAsync(1, new() { DesignName = "Значок", State = JsonDocument.Parse(state).RootElement }));

    [Fact]
    public async Task Designs_HaveALimitPerBuyer()
    {
        _db.SavedBadgeDesigns.AddRange(Enumerable.Range(0, BuyerData.MaxDesigns).Select(_ => new SavedBadgeDesign { UserId = 1, DesignName = "x", StateJson = "{}" }));
        await _db.SaveChangesAsync();
        var request = new SaveBadgeDesignRequest { DesignName = "Значок", State = JsonDocument.Parse("""{"photoUrl":null}""").RootElement };
        var service = new BadgeDesignService(_db, Images);
        await Assert.ThrowsAsync<ArgumentException>(() => service.SaveAsync(1, request));
        await service.SaveAsync(2, request);
    }

    [Fact]
    public async Task Picture_IsRecognisedByContent()
    {
        async Task<string?> Type(byte[] bytes) => await ImageFile.DetectAsync(new MemoryStream(bytes));
        Assert.Equal("image/jpeg", await Type([0xFF, 0xD8, 0xFF, 0xE0, 0, 0, 0, 0, 0, 0, 0, 0]));
        Assert.Equal("image/png", await Type([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0, 0, 0, 0]));
        Assert.Equal("image/webp", await Type([.. "RIFF"u8, 1, 2, 3, 4, .. "WEBP"u8]));
        Assert.Null(await Type("<html><script>alert(1)</script>"u8.ToArray()));
        Assert.Null(await Type([0xFF, 0xD8, 0xFF]));
    }

    private static string Clean(string svg) => SvgCleaner.Clean(new MemoryStream(Encoding.UTF8.GetBytes(svg)));

    [Fact]
    public void Svg_KeepsTheDrawing()
    {
        var clean = Clean("""
            <?xml version="1.0"?><!DOCTYPE svg PUBLIC "-//W3C//DTD SVG 1.1//EN" "http://www.w3.org/Graphics/SVG/1.1/DTD/svg11.dtd">
            <svg xmlns="http://www.w3.org/2000/svg" xmlns:xlink="http://www.w3.org/1999/xlink" xmlns:inkscape="http://x" viewBox="0 0 48 52" inkscape:version="1">
              <defs><style>.a{fill:url(#g);stroke:#fff}</style><linearGradient id="g"><stop offset="0"/></linearGradient></defs>
              <g inkscape:label="l"><path class="a" d="M0 0L10 10" style="fill:red"/><use xlink:href="#g"/></g>
            </svg>
            """);
        Assert.Matches("^<svg [^>]*viewBox=\"0 0 48 52\"", clean);
        Assert.Contains("d=\"M0 0L10 10\"", clean);
        Assert.Contains("style=\"fill:red\"", clean);
        Assert.Contains(".a{fill:url(#g);stroke:#fff}", clean);
        Assert.Contains("href=\"#g\"", clean);
        Assert.Matches(@"<path [^>]*>|<path [^>]*/>", clean);
        Assert.DoesNotContain("inkscape", clean);
    }

    [Theory]
    [InlineData("<script>alert(1)</script>")]
    [InlineData("<g onload=\"alert(1)\"/>")]
    [InlineData("<path d=\"M0 0\" OnClick=\"alert(1)\"/>")]
    [InlineData("<foreignObject><body xmlns=\"http://www.w3.org/1999/xhtml\"><img src=\"x\" onerror=\"alert(1)\"/></body></foreignObject>")]
    [InlineData("<use href=\"https://alert.example/x.svg#a\"/>")]
    [InlineData("<a href=\"javascript:alert(1)\"><path d=\"M0 0\"/></a>")]
    [InlineData("<image href=\"https://alert.example/x.png\"/>")]
    [InlineData("<style>@import 'https://alert.example/x.css';</style>")]
    [InlineData("<style>.a{fill:url(https://alert.example/x)}</style>")]
    [InlineData("<style>.a{fill:url(#ok) url( 'https://alert.example/x')}</style>")]
    [InlineData("<path style=\"fill:u\\72l(https://alert.example)\"/>")]
    [InlineData("<animate attributeName=\"href\" to=\"javascript:alert(1)\"/>")]
    [InlineData("<h:script xmlns:h=\"http://www.w3.org/1999/xhtml\">alert(1)</h:script>")]
    public void Svg_LosesEverythingActive(string part)
    {
        var clean = Clean($"<svg xmlns=\"http://www.w3.org/2000/svg\"><path d=\"M1 1\"/>{part}</svg>");
        Assert.DoesNotContain("alert", clean, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("M1 1", clean);
    }

    [Theory]
    [InlineData("<html/>")]
    [InlineData("not xml")]
    [InlineData("<svg xmlns=\"http://www.w3.org/2000/svg\"><image href=\"data:image/png;base64,AA==\"/></svg>")]
    public void Svg_WithoutADrawing_IsRefused(string svg) => Assert.Throws<ArgumentException>(() => Clean(svg));

    [Fact]
    public async Task Chat_GivesTheLatestPage_ThenOlder()
    {
        _db.Users.Add(new User { Id = 1, FullName = "Покупець", Email = "a@example.com" });
        _db.ChatConversations.Add(new ChatConversation { Id = 5, UserId = 1, LastMessageAt = DateTime.UtcNow });
        _db.ChatMessages.AddRange(Enumerable.Range(1, 250).Select(i => new ChatMessage { Id = i, ConversationId = 5, Text = $"м{i}", SenderType = ChatSenderType.User, IsRead = i < 249, SentAt = DateTime.UtcNow }));
        await _db.SaveChangesAsync();
        var chat = new ChatService(_db);

        var latest = await chat.GetMessagesAsync(5);
        Assert.Equal((200, "м51", "м250"), (latest.Count, latest[0].Text, latest[^1].Text));
        var older = await chat.GetMessagesAsync(5, latest[0].Id);
        Assert.Equal((50, "м1", "м50"), (older.Count, older[0].Text, older[^1].Text));

        var row = Assert.Single(await chat.GetConversationsAsync());
        Assert.Equal((2, "м250", "Покупець"), (row.UnreadCount, row.LastMessage, row.UserFullName));
    }
}
