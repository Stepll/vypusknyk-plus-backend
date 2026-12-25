using System.Net;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using VypusknykPlus.Application.Data;
using VypusknykPlus.Application.Entities;
using VypusknykPlus.Application.Services;
using Xunit;

namespace VypusknykPlus.Tests.Services;

public class NovaPoshtaTests
{
    private const string Kyiv = "e718a680-4b33-11e4-ab6d-005056801329";

    private sealed class FakeApi(string body, HttpStatusCode status = HttpStatusCode.OK) : HttpMessageHandler
    {
        public List<string> Requests { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Requests.Add(await request.Content!.ReadAsStringAsync(ct));
            return new HttpResponseMessage(status) { Content = new StringContent(body) };
        }
    }

    private static NovaPoshtaService Create(FakeApi api)
    {
        var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        db.DeliveryMethods.Add(new DeliveryMethod { Id = 1, Slug = "nova-poshta", Settings = """{"apiKey":"secret"}""" });
        db.SaveChanges();
        return new NovaPoshtaService(new HttpClient(api), db, new MemoryCache(new MemoryCacheOptions()));
    }

    [Fact]
    public async Task Cities_SkipPlacesWithoutBranches_AndAreCached()
    {
        var api = new FakeApi("""{"success":true,"data":[{"Addresses":[{"Ref":"a","Present":"м. Київ","Warehouses":5},{"Ref":"b","Present":"с. Київ","Warehouses":0}]}]}""");
        var sut = Create(api);

        Assert.Equal(new NovaPoshtaCity("a", "м. Київ"), Assert.Single(await sut.SearchCitiesAsync("Київ")));
        await sut.SearchCitiesAsync(" київ ");
        Assert.Contains("\"apiKey\":\"secret\"", Assert.Single(api.Requests));
    }

    [Fact]
    public async Task Cities_ShortSearch_DoesNotCallApi()
    {
        var api = new FakeApi("");
        Assert.Empty(await Create(api).SearchCitiesAsync("к"));
        Assert.Empty(api.Requests);
    }

    [Fact]
    public async Task Warehouses_SkipDropOffPoints()
    {
        var api = new FakeApi("""{"success":true,"data":[{"Ref":"1","CityRef":"c","Description":"Відділення №1","CategoryOfWarehouse":"Branch","DenyToSelect":"0"},{"Ref":"2","CityRef":"c","Description":"Пункт","CategoryOfWarehouse":"DropOff","DenyToSelect":"0"}]}""");
        var found = await Create(api).SearchWarehousesAsync(Guid.Parse(Kyiv), "1");
        Assert.Equal(new NovaPoshtaWarehouse("1", "c", "Відділення №1"), Assert.Single(found));
        Assert.Contains(Kyiv, api.Requests[0]);
    }

    [Theory]
    [InlineData("""{"success":false,"data":[],"errors":["bad"]}""", HttpStatusCode.OK)]
    [InlineData("oops", HttpStatusCode.BadGateway)]
    [InlineData("<html>", HttpStatusCode.OK)]
    public async Task ApiFailure_IsReportedAndNotCached(string body, HttpStatusCode status)
    {
        var api = new FakeApi(body, status);
        var sut = Create(api);
        await Assert.ThrowsAsync<NovaPoshtaException>(() => sut.SearchCitiesAsync("Київ"));
        await Assert.ThrowsAsync<NovaPoshtaException>(() => sut.SearchCitiesAsync("Київ"));
        Assert.Equal(2, api.Requests.Count);
    }

    [Fact]
    public void Settings_KeyIsHidden_KeptAndReplaced()
    {
        const string stored = """{"apiKey":"secret","x":1}""";
        Assert.Equal("""{"x":1}""", DeliverySettings.WithoutApiKey(stored));
        Assert.DoesNotContain("secret", DeliverySettings.Mask(stored));
        Assert.Equal("secret", DeliverySettings.GetApiKey(DeliverySettings.Merge("{}", stored, null)));
        Assert.Equal("new", DeliverySettings.GetApiKey(DeliverySettings.Merge("{}", stored, " new ")));
        Assert.Null(DeliverySettings.GetApiKey(DeliverySettings.Merge("{}", stored, "")));
        Assert.Equal("{}", DeliverySettings.WithoutApiKey("not json"));
    }
}
