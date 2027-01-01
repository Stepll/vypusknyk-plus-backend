using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using VypusknykPlus.Application.Data;
using VypusknykPlus.Application.DTOs.Admin;
using VypusknykPlus.Application.Entities;

namespace VypusknykPlus.Application.Services.Ads;

public interface IAdsService
{
    /// <summary>Both days are Kyiv days and are included.</summary>
    Task<AdsOverview> GetAsync(DateOnly from, DateOnly to, CancellationToken ct = default);
    Task<AdCampaignDetail> GetCampaignAsync(long id, CancellationToken ct = default);
    /// <summary>A new campaign is always paused: a person starts it.</summary>
    Task<long> CreateAsync(SaveAdCampaignRequest request);
    Task UpdateAsync(long id, SaveAdCampaignRequest request);
    Task SetBudgetAsync(long id, decimal dailyBudget);
    Task SetStateAsync(long id, bool isEnabled);
    Task RemoveAsync(long id);
    Task SetLimitAsync(decimal monthlyLimit);
}

/// <summary>
/// Search campaigns in Google Ads. Google keeps them, here are only the limit and the history of changes.
/// A campaign made here has one ad group with one ad.
/// </summary>
public class AdsService(IGoogleAds google, AppDbContext db, ICurrentAdminProvider admin) : IAdsService
{
    /// <summary>Google may spend twice the daily budget on a good day, but in a month no more than this many budgets.</summary>
    public const decimal DaysInMonth = 30.4m;
    private const long Ukraine = 2804;
    private const string ShopHost = "vypusk.com.ua";

    // Two admins must not go over the limit together by starting two campaigns at once. The API runs as one process
    private static readonly SemaphoreSlim OneAtATime = new(1, 1);

    private const string CampaignFields = "campaign.id, campaign.name, campaign.status, campaign.primary_status, campaign.primary_status_reasons, "
        + "campaign.advertising_channel_type, campaign.bidding_strategy_type, campaign.target_spend.cpc_bid_ceiling_micros, "
        + "campaign_budget.resource_name, campaign_budget.amount_micros, campaign_budget.explicitly_shared";

    private sealed record Keyword(string Resource, string Text, string Match);
    private sealed class Loaded
    {
        public AdCampaignDetail View { get; init; } = new();
        public string Budget { get; init; } = "";
        public string? AdGroup { get; set; }
        public string? Ad { get; set; }
        public List<Keyword> Keywords { get; set; } = [];
        public List<Keyword> Negatives { get; set; } = [];
        public List<(string Resource, long Id)> Locations { get; set; } = [];
    }

    public async Task<AdsOverview> GetAsync(DateOnly from, DateOnly to, CancellationToken ct = default)
    {
        if (to < from) throw new ArgumentException("Кінець періоду раніше за початок");
        var today = KyivTime.Today;

        var campaignsTask = google.SearchAsync($"SELECT {CampaignFields} FROM campaign WHERE campaign.status != 'REMOVED' ORDER BY campaign.id DESC", ct);
        var resultsTask = google.SearchAsync($"SELECT campaign.id, metrics.cost_micros, metrics.clicks, metrics.impressions FROM campaign WHERE {Days(from, to)}", ct);
        var monthTask = google.SearchAsync($"SELECT metrics.cost_micros FROM customer WHERE {Days(new DateOnly(today.Year, today.Month, 1), today)}", ct);
        await Task.WhenAll(campaignsTask, resultsTask, monthTask);

        var results = (await resultsTask).GroupBy(r => Long(r["campaign"]?["id"])).ToDictionary(g => g.Key, g => Results(g));
        var rows = await campaignsTask;

        var (start, end) = (KyivTime.StartOf(from), KyivTime.StartOf(to.AddDays(1)));
        var orders = await db.Orders
            .Where(o => o.CreatedAt >= start && o.CreatedAt < end && o.AdClick != null && !o.OrderStatus.IsDraft)
            .Select(o => new { o.Total, Payment = o.PaymentMethod.Slug, Paid = o.Payments.Sum(p => p.Amount) })
            .ToListAsync(ct);

        return new AdsOverview
        {
            MonthlyLimit = await LimitAsync(),
            Planned = Monthly(RunningBudgets(rows).Sum(b => b.Value)),
            SpentThisMonth = Results(await monthTask).Cost,
            Results = new()
            {
                Cost = results.Values.Sum(r => r.Cost), Clicks = results.Values.Sum(r => r.Clicks), Impressions = results.Values.Sum(r => r.Impressions),
            },
            Orders = orders.Count,
            PaidOrders = orders.Count(o => o.Paid > 0 && o.Paid >= OrderPayment.Required(o.Payment, o.Total)),
            OrdersTotal = orders.Sum(o => o.Total),
            Campaigns = rows.Select(r =>
            {
                var item = Fill(new AdCampaignItem(), r);
                item.Results = results.GetValueOrDefault(item.Id) ?? new();
                return item;
            }).ToList(),
        };
    }

