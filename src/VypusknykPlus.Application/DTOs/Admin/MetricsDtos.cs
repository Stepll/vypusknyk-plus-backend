namespace VypusknykPlus.Application.DTOs.Admin;

public class MetricsResponse
{
    public DateOnly From { get; set; }
    public DateOnly To { get; set; }
    /// <summary>The first day of any counter. Before it visits and tools were not counted.</summary>
    public DateOnly? CountingSince { get; set; }
    public List<MetricsOrders> Sources { get; set; } = [];
    public List<MetricsChannel> Channels { get; set; } = [];
    /// <summary>The way to an order, every step of VisitStep in its order.</summary>
    public List<MetricsStep> Steps { get; set; } = [];
    /// <summary>The first day of the steps: they were added later than the visits.</summary>
    public DateOnly? StepsSince { get; set; }
    public MetricsDrafts Drafts { get; set; } = new();
    public List<MetricsTool> Tools { get; set; } = [];
    public MetricsNames Names { get; set; } = new();
}

public class MetricsStep
{
    public string Step { get; set; } = string.Empty;
    /// <summary>Visits that have come this far.</summary>
    public long Visits { get; set; }
}

public class MetricsOrders
{
    /// <summary>One of OrderSource.</summary>
    public string Source { get; set; } = string.Empty;
    public int Orders { get; set; }
    public int Paid { get; set; }
    public decimal Total { get; set; }
}

public class MetricsChannel
{
    /// <summary>One of VisitChannel.</summary>
    public string Channel { get; set; } = string.Empty;
    public long Visits { get; set; }
    public int Orders { get; set; }
    /// <summary>Enough money has come to start the production.</summary>
    public int Paid { get; set; }
    public decimal Total { get; set; }
}

/// <summary>Orders collected by AI assistants: how many were made, and how far they got.</summary>
public class MetricsDrafts
{
    public int Created { get; set; }
    public int Confirmed { get; set; }
    public int Paid { get; set; }
}

public class MetricsTool
{
    public string Tool { get; set; } = string.Empty;
    /// <summary>The tools of the admin panel, not of buyers.</summary>
    public bool IsAdmin { get; set; }
    public long Done { get; set; }
    public long Refused { get; set; }
}

/// <summary>Lists of names checked through AI assistants.</summary>
public class MetricsNames
{
    public long Lists { get; set; }
    public long ListsWithProblems { get; set; }
    public long Problems { get; set; }
}

public class GoogleSearchResponse
{
    public GoogleSearchRow Total { get; set; } = new();
    /// <summary>Google hides rare searches, so they give less than the total.</summary>
    public List<GoogleSearchRow> Queries { get; set; } = [];
    public List<GoogleSearchRow> Pages { get; set; } = [];
}

public class GoogleSearchRow
{
    /// <summary>The search or the address of the page.</summary>
    public string Text { get; set; } = string.Empty;
    /// <summary>Name of the product when it is a product page.</summary>
    public string? Product { get; set; }
    public long Clicks { get; set; }
    public long Impressions { get; set; }
    /// <summary>Average place in the results, 1 is the top.</summary>
    public double Position { get; set; }
}
