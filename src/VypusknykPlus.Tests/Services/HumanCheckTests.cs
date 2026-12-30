using System.Net;
using System.Security.Claims;
using System.Text;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Moq;
using VypusknykPlus.Api.Controllers;
using VypusknykPlus.Api.Infrastructure;
using VypusknykPlus.Application.Services;
using Xunit;

namespace VypusknykPlus.Tests.Services;

public class HumanCheckTests
{
    private class Cloudflare(string? body) : HttpMessageHandler
    {
        public string? Sent;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Sent = await request.Content!.ReadAsStringAsync(ct);
            if (body is null) throw new HttpRequestException("down");
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
        }
    }

    private static HumanCheck Check(HttpMessageHandler handler, string? secret = "secret") => new(new HttpClient(handler),
        new ConfigurationBuilder().AddInMemoryCollection([new("Turnstile:SecretKey", secret)]).Build(), Mock.Of<ILogger<HumanCheck>>());

    [Theory]
    [InlineData("""{"success":true,"error-codes":[]}""", true)]
    [InlineData("""{"success":false,"error-codes":["invalid-input-response"]}""", false)]
    [InlineData("""{"success":false,"error-codes":["timeout-or-duplicate"]}""", false)]
    [InlineData("""{"success":false}""", false)]
    // Our own trouble must not lock buyers out
    [InlineData("""{"success":false,"error-codes":["invalid-input-secret"]}""", true)]
    [InlineData("<html>", true)]
    [InlineData(null, true)]
    public async Task Token_IsRefusedOnlyWhenCloudflareRefusesTheVisitor(string? answer, bool passed)
    {
        var cloudflare = new Cloudflare(answer);
        Assert.Equal(passed, await Check(cloudflare).PassedAsync("token", "93.184.216.34"));
        Assert.Equal("secret=secret&response=token&remoteip=93.184.216.34", cloudflare.Sent);
    }

    private static async Task<int> Request(IHumanCheck check, string? token = null, bool signedIn = false, bool expired = false)
    {
        var http = new DefaultHttpContext { RequestServices = new ServiceCollection().AddSingleton(check).BuildServiceProvider() };
        if (token is not null) http.Request.Headers[HumanOnlyAttribute.Header] = token;
        if (signedIn || expired) http.Request.Headers.Authorization = "Bearer x";
        if (signedIn) http.User = new ClaimsPrincipal(new ClaimsIdentity([], "jwt"));
        var action = new ActionContext(http, new RouteData(), new ActionDescriptor());
        var context = new ActionExecutingContext(action, [], new Dictionary<string, object?>(), null!);
        var reached = false;
        await new HumanOnlyAttribute().OnActionExecutionAsync(context, () =>
        {
            reached = true;
            return Task.FromResult(new ActionExecutedContext(action, [], null!));
        });
        return reached ? 200 : context.Result switch { UnauthorizedResult => 401, BadRequestObjectResult => 400, _ => 0 };
    }

    [Fact]
    public async Task Endpoint_NeedsATokenOnlyFromAStranger()
    {
        var check = new Mock<IHumanCheck>();
        check.Setup(c => c.PassedAsync("good", It.IsAny<string?>(), It.IsAny<CancellationToken>())).ReturnsAsync(true);

        Assert.Equal(200, await Request(check.Object));   // the key is not set

        check.Setup(c => c.IsOn).Returns(true);
        Assert.Equal(200, await Request(check.Object, "good"));
        Assert.Equal(400, await Request(check.Object, "bad"));
        Assert.Equal(400, await Request(check.Object));
        Assert.Equal(400, await Request(check.Object, new string('x', 2049)));
        Assert.Equal(200, await Request(check.Object, signedIn: true));
        Assert.Equal(401, await Request(check.Object, expired: true));
        Assert.Equal(200, await Request(check.Object, "good", expired: true));
    }

    [Theory]
    [InlineData(nameof(AuthController.Login))]
    [InlineData(nameof(AuthController.Register))]
    [InlineData(nameof(AuthController.ForgotPassword))]
    public void SignIn_IsForHumans(string action) =>
        Assert.NotEmpty(typeof(AuthController).GetMethod(action)!.GetCustomAttributes(typeof(HumanOnlyAttribute), false));

    [Theory]
    [InlineData("::ffff:93.184.216.34", "93.184.216.34")]
    [InlineData("2001:db8::6", "2001:db8::6")]
    public void Address_IsReadable(string ip, string text) => Assert.Equal(text, RateLimits.Readable(IPAddress.Parse(ip)));
}