    public async Task<AdCampaignDetail> GetCampaignAsync(long id, CancellationToken ct = default) => (await LoadAsync(id, ct)).View;

    public async Task<long> CreateAsync(SaveAdCampaignRequest request)
    {
        Check(request);
        if (Monthly(request.DailyBudget) > await LimitAsync()) throw OverLimit(await LimitAsync(), 0);

        var account = $"customers/{google.CustomerId}";
        // Negative numbers stand for things made by the same request
        var (budget, campaign, group) = ($"{account}/campaignBudgets/-1", $"{account}/campaigns/-2", $"{account}/adGroups/-3");
        List<JsonObject> operations =
        [
            Operation("campaignBudget", "create", new() { ["resourceName"] = budget, ["amountMicros"] = Micros(request.DailyBudget), ["deliveryMethod"] = "STANDARD", ["explicitlyShared"] = false }),
            Operation("campaign", "create", new()
            {
                ["resourceName"] = campaign, ["name"] = request.Name, ["status"] = "PAUSED", ["advertisingChannelType"] = "SEARCH", ["campaignBudget"] = budget,
                // As many clicks as the budget allows, none dearer than the ceiling
                ["targetSpend"] = new JsonObject { ["cpcBidCeilingMicros"] = Micros(request.MaxCpc) },
                ["networkSettings"] = new JsonObject { ["targetGoogleSearch"] = true, ["targetSearchNetwork"] = false, ["targetContentNetwork"] = false },
                // People who are in the region, not those who are only interested in it
                ["geoTargetTypeSetting"] = new JsonObject { ["positiveGeoTargetType"] = "PRESENCE" },
                ["containsEuPoliticalAdvertising"] = "DOES_NOT_CONTAIN_EU_POLITICAL_ADVERTISING",
            }),
            Operation("adGroup", "create", new() { ["resourceName"] = group, ["name"] = "Оголошення", ["campaign"] = campaign, ["status"] = "ENABLED", ["type"] = "SEARCH_STANDARD" }),
            .. RegionIds(request).Select(r => AddLocation(campaign, r)),
            .. request.Keywords.Select(k => AddKeyword(group, k)),
            .. request.NegativeKeywords.Select(k => AddNegative(campaign, k)),
            Operation("adGroupAd", "create", new() { ["adGroup"] = group, ["status"] = "ENABLED", ["ad"] = Ad(request) }),
        ];
        var names = await google.MutateAsync(operations);
        var id = long.Parse(names[1].Split('/')[^1], CultureInfo.InvariantCulture);
        await LogAsync(id, "Create", Changes(new AdCampaignDetail(), request));
        return id;
    }

