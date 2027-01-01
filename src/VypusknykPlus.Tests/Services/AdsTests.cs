using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using VypusknykPlus.Application.Data;
using VypusknykPlus.Application.DTOs.Admin;
using VypusknykPlus.Application.Entities;
using VypusknykPlus.Application.Services;
using VypusknykPlus.Application.Services.Ads;
using Xunit;

namespace VypusknykPlus.Tests.Services;

public class AdsTests : IDisposable
{
    private sealed class FakeGoogle : IGoogleAds
    {
        public string CustomerId => "1";
        public List<JsonObject> Sent { get; } = [];
        public List<JsonObject> Campaigns { get; } = [];
        public string Keywords { get; set; } = """[{"adGroupCriterion":{"resourceName":"k1","keyword":{"text":"стрічки","matchType":"PHRASE"}}}]""";

        public void Add(long id, string status, int budget, string? sharedBudget = null) => Campaigns.Add(JsonNode.Parse($$$"""
            {"campaign":{"id":"{{{id}}}","name":"К{{{id}}}","status":"{{{status}}}","advertisingChannelType":"SEARCH","biddingStrategyType":"TARGET_SPEND","targetSpend":{"cpcBidCeilingMicros":"10000000"}},
             "campaignBudget":{"resourceName":"{{{sharedBudget ?? $"b{id}"}}}","amountMicros":"{{{budget}}}000000","explicitlyShared":{{{(sharedBudget is null ? "false" : "true")}}}}}
            """)!.AsObject());

        public Task<List<JsonNode>> SearchAsync(string query, CancellationToken ct = default)
        {
            var rows = query switch
            {
                _ when query.Contains("FROM campaign_criterion") => Parse("""
                    [{"campaignCriterion":{"resourceName":"l1","type":"LOCATION","location":{"geoTargetConstant":"geoTargetConstants/2804"}}},
                     {"campaignCriterion":{"resourceName":"n1","type":"KEYWORD","negative":true,"keyword":{"text":"безкоштовно","matchType":"PHRASE"}}}]
                    """),
                _ when query.Contains("FROM ad_group_criterion") => Parse(Keywords),
                _ when query.Contains("FROM ad_group_ad") => Parse("""
                    [{"adGroup":{"resourceName":"g1"},"adGroupAd":{"policySummary":{"approvalStatus":"APPROVED"},"ad":{"resourceName":"a1","finalUrls":["https://vypusk.com.ua/"],
                      "responsiveSearchAd":{"headlines":[{"text":"Один"},{"text":"Два"},{"text":"Три"}],"descriptions":[{"text":"Опис 1"},{"text":"Опис 2"}]}}}}]
                    """),
                _ when query.Contains("FROM ad_group ") => Parse("""[{"adGroup":{"resourceName":"g1"}}]"""),
                _ when query.Contains("FROM customer") => Parse("""[{"metrics":{"costMicros":"12500000"}}]"""),
                _ when query.Contains("metrics.") => Parse("""
                    [{"campaign":{"id":"1"},"metrics":{"costMicros":"10000000","clicks":"4","impressions":"100"}},{"campaign":{"id":"99"},"metrics":{"costMicros":"2500000","clicks":"1"}}]
                    """),
                _ when query.Contains("campaign.status = 'ENABLED'") => Campaigns.Where(c => (string?)c["campaign"]!["status"] == "ENABLED"
                    && !query.EndsWith($"!= {c["campaign"]!["id"]}")).ToList<JsonNode>(),
                _ when query.Contains("campaign.id = ") => Campaigns.Where(c => query.Contains($"campaign.id = {c["campaign"]!["id"]} ")).ToList<JsonNode>(),
                _ => Campaigns.ToList<JsonNode>(),
            };
            return Task.FromResult(rows);
        }

        public Task<List<string>> MutateAsync(IEnumerable<JsonObject> operations)
        {
            Sent.AddRange(operations);
            return Task.FromResult(new List<string> { "customers/1/campaignBudgets/5", "customers/1/campaigns/77" });
        }

        private static List<JsonNode> Parse(string json) => JsonNode.Parse(json)!.AsArray().OfType<JsonNode>().ToList();
    }

