namespace VypusknykPlus.Application.DTOs.Admin;

public class AdsOverview
{
    /// <summary>Hryvnias a month without VAT.</summary>
    public decimal MonthlyLimit { get; set; }
    /// <summary>The most the running campaigns can spend in a month with their budgets.</summary>
    public decimal Planned { get; set; }
    public decimal SpentThisMonth { get; set; }
    /// <summary>All campaigns in the period, removed ones too.</summary>
    public AdsResults Results { get; set; } = new();
    /// <summary>Orders of the period whose buyer had clicked an ad within 30 days before.</summary>
    public int Orders { get; set; }
    public int PaidOrders { get; set; }
    public decimal OrdersTotal { get; set; }
    public List<AdCampaignItem> Campaigns { get; set; } = [];
}

public class AdsResults
{
    public decimal Cost { get; set; }
    public long Clicks { get; set; }
    public long Impressions { get; set; }
}

public class AdCampaignItem
{
    public long Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public bool IsEnabled { get; set; }
    /// <summary>As Google names it: ELIGIBLE, LIMITED, PENDING, NOT_ELIGIBLE...</summary>
    public string PrimaryStatus { get; set; } = string.Empty;
    public List<string> Reasons { get; set; } = [];
    public decimal DailyBudget { get; set; }
    /// <summary>One budget for several campaigns. It is changed only in Google Ads.</summary>
    public bool SharedBudget { get; set; }
    public AdsResults Results { get; set; } = new();
}

public class AdCampaignDetail : AdCampaignItem
{
    /// <summary>False for a campaign set up in Google Ads in a way this panel cannot show: only its budget and state are changed here.</summary>
    public bool IsEditable { get; set; }
    /// <summary>APPROVED, DISAPPROVED, UNKNOWN while it is being checked...</summary>
    public string? Approval { get; set; }
    public decimal MaxCpc { get; set; }
    public string Url { get; set; } = string.Empty;
    public List<string> Keywords { get; set; } = [];
    public List<string> NegativeKeywords { get; set; } = [];
    public List<string> Headlines { get; set; } = [];
    public List<string> Descriptions { get; set; } = [];
    public List<long> Regions { get; set; } = [];
}

public class SaveAdCampaignRequest
{
    public string Name { get; set; } = string.Empty;
    public decimal DailyBudget { get; set; }
    public decimal MaxCpc { get; set; }
    public string Url { get; set; } = string.Empty;
    /// <summary>A phrase; in [brackets] only this exact search.</summary>
    public List<string> Keywords { get; set; } = [];
    public List<string> NegativeKeywords { get; set; } = [];
    public List<string> Headlines { get; set; } = [];
    public List<string> Descriptions { get; set; } = [];
    /// <summary>Google ids of the regions. Empty: all Ukraine.</summary>
    public List<long> Regions { get; set; } = [];
}

public record AdCampaignStateRequest(bool IsEnabled);
public record AdCampaignBudgetRequest(decimal DailyBudget);
public record AdsLimitRequest(decimal MonthlyLimit);