    public async Task UpdateAsync(long id, SaveAdCampaignRequest request)
    {
        Check(request);
        await OneAtATime.WaitAsync();
        try
        {
            var now = await LoadAsync(id);
            if (!now.View.IsEditable) throw new ArgumentException("Цю кампанію налаштовано в Google Ads. Тут можна змінити лише бюджет або зупинити її");
            await CheckLimitAsync(id, now.Budget, request.DailyBudget, now.View.IsEnabled);

            var campaign = $"customers/{google.CustomerId}/campaigns/{id}";
            var operations = new List<JsonObject>();
            if (request.DailyBudget != now.View.DailyBudget) operations.Add(BudgetUpdate(now.Budget, request.DailyBudget));
            // Google refuses two changes of the same campaign in one request, so they go together
            if (request.Name != now.View.Name || request.MaxCpc != now.View.MaxCpc)
                operations.Add(Operation("campaign", "update", new()
                {
                    ["resourceName"] = campaign, ["name"] = request.Name, ["targetSpend"] = new JsonObject { ["cpcBidCeilingMicros"] = Micros(request.MaxCpc) },
                }, "name,targetSpend.cpcBidCeilingMicros"));

            operations.AddRange(now.Keywords.Where(k => !request.Keywords.Contains(Show(k), Same)).Select(k => Remove("adGroupCriterion", k.Resource)));
            operations.AddRange(request.Keywords.Where(k => !now.Keywords.Select(Show).Contains(k, Same)).Select(k => AddKeyword(now.AdGroup!, k)));
            operations.AddRange(now.Negatives.Where(k => !request.NegativeKeywords.Contains(Show(k), Same)).Select(k => Remove("campaignCriterion", k.Resource)));
            operations.AddRange(request.NegativeKeywords.Where(k => !now.Negatives.Select(Show).Contains(k, Same)).Select(k => AddNegative(campaign, k)));
            var regions = RegionIds(request);
            operations.AddRange(regions.Where(r => now.Locations.All(l => l.Id != r)).Select(r => AddLocation(campaign, r)));
            operations.AddRange(now.Locations.Where(l => !regions.Contains(l.Id)).Select(l => Remove("campaignCriterion", l.Resource)));

            // Google checks a changed ad anew, so it is left alone when nothing in it has changed
            if (request.Url != now.View.Url || !request.Headlines.SequenceEqual(now.View.Headlines) || !request.Descriptions.SequenceEqual(now.View.Descriptions))
            {
                var ad = Ad(request);
                ad["resourceName"] = now.Ad;
                operations.Add(Operation("ad", "update", ad, "finalUrls,responsiveSearchAd.headlines,responsiveSearchAd.descriptions"));
            }

            if (operations.Count == 0) return;
            await google.MutateAsync(operations);
            await LogAsync(id, "Update", Changes(now.View, request));
        }
        finally { OneAtATime.Release(); }
    }

    public async Task SetBudgetAsync(long id, decimal dailyBudget)
    {
        CheckMoney(dailyBudget, "Бюджет на день");
        await OneAtATime.WaitAsync();
        try
        {
            var now = await LoadAsync(id);
            if (now.View.SharedBudget) throw new ArgumentException("Цей бюджет спільний для кількох кампаній. Змініть його в Google Ads");
            await CheckLimitAsync(id, now.Budget, dailyBudget, now.View.IsEnabled);
            if (dailyBudget == now.View.DailyBudget) return;
            await google.MutateAsync([BudgetUpdate(now.Budget, dailyBudget)]);
            await LogAsync(id, "Update", [("DailyBudget", Number(now.View.DailyBudget), Number(dailyBudget))]);
        }
        finally { OneAtATime.Release(); }
    }

    public async Task SetStateAsync(long id, bool isEnabled)
    {
        await OneAtATime.WaitAsync();
        try
        {
            var now = await LoadAsync(id);
            if (now.View.IsEnabled == isEnabled) return;
            // Stopping is always allowed
            if (isEnabled) await CheckLimitAsync(id, now.Budget, now.View.DailyBudget, true);
            await google.MutateAsync([Operation("campaign", "update",
                new() { ["resourceName"] = $"customers/{google.CustomerId}/campaigns/{id}", ["status"] = isEnabled ? "ENABLED" : "PAUSED" }, "status")]);
            await LogAsync(id, "Update", [("AdState", State(!isEnabled), State(isEnabled))]);
        }
        finally { OneAtATime.Release(); }

        static string State(bool enabled) => enabled ? "Працює" : "Зупинена";
    }

    public async Task RemoveAsync(long id)
    {
        var now = await LoadAsync(id);
        await google.MutateAsync([Remove("campaign", $"customers/{google.CustomerId}/campaigns/{id}")]);
        await LogAsync(id, "Delete", [("Name", now.View.Name, null)]);
    }