    private readonly AppDbContext _db = new(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
    private readonly FakeGoogle _google = new();
    private readonly AdsService _sut;

    public AdsTests()
    {
        _db.AdsSettings.Add(new AdsSettings { MonthlyLimit = 5000 }); // 164 a day
        _db.SaveChanges();
        var admin = new Mock<ICurrentAdminProvider>();
        admin.Setup(a => a.GetCurrent()).Returns((3, "Оля"));
        _sut = new AdsService(_google, _db, admin.Object);
    }

    public void Dispose() => _db.Dispose();

    /// <summary>The same as the fake campaign already has.</summary>
    private static SaveAdCampaignRequest Request(decimal budget = 100) => new()
    {
        Name = "К1", DailyBudget = budget, MaxCpc = 10, Url = "https://vypusk.com.ua/", Keywords = ["стрічки"], NegativeKeywords = ["безкоштовно"],
        Headlines = ["Один", "Два", "Три"], Descriptions = ["Опис 1", "Опис 2"],
    };

    private string Sent => string.Join("\n", _google.Sent.Select(o => o.ToJsonString(new JsonSerializerOptions { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping })));

    [Fact]
    public async Task NewCampaign_IsPaused_AndGoesOnlyToSearchInUkraine()
    {
        var request = Request();
        request.Keywords = [" іменні   стрічки ", "[стрічки випускника]", "Іменні стрічки"];

        Assert.Equal(77, await _sut.CreateAsync(request));

        Assert.Contains("\"status\":\"PAUSED\"", Sent);
        Assert.Contains("\"targetContentNetwork\":false", Sent);
        Assert.Contains("geoTargetConstants/2804", Sent);
        Assert.Contains("\"amountMicros\":\"100000000\"", Sent);
        Assert.Contains("""{"text":"іменні стрічки","matchType":"PHRASE"}""", Sent);
        Assert.Contains("""{"text":"стрічки випускника","matchType":"EXACT"}""", Sent);
        Assert.Equal(2, _google.Sent.Count(o => o.ContainsKey("adGroupCriterionOperation")));
        var log = Assert.Single(_db.AuditLogs);
        Assert.Equal(("AdCampaign", 77L, "Create", "Оля"), (log.EntityType, log.EntityId, log.Action, log.AdminName));
    }

    [Theory]
    [InlineData(164, true)]
    [InlineData(165, false)]
    public async Task Budget_MustFitTheMonthlyLimit(int budget, bool fits)
    {
        _google.Add(1, "ENABLED", 100);
        var change = () => _sut.SetBudgetAsync(1, budget);
        if (fits) await change();
        else Assert.Contains("до 164 грн на день", (await Assert.ThrowsAsync<ArgumentException>(change)).Message);
        Assert.Equal(fits ? 1 : 0, _google.Sent.Count);
    }

    [Fact]
    public async Task RunningCampaigns_ShareTheLimit_PausedOnesDoNotCount()
    {
        _google.Add(1, "ENABLED", 100);
        _google.Add(2, "PAUSED", 100);
        _google.Add(3, "PAUSED", 60);

        await Assert.ThrowsAsync<ArgumentException>(() => _sut.SetStateAsync(2, true));
        Assert.Empty(_google.Sent);
        await _sut.SetStateAsync(3, true);
        Assert.Contains("\"status\":\"ENABLED\"", Sent);
    }

    [Fact]
    public async Task Stopping_IsAllowedOverTheLimit()
    {
        _google.Add(1, "ENABLED", 900);
        await _sut.SetStateAsync(1, false);
        Assert.Contains("\"status\":\"PAUSED\"", Sent);
    }

    [Fact]
    public async Task Update_SendsOnlyWhatHasChanged()
    {
        _google.Add(1, "ENABLED", 100);
        await _sut.UpdateAsync(1, Request());
        Assert.Empty(_google.Sent);

        var request = Request(budget: 120);
        (request.Name, request.MaxCpc) = ("Нова", 12);
        request.Keywords = ["Стрічки", "медалі"];
        request.NegativeKeywords = [];
        request.Regions = [21121];
        await _sut.UpdateAsync(1, request);

        Assert.Equal(["campaignBudgetOperation", "campaignOperation", "adGroupCriterionOperation", "campaignCriterionOperation", "campaignCriterionOperation", "campaignCriterionOperation"],
            _google.Sent.Select(o => o.First().Key));
        Assert.Contains("""{"remove":"n1"}""", Sent);
        Assert.Contains("""{"remove":"l1"}""", Sent);
        Assert.DoesNotContain("adOperation", Sent);
    }

    [Fact]
    public async Task CampaignMadeInGoogle_WithBroadKeywords_IsNotRewritten()
    {
        _google.Add(1, "PAUSED", 100);
        _google.Keywords = """[{"adGroupCriterion":{"resourceName":"k1","keyword":{"text":"стрічки","matchType":"BROAD"}}}]""";
        Assert.False((await _sut.GetCampaignAsync(1)).IsEditable);
        await Assert.ThrowsAsync<ArgumentException>(() => _sut.UpdateAsync(1, Request()));
        await _sut.SetBudgetAsync(1, 50);
        Assert.Single(_google.Sent);
    }

    [Fact]
    public async Task SharedBudget_CountsOnce_AndIsNotChanged()
    {
        _google.Add(1, "ENABLED", 100, sharedBudget: "b");
        _google.Add(2, "ENABLED", 100, sharedBudget: "b");
        Assert.Equal(3040, (await _sut.GetAsync(new(2027, 3, 1), new(2027, 3, 31))).Planned);
        await Assert.ThrowsAsync<ArgumentException>(() => _sut.SetBudgetAsync(1, 50));
    }

    [Fact]
    public async Task Overview_CountsRemovedCampaigns_AndOrdersWithAClick()
    {
        _google.Add(1, "ENABLED", 100);
        _db.PaymentMethods.Add(new PaymentMethod { Id = 1, Name = "50%", Slug = "prepay-50" });
        _db.OrderStatuses.Add(new OrderStatus { Id = 1, Name = "Прийнято" });
        foreach (var (click, paid) in new[] { ("gclid=a", 50m), ("gclid=b", 0m), (null, 100m) })
            _db.Orders.Add(new Order
            {
                AdClick = click, Total = 100, StatusId = 1, PaymentMethodId = 1, CreatedAt = new DateTime(2027, 3, 10, 12, 0, 0, DateTimeKind.Utc),
                Payments = paid > 0 ? [new OrderPayment { Amount = paid }] : [],
            });
        _db.SaveChanges();

        var ads = await _sut.GetAsync(new(2027, 3, 1), new(2027, 3, 31));

        Assert.Equal((12.5m, 5L, 100L, 12.5m), (ads.Results.Cost, ads.Results.Clicks, ads.Results.Impressions, ads.SpentThisMonth));
        Assert.Equal((2, 1, 200m), (ads.Orders, ads.PaidOrders, ads.OrdersTotal));
        Assert.Equal(10, Assert.Single(ads.Campaigns).Results.Cost);
    }

    public static TheoryData<Action<SaveAdCampaignRequest>> Wrong => new()
    {
        r => r.Name = " ", r => r.DailyBudget = 0, r => r.DailyBudget = 165, r => r.MaxCpc = 101, r => r.Url = "https://example.com/", r => r.Url = "http://vypusk.com.ua/",
        r => r.Keywords = [" "], r => r.Headlines = ["Один", "один", "Два"], r => r.Headlines[0] = new string('я', 31), r => r.Descriptions = ["Опис"],
        r => r.Descriptions[0] = new string('я', 91), r => r.Keywords = ["а б в г д е є ж з и і"],
    };

    [Theory]
    [MemberData(nameof(Wrong))]
    public async Task WrongCampaign_IsRefusedBeforeGoogle(Action<SaveAdCampaignRequest> spoil)
    {
        var request = Request();
        spoil(request);
        await Assert.ThrowsAsync<ArgumentException>(() => _sut.CreateAsync(request));
        Assert.Empty(_google.Sent);
    }

    private sealed class FakeApi(HttpStatusCode status, string body) : HttpMessageHandler
    {
        public List<HttpRequestMessage> Requests { get; } = [];
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Requests.Add(request);
            var token = request.RequestUri!.Host == "oauth2.googleapis.com";
            return Task.FromResult(new HttpResponseMessage(token ? HttpStatusCode.OK : status) { Content = new StringContent(token ? """{"access_token":"t"}""" : body) });
        }
    }

