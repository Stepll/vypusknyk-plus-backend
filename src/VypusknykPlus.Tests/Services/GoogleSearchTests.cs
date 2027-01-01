using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging.Abstractions;
using VypusknykPlus.Application.Data;
using VypusknykPlus.Application.Entities;
using VypusknykPlus.Application.Services;
using Xunit;

namespace VypusknykPlus.Tests.Services;

public class GoogleSearchTests
{
    private sealed class FakeGoogle(bool ok = true) : IGoogleServiceAccount
    {
        public List<string> Sent { get; } = [];

        public Task<(bool Ok, JsonNode Answer)> PostAsync(string url, string scope, JsonObject body, CancellationToken ct = default)
        {
            Assert.EndsWith(".readonly", scope);
            var sent = body.ToJsonString();
            lock (Sent) Sent.Add(sent);
            var answer = sent.Contains("\"query\"") ? """{"rows":[{"keys":["стрічки"],"clicks":2,"impressions":10,"position":3.1428}]}"""
                : sent.Contains("\"page\"") ? """{"rows":[{"keys":["https://vypusk.com.ua/catalog/32"],"clicks":1,"impressions":4,"position":8},{"keys":["https://vypusk.com.ua/catalog"],"clicks":1,"impressions":6,"position":1}]}"""
                : """{"rows":[{"clicks":3,"impressions":12,"position":2.5}]}""";
            return Task.FromResult((ok, JsonNode.Parse(answer)!));
        }
    }

    private static GoogleSearch Create(FakeGoogle google)
    {
        var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        db.Products.Add(new Product { Id = 32, Name = "Стрічка синя", IsDeleted = true });
        db.SaveChanges();
        return new GoogleSearch(google, db, new MemoryCache(new MemoryCacheOptions()), NullLogger<GoogleSearch>.Instance);
    }

    [Fact]
    public async Task Search_NamesProducts_AndIsCached()
    {
        var google = new FakeGoogle();
        var sut = Create(google);

        var found = await sut.GetAsync(new(2027, 1, 1), new(2027, 1, 31));
        await sut.GetAsync(new(2027, 1, 1), new(2027, 1, 31));

        Assert.Equal(3, google.Sent.Count);
        Assert.All(google.Sent, s => Assert.Contains("\"startDate\":\"2027-01-01\",\"endDate\":\"2027-01-31\"", s));
        Assert.Equal((3L, 12L, 2.5), (found.Total.Clicks, found.Total.Impressions, found.Total.Position));
        Assert.Equal(("стрічки", 3.1), (found.Queries[0].Text, found.Queries[0].Position));
        Assert.Equal(["Стрічка синя", null], found.Pages.Select(p => p.Product));
    }

    [Fact]
    public async Task Refusal_IsNotShownAsNoVisitors() =>
        await Assert.ThrowsAsync<GoogleException>(() => Create(new FakeGoogle(ok: false)).GetAsync(new(2027, 1, 1), new(2027, 1, 2)));
}