    public async Task SetLimitAsync(decimal monthlyLimit)
    {
        if (monthlyLimit is < 0 or > 1_000_000) throw new ArgumentException("Ліміт має бути від 0 до 1 000 000 грн");
        var settings = await db.AdsSettings.FindAsync(AdsSettings.Only);
        if (settings is null) db.AdsSettings.Add(settings = new AdsSettings());
        if (settings.MonthlyLimit == monthlyLimit) return;
        var before = settings.MonthlyLimit;
        settings.MonthlyLimit = monthlyLimit;
        await LogAsync(0, "Update", [("MonthlyLimit", Number(before), Number(monthlyLimit))]);
    }

    private async Task<Loaded> LoadAsync(long id, CancellationToken ct = default)
    {
        var campaignTask = google.SearchAsync($"SELECT {CampaignFields} FROM campaign WHERE campaign.id = {id} AND campaign.status != 'REMOVED'", ct);
        var adsTask = google.SearchAsync("SELECT ad_group.resource_name, ad_group_ad.ad.resource_name, ad_group_ad.ad.type, ad_group_ad.ad.final_urls, "
            + "ad_group_ad.ad.responsive_search_ad.headlines, ad_group_ad.ad.responsive_search_ad.descriptions, ad_group_ad.policy_summary.approval_status "
            + $"FROM ad_group_ad WHERE campaign.id = {id} AND ad_group.status != 'REMOVED' AND ad_group_ad.status != 'REMOVED'", ct);
        var groupsTask = google.SearchAsync($"SELECT ad_group.resource_name FROM ad_group WHERE campaign.id = {id} AND ad_group.status != 'REMOVED'", ct);
        var keywordsTask = google.SearchAsync("SELECT ad_group_criterion.resource_name, ad_group_criterion.keyword.text, ad_group_criterion.keyword.match_type, ad_group_criterion.negative "
            + $"FROM ad_group_criterion WHERE campaign.id = {id} AND ad_group_criterion.type = 'KEYWORD' AND ad_group_criterion.status != 'REMOVED' AND ad_group.status != 'REMOVED'", ct);
        var criteriaTask = google.SearchAsync("SELECT campaign_criterion.resource_name, campaign_criterion.type, campaign_criterion.negative, campaign_criterion.keyword.text, "
            + "campaign_criterion.keyword.match_type, campaign_criterion.location.geo_target_constant "
            + $"FROM campaign_criterion WHERE campaign.id = {id} AND campaign_criterion.type IN ('KEYWORD', 'LOCATION') AND campaign_criterion.status != 'REMOVED'", ct);
        await Task.WhenAll(campaignTask, adsTask, groupsTask, keywordsTask, criteriaTask);

        var row = (await campaignTask).FirstOrDefault() ?? throw new KeyNotFoundException("Кампанію не знайдено");
        var (ads, groups, keywords, criteria) = (await adsTask, await groupsTask, await keywordsTask, await criteriaTask);

        var view = Fill(new AdCampaignDetail(), row);
        var loaded = new Loaded
        {
            View = view,
            Budget = Text(row["campaignBudget"]?["resourceName"]),
            Keywords = keywords.Where(k => !Flag(k["adGroupCriterion"]?["negative"])).Select(k => Word(k["adGroupCriterion"]!)).ToList(),
            Negatives = criteria.Where(c => Text(c["campaignCriterion"]?["type"]) == "KEYWORD").Select(c => Word(c["campaignCriterion"]!)).ToList(),
            Locations = criteria.Where(c => Text(c["campaignCriterion"]?["type"]) == "LOCATION" && !Flag(c["campaignCriterion"]?["negative"]))
                .Select(c => (Text(c["campaignCriterion"]!["resourceName"]), long.Parse(Text(c["campaignCriterion"]!["location"]?["geoTargetConstant"]).Split('/')[^1], CultureInfo.InvariantCulture)))
                .ToList(),
        };
        view.Keywords = loaded.Keywords.Select(Show).ToList();
        view.NegativeKeywords = loaded.Negatives.Select(Show).ToList();
        view.Regions = loaded.Locations.Select(l => l.Id).Where(l => l != Ukraine).ToList();
        view.MaxCpc = Money(row["campaign"]?["targetSpend"]?["cpcBidCeilingMicros"]);

        var ad = ads.FirstOrDefault()?["adGroupAd"];
        var texts = ad?["ad"]?["responsiveSearchAd"];
        view.Approval = (string?)ad?["policySummary"]?["approvalStatus"];
        view.Url = (string?)(ad?["ad"]?["finalUrls"] as JsonArray)?.FirstOrDefault() ?? "";
        view.Headlines = Texts(texts?["headlines"]);
        view.Descriptions = Texts(texts?["descriptions"]);
        loaded.AdGroup = (string?)groups.FirstOrDefault()?["adGroup"]?["resourceName"];
        loaded.Ad = (string?)ad?["ad"]?["resourceName"];

        // Saving rewrites the ad and the keywords, so it is allowed only when everything there is shown here
        view.IsEditable = !view.SharedBudget && groups.Count == 1 && ads.Count == 1 && texts is not null
            && Text(row["campaign"]?["advertisingChannelType"]) == "SEARCH" && Text(row["campaign"]?["biddingStrategyType"]) == "TARGET_SPEND"
            && loaded.Keywords.All(k => k.Match != "BROAD") && keywords.Count == loaded.Keywords.Count
            && !Pinned(texts["headlines"]) && !Pinned(texts["descriptions"]);
        return loaded;

        static List<string> Texts(JsonNode? list) => (list as JsonArray ?? []).Select(t => Text(t?["text"])).ToList();
        static bool Pinned(JsonNode? list) => (list as JsonArray ?? []).Any(t => t?["pinnedField"] is not null);
        static Keyword Word(JsonNode c) => new(Text(c["resourceName"]), Text(c["keyword"]?["text"]), Text(c["keyword"]?["matchType"]));
    }