    private static GoogleAds Client(FakeApi api, bool connected = true)
    {
        using var rsa = RSA.Create(2048);
        var key = JsonSerializer.Serialize(new { client_email = "a@b.c", private_key = rsa.ExportPkcs8PrivateKeyPem() });
        var config = new ConfigurationBuilder().AddInMemoryCollection(connected ? new Dictionary<string, string?>
        {
            ["GoogleAds:CustomerId"] = "123-456-7890", ["GoogleAds:Key"] = Convert.ToBase64String(Encoding.UTF8.GetBytes(key)),
        } : []).Build();
        var account = new GoogleServiceAccount(new HttpClient(api), config, new MemoryCache(new MemoryCacheOptions()), NullLogger<GoogleServiceAccount>.Instance);
        return new GoogleAds(account, config, NullLogger<GoogleAds>.Instance);
    }

    [Fact]
    public async Task Client_SignsInOnce()
    {
        var api = new FakeApi(HttpStatusCode.OK, """{"results":[{"campaign":{"id":"1"}}]}""");
        var google = Client(api);
        Assert.Single(await google.SearchAsync("SELECT"));
        await google.SearchAsync("SELECT");
        Assert.Equal(["/token", "/v26/customers/1234567890/googleAds:search", "/v26/customers/1234567890/googleAds:search"], api.Requests.Select(r => r.RequestUri!.AbsolutePath));
        Assert.Equal("Bearer t", api.Requests[1].Headers.Authorization!.ToString());
    }

    [Fact]
    public async Task Client_ExplainsRefusals()
    {
        var refused = new FakeApi(HttpStatusCode.BadRequest,
            """{"error":{"details":[{"errors":[{"errorCode":{"criterionError":"KEYWORD_HAS_INVALID_CHARS"},"message":"Bad","trigger":{"stringValue":"стрічки!"}}]}]}}""");
        Assert.Equal("Google не прийняв: У ключових словах є недозволені символи («стрічки!»)",
            (await Assert.ThrowsAsync<ArgumentException>(() => Client(refused).SearchAsync("SELECT"))).Message);
        await Assert.ThrowsAsync<GoogleException>(() => Client(new FakeApi(HttpStatusCode.BadGateway, "<html>")).SearchAsync("SELECT"));
        await Assert.ThrowsAsync<GoogleException>(() => Client(new FakeApi(HttpStatusCode.OK, "{}"), connected: false).SearchAsync("SELECT"));
    }
}
