using Microsoft.EntityFrameworkCore;
using VypusknykPlus.Application.Data;
using VypusknykPlus.Application.DTOs.Admin;
using VypusknykPlus.Application.Entities;

namespace VypusknykPlus.Application.Services;

public interface IMetricsService
{
    /// <summary>Counts in the background: a counter never slows down or breaks what it counts.</summary>
    void Count(string name, long by = 1);
    Task AddAsync(string name, long by);
    Task<MetricsResponse> GetAsync(DateOnly from, DateOnly to);
}

/// <summary>Names of the counters. Changing one starts it from zero.</summary>
public static class Metric
{
    public const string VisitPrefix = "visit.", StepPrefix = "step.", ShopToolPrefix = "mcp.shop.", AdminToolPrefix = "mcp.admin.", Done = ".done", Refused = ".refused";
    public const string NameLists = "names.lists", NameListsWithProblems = "names.lists_with_problems", NameProblems = "names.problems";

    public static string Visit(string channel) => VisitPrefix + channel;
    public static string Step(string step) => StepPrefix + step;
    public static string Tool(bool isAdmin, string tool, bool done) => (isAdmin ? AdminToolPrefix : ShopToolPrefix) + tool + (done ? Done : Refused);
}

public class MetricsService(AppDbContext db, IBackgroundTaskRunner background) : IMetricsService
{
    public void Count(string name, long by = 1)
    {
        if (by > 0) _ = background.Run("metrics", services => ((IMetricsService)services.GetService(typeof(IMetricsService))!).AddAsync(name, by));
    }

    public async Task AddAsync(string name, long by)
    {
        var day = KyivTime.Today;
        if (db.Database.IsRelational())
        {
            // One statement, so parallel requests neither lose a count nor collide on a new day
            await db.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO "DailyCounters" ("Day", "Name", "Count") VALUES ({day}, {name}, {by})
                ON CONFLICT ("Day", "Name") DO UPDATE SET "Count" = "DailyCounters"."Count" + EXCLUDED."Count"
                """);
            return;
        }
        var counter = await db.DailyCounters.FindAsync(day, name);
        if (counter is null) db.DailyCounters.Add(counter = new DailyCounter { Day = day, Name = name });
        counter.Count += by;
        await db.SaveChangesAsync();
    }

    public async Task<MetricsResponse> GetAsync(DateOnly from, DateOnly to)
    {
        if (to < from) throw new ArgumentException("Кінець періоду раніше за початок");
        var (start, end) = (KyivTime.StartOf(from), KyivTime.StartOf(to.AddDays(1)));

        var orders = await db.Orders.Where(o => o.CreatedAt >= start && o.CreatedAt < end)
            .Select(o => new { o.Source, o.Channel, o.Total, o.OrderStatus.IsDraft, Payment = o.PaymentMethod.Slug, Paid = o.Payments.Sum(p => p.Amount) })
            .ToListAsync();
        var counters = await db.DailyCounters.Where(c => c.Day >= from && c.Day <= to)
            .GroupBy(c => c.Name).Select(g => new { Name = g.Key, Count = g.Sum(c => c.Count) }).ToDictionaryAsync(c => c.Name, c => c.Count);

        // Enough money has come to start the production
        static bool IsPaid(string payment, decimal total, decimal paid) => paid > 0 && paid >= OrderPayment.Required(payment, total);
        var real = orders.Where(o => !o.IsDraft).ToList();
        var agents = orders.Where(o => o.Source == OrderSource.Agent).ToList();
        var byChannel = real.Where(o => o.Channel is not null).ToLookup(o => o.Channel!);

        return new MetricsResponse
        {
            From = from, To = to,
            CountingSince = await db.DailyCounters.MinAsync(c => (DateOnly?)c.Day),
            Sources = real.GroupBy(o => o.Source).Select(g => new MetricsOrders
            {
                Source = g.Key, Orders = g.Count(), Paid = g.Count(o => IsPaid(o.Payment, o.Total, o.Paid)), Total = g.Sum(o => o.Total),
            }).OrderByDescending(s => s.Orders).ToList(),
            Channels = VisitChannel.All.Select(c => new MetricsChannel
            {
                Channel = c, Visits = counters.GetValueOrDefault(Metric.Visit(c)), Orders = byChannel[c].Count(),
                Paid = byChannel[c].Count(o => IsPaid(o.Payment, o.Total, o.Paid)), Total = byChannel[c].Sum(o => o.Total),
            }).Where(c => c.Visits > 0 || c.Orders > 0).OrderByDescending(c => c.Visits).ThenByDescending(c => c.Orders).ToList(),
            Steps = VisitStep.All.Select(s => new MetricsStep { Step = s, Visits = counters.GetValueOrDefault(Metric.Step(s)) }).ToList(),
            StepsSince = await db.DailyCounters.Where(c => c.Name.StartsWith(Metric.StepPrefix)).MinAsync(c => (DateOnly?)c.Day),
            Drafts = new()
            {
                Created = agents.Count, Confirmed = agents.Count(o => !o.IsDraft),
                Paid = agents.Count(o => !o.IsDraft && IsPaid(o.Payment, o.Total, o.Paid)),
            },
            Tools = [.. Tools(false), .. Tools(true)],
            Names = new()
            {
                Lists = counters.GetValueOrDefault(Metric.NameLists), ListsWithProblems = counters.GetValueOrDefault(Metric.NameListsWithProblems),
                Problems = counters.GetValueOrDefault(Metric.NameProblems),
            },
        };

        IEnumerable<MetricsTool> Tools(bool isAdmin)
        {
            var prefix = isAdmin ? Metric.AdminToolPrefix : Metric.ShopToolPrefix;
            return counters.Keys.Where(k => k.StartsWith(prefix)).Select(k => k[prefix.Length..k.LastIndexOf('.')]).Distinct()
                .Select(tool => new MetricsTool
                {
                    Tool = tool, IsAdmin = isAdmin,
                    Done = counters.GetValueOrDefault(Metric.Tool(isAdmin, tool, true)), Refused = counters.GetValueOrDefault(Metric.Tool(isAdmin, tool, false)),
                }).OrderByDescending(t => t.Done + t.Refused);
        }
    }
}