    private static T Fill<T>(T item, JsonNode row) where T : AdCampaignItem
    {
        var (campaign, budget) = (row["campaign"]!, row["campaignBudget"]);
        item.Id = Long(campaign["id"]);
        item.Name = Text(campaign["name"]);
        item.IsEnabled = Text(campaign["status"]) == "ENABLED";
        item.PrimaryStatus = Text(campaign["primaryStatus"]);
        item.Reasons = (campaign["primaryStatusReasons"] as JsonArray ?? []).Select(Text).ToList();
        item.DailyBudget = Money(budget?["amountMicros"]);
        item.SharedBudget = Flag(budget?["explicitlyShared"]);
        return item;
    }

    private async Task<decimal> LimitAsync() => await db.AdsSettings.Where(s => s.Id == AdsSettings.Only).Select(s => s.MonthlyLimit).FirstOrDefaultAsync();

    /// <summary>Daily budgets of the running campaigns. A shared budget counts once.</summary>
    private static Dictionary<string, decimal> RunningBudgets(IEnumerable<JsonNode> rows) => rows
        .Where(r => Text(r["campaign"]?["status"]) == "ENABLED")
        .GroupBy(r => Text(r["campaignBudget"]?["resourceName"]))
        .ToDictionary(g => g.Key, g => Money(g.First()["campaignBudget"]?["amountMicros"]));

    private async Task CheckLimitAsync(long id, string budget, decimal dailyBudget, bool willRun)
    {
        var others = 0m;
        if (willRun)
        {
            var rows = await google.SearchAsync($"SELECT {CampaignFields} FROM campaign WHERE campaign.status = 'ENABLED' AND campaign.id != {id}");
            others = RunningBudgets(rows).Where(b => b.Key != budget).Sum(b => b.Value);
        }
        var limit = await LimitAsync();
        if (Monthly(others + dailyBudget) > limit) throw OverLimit(limit, others);
    }

    private static ArgumentException OverLimit(decimal limit, decimal others)
    {
        var free = Math.Max(0, Math.Floor(limit / DaysInMonth - others));
        return new($"Вийде більше за місячний ліміт {Number(limit)} грн. Цій кампанії можна дати до {Number(free)} грн на день");
    }

    /// <summary>Tidies the request up and refuses what Google would refuse with a less clear message.</summary>
    private static void Check(SaveAdCampaignRequest r)
    {
        r.Name = r.Name.Trim();
        r.Url = r.Url.Trim();
        r.Keywords = Words(r.Keywords);
        r.NegativeKeywords = Words(r.NegativeKeywords);
        r.Headlines = Lines(r.Headlines);
        r.Descriptions = Lines(r.Descriptions);

        if (r.Name.Length is 0 or > 100) throw new ArgumentException("Вкажіть назву кампанії, до 100 символів");
        CheckMoney(r.DailyBudget, "Бюджет на день");
        CheckMoney(r.MaxCpc, "Найбільша ціна за натискання");
        if (r.MaxCpc > r.DailyBudget) throw new ArgumentException("Ціна за натискання більша за бюджет на день");
        if (!Uri.TryCreate(r.Url, UriKind.Absolute, out var url) || url.Scheme != Uri.UriSchemeHttps || url.Host != ShopHost)
            throw new ArgumentException($"Посилання має вести на https://{ShopHost}");
        if (r.Keywords.Count is 0 or > 200) throw new ArgumentException("Потрібно від 1 до 200 ключових слів");
        if (r.NegativeKeywords.Count > 200) throw new ArgumentException("Слів-винятків може бути до 200");
        foreach (var word in r.Keywords.Concat(r.NegativeKeywords).Select(k => Parse(k).Text))
            if (word.Length is 0 or > 80 || word.Split(' ').Length > 10) throw new ArgumentException($"Ключова фраза «{word}» має бути до 80 символів і до 10 слів");
        if (r.Headlines.Count is < 3 or > 15) throw new ArgumentException("Потрібно від 3 до 15 різних заголовків");
        if (r.Descriptions.Count is < 2 or > 4) throw new ArgumentException("Потрібно від 2 до 4 різних описів");
        if (r.Headlines.Find(t => t.Length > 30) is { } headline) throw new ArgumentException($"Заголовок «{headline}» довший за 30 символів");
        if (r.Descriptions.Find(t => t.Length > 90) is { } description) throw new ArgumentException($"Опис «{description}» довший за 90 символів");
        if (r.Regions.Count > 50) throw new ArgumentException("Забагато областей");

        static List<string> Lines(List<string> list) => list.Select(t => t.Trim()).Where(t => t.Length > 0).Distinct(Same).ToList();
        static List<string> Words(List<string> list) => Lines(list.Select(t => string.Join(' ', t.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))).ToList());
    }

    private static void CheckMoney(decimal amount, string name)
    {
        if (amount is < 1 or > 100_000 || decimal.Round(amount, 2) != amount) throw new ArgumentException($"{name}: вкажіть суму від 1 грн");
    }

    private static readonly StringComparer Same = StringComparer.OrdinalIgnoreCase;
    private static (string Text, string Match) Parse(string keyword) =>
        keyword.StartsWith('[') && keyword.EndsWith(']') ? (keyword[1..^1].Trim(), "EXACT") : (keyword.Trim('"', ' '), "PHRASE");
    private static string Show(Keyword k) => k.Match == "EXACT" ? $"[{k.Text}]" : k.Text;

    private static List<long> RegionIds(SaveAdCampaignRequest r) => r.Regions.Count == 0 ? [Ukraine] : r.Regions.Distinct().ToList();

    private static JsonObject Ad(SaveAdCampaignRequest r) => new()
    {
        ["finalUrls"] = new JsonArray(r.Url),
        ["responsiveSearchAd"] = new JsonObject { ["headlines"] = Texts(r.Headlines), ["descriptions"] = Texts(r.Descriptions) },
    };
    private static JsonArray Texts(List<string> texts) => new([.. texts.Select(t => new JsonObject { ["text"] = t })]);
    private static JsonObject KeywordOf(string keyword) => new() { ["text"] = Parse(keyword).Text, ["matchType"] = Parse(keyword).Match };
    private static JsonObject AddKeyword(string group, string keyword) =>
        Operation("adGroupCriterion", "create", new() { ["adGroup"] = group, ["status"] = "ENABLED", ["keyword"] = KeywordOf(keyword) });
    private static JsonObject AddNegative(string campaign, string keyword) =>
        Operation("campaignCriterion", "create", new() { ["campaign"] = campaign, ["negative"] = true, ["keyword"] = KeywordOf(keyword) });
    private static JsonObject AddLocation(string campaign, long id) =>
        Operation("campaignCriterion", "create", new() { ["campaign"] = campaign, ["location"] = new JsonObject { ["geoTargetConstant"] = $"geoTargetConstants/{id}" } });
    private static JsonObject BudgetUpdate(string budget, decimal amount) =>
        Operation("campaignBudget", "update", new() { ["resourceName"] = budget, ["amountMicros"] = Micros(amount) }, "amountMicros");
    private static JsonObject Remove(string what, string resource) => new() { [$"{what}Operation"] = new JsonObject { ["remove"] = resource } };
    private static JsonObject Operation(string what, string action, JsonObject value, string? mask = null)
    {
        var operation = new JsonObject { [action] = value };
        if (mask is not null) operation["updateMask"] = mask;
        return new() { [$"{what}Operation"] = operation };
    }

    private static List<(string Field, string? Old, string? New)> Changes(AdCampaignDetail old, SaveAdCampaignRequest now)
    {
        List<(string, string?, string?)> all =
        [
            ("Name", old.Name, now.Name), ("DailyBudget", Number(old.DailyBudget), Number(now.DailyBudget)), ("MaxCpc", Number(old.MaxCpc), Number(now.MaxCpc)),
            ("AdUrl", old.Url, now.Url), ("Keywords", Join(old.Keywords), Join(now.Keywords)), ("NegativeKeywords", Join(old.NegativeKeywords), Join(now.NegativeKeywords)),
            ("Headlines", Join(old.Headlines), Join(now.Headlines)), ("Descriptions", Join(old.Descriptions), Join(now.Descriptions)),
            ("Regions", Join(old.Regions.Order()), Join(now.Regions.Order())),
        ];
        return all.Where(c => c.Item2 != c.Item3).ToList();
        static string Join<T>(IEnumerable<T> list) => string.Join(", ", list);
    }

    private async Task LogAsync(long id, string action, List<(string Field, string? Old, string? New)> changes)
    {
        var (adminId, name) = admin.GetCurrent();
        db.AuditLogs.Add(new AuditLog
        {
            AdminId = adminId, AdminName = name, EntityType = "AdCampaign", EntityId = id, Action = action, CreatedAt = DateTime.UtcNow,
            // The same shapes as AuditInterceptor writes
            ChangesJson = action == "Create"
                ? JsonSerializer.Serialize(changes.ToDictionary(c => c.Field, c => c.New))
                : JsonSerializer.Serialize(changes.Select(c => new { field = c.Field, old = c.Old, @new = c.New })),
        });
        await db.SaveChangesAsync();
    }

    private static string Days(DateOnly from, DateOnly to) => $"segments.date BETWEEN '{from:yyyy-MM-dd}' AND '{to:yyyy-MM-dd}'";
    private static AdsResults Results(IEnumerable<JsonNode> rows)
    {
        var metrics = rows.Select(r => r["metrics"]).ToList();
        return new() { Cost = metrics.Sum(m => Money(m?["costMicros"])), Clicks = metrics.Sum(m => Long(m?["clicks"])), Impressions = metrics.Sum(m => Long(m?["impressions"])) };
    }

    private static decimal Monthly(decimal daily) => decimal.Round(daily * DaysInMonth, 2);
    private static string Micros(decimal amount) => ((long)(amount * 1_000_000)).ToString(CultureInfo.InvariantCulture);
    private static string Number(decimal amount) => amount.ToString("0.##", CultureInfo.InvariantCulture);
    private static decimal Money(JsonNode? micros) => decimal.Round(Long(micros) / 1_000_000m, 2);
    private static long Long(JsonNode? value) => value is null ? 0 : long.Parse(value.ToString(), CultureInfo.InvariantCulture);
    private static string Text(JsonNode? value) => value?.ToString() ?? "";
    private static bool Flag(JsonNode? value) => value is not null && (bool)value;
}
