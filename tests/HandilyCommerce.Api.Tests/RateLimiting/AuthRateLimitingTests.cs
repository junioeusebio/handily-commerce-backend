using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using HandilyCommerce.Api.RateLimiting;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;

namespace HandilyCommerce.Api.Tests.RateLimiting;

public class AuthRateLimitingTests(WebApplicationFactory<Program> factory)
    : IClassFixture<WebApplicationFactory<Program>>
{
    private const string LoginPath = "/api/v1/auth/login";
    private const string RefreshPath = "/api/v1/auth/refresh";

    private HttpClient CreateClient(
        int loginLimit = 2,
        int refreshLimit = 2,
        bool loginEnabled = true,
        bool refreshEnabled = true) =>
        factory.WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Testing");
            builder.UseSetting("ConnectionStrings:Default", "");
            builder.UseSetting("RateLimiting:Login:Enabled", loginEnabled.ToString());
            builder.UseSetting("RateLimiting:Login:PermitLimit", loginLimit.ToString());
            builder.UseSetting("RateLimiting:Login:WindowSeconds", "60");
            builder.UseSetting("RateLimiting:Refresh:Enabled", refreshEnabled.ToString());
            builder.UseSetting("RateLimiting:Refresh:PermitLimit", refreshLimit.ToString());
            builder.UseSetting("RateLimiting:Refresh:WindowSeconds", "60");
        }).CreateClient();

    private static async Task<HttpResponseMessage> PostLoginAsync(HttpClient client, string ip)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, LoginPath)
        {
            // Invalid body → 400 without touching auth; still counts toward the limit.
            Content = JsonContent.Create(new { email = "", password = "" })
        };
        request.Headers.Add("X-Forwarded-For", ip);
        return await client.SendAsync(request);
    }

    private static async Task<HttpResponseMessage> PostRefreshAsync(HttpClient client, string ip)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, RefreshPath);
        // No CSRF header → 403 without touching the session store; still counts toward the limit.
        request.Headers.Add("X-Forwarded-For", ip);
        return await client.SendAsync(request);
    }

    [Fact]
    public async Task PostLogin_OverLimit_Returns429ProblemDetailsWithRetryAfter()
    {
        using var client = CreateClient(loginLimit: 2);

        using var first = await PostLoginAsync(client, "203.0.113.20");
        using var second = await PostLoginAsync(client, "203.0.113.20");
        using var third = await PostLoginAsync(client, "203.0.113.20");

        Assert.Equal(HttpStatusCode.BadRequest, first.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, second.StatusCode);
        Assert.Equal((HttpStatusCode)429, third.StatusCode);
        Assert.Equal("application/problem+json", third.Content.Headers.ContentType?.MediaType);
        Assert.True(third.Headers.TryGetValues("Retry-After", out var values));
        Assert.True(int.Parse(values.Single()) > 0);

        using var body = JsonDocument.Parse(await third.Content.ReadAsStringAsync());
        Assert.Equal(429, body.RootElement.GetProperty("status").GetInt32());
        Assert.Equal(IpRateLimiting.Title, body.RootElement.GetProperty("title").GetString());
        Assert.Contains("login", body.RootElement.GetProperty("detail").GetString(), StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Tente novamente", body.RootElement.GetProperty("detail").GetString());
    }

    [Fact]
    public async Task PostLogin_PartitionsByForwardedClientIp()
    {
        using var client = CreateClient(loginLimit: 1);

        using var a1 = await PostLoginAsync(client, "198.51.100.11");
        using var a2 = await PostLoginAsync(client, "198.51.100.11");
        using var b1 = await PostLoginAsync(client, "198.51.100.12");

        Assert.Equal(HttpStatusCode.BadRequest, a1.StatusCode);
        Assert.Equal((HttpStatusCode)429, a2.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, b1.StatusCode);
    }

    [Fact]
    public async Task PostLogin_WhenDisabled_NeverReturns429()
    {
        using var client = CreateClient(loginLimit: 1, loginEnabled: false);

        for (var i = 0; i < 3; i++)
        {
            using var response = await PostLoginAsync(client, "192.0.2.15");
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        }
    }

    [Fact]
    public async Task PostRefresh_OverLimit_Returns429ProblemDetailsWithRetryAfter()
    {
        using var client = CreateClient(refreshLimit: 2);

        using var first = await PostRefreshAsync(client, "203.0.113.30");
        using var second = await PostRefreshAsync(client, "203.0.113.30");
        using var third = await PostRefreshAsync(client, "203.0.113.30");

        Assert.Equal(HttpStatusCode.Forbidden, first.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, second.StatusCode);
        Assert.Equal((HttpStatusCode)429, third.StatusCode);
        Assert.Equal("application/problem+json", third.Content.Headers.ContentType?.MediaType);
        Assert.True(third.Headers.TryGetValues("Retry-After", out var values));
        Assert.True(int.Parse(values.Single()) > 0);

        using var body = JsonDocument.Parse(await third.Content.ReadAsStringAsync());
        Assert.Equal(429, body.RootElement.GetProperty("status").GetInt32());
        Assert.Equal(IpRateLimiting.Title, body.RootElement.GetProperty("title").GetString());
        Assert.Contains("sessão", body.RootElement.GetProperty("detail").GetString(), StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Tente novamente", body.RootElement.GetProperty("detail").GetString());
    }

    [Fact]
    public async Task PostRefresh_PartitionsByForwardedClientIp()
    {
        using var client = CreateClient(refreshLimit: 1);

        using var a1 = await PostRefreshAsync(client, "198.51.100.21");
        using var a2 = await PostRefreshAsync(client, "198.51.100.21");
        using var b1 = await PostRefreshAsync(client, "198.51.100.22");

        Assert.Equal(HttpStatusCode.Forbidden, a1.StatusCode);
        Assert.Equal((HttpStatusCode)429, a2.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, b1.StatusCode);
    }

    [Fact]
    public async Task PostRefresh_WhenDisabled_NeverReturns429()
    {
        using var client = CreateClient(refreshLimit: 1, refreshEnabled: false);

        for (var i = 0; i < 3; i++)
        {
            using var response = await PostRefreshAsync(client, "192.0.2.25");
            Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        }
    }

    [Fact]
    public async Task LoginAndRefresh_UseSeparatePolicies()
    {
        using var client = CreateClient(loginLimit: 1, refreshLimit: 1);

        using var login1 = await PostLoginAsync(client, "203.0.113.40");
        using var login2 = await PostLoginAsync(client, "203.0.113.40");
        using var refresh = await PostRefreshAsync(client, "203.0.113.40");

        Assert.Equal(HttpStatusCode.BadRequest, login1.StatusCode);
        Assert.Equal((HttpStatusCode)429, login2.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, refresh.StatusCode);
    }

    [Fact]
    public async Task LogoutAndMe_AreNotRateLimitedByLoginPolicy()
    {
        using var client = CreateClient(loginLimit: 1);

        using var login1 = await PostLoginAsync(client, "203.0.113.50");
        using var login2 = await PostLoginAsync(client, "203.0.113.50");
        Assert.Equal((HttpStatusCode)429, login2.StatusCode);

        for (var i = 0; i < 3; i++)
        {
            using var me = await client.GetAsync("/api/v1/auth/me");
            using var logout = new HttpRequestMessage(HttpMethod.Post, "/api/v1/auth/logout");
            logout.Headers.Add("X-Forwarded-For", "203.0.113.50");
            using var logoutResponse = await client.SendAsync(logout);
            Assert.Equal(HttpStatusCode.Unauthorized, me.StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, logoutResponse.StatusCode);
        }

        Assert.Equal(HttpStatusCode.BadRequest, login1.StatusCode);
    }

    [Fact]
    public async Task LoginLimit_DoesNotAffectLeads()
    {
        using var client = CreateClient(loginLimit: 1);

        using var login1 = await PostLoginAsync(client, "203.0.113.60");
        using var login2 = await PostLoginAsync(client, "203.0.113.60");
        using var leadRequest = new HttpRequestMessage(HttpMethod.Post, "/api/v1/leads")
        {
            Content = JsonContent.Create(new { name = "", email = "" })
        };
        leadRequest.Headers.Add("X-Forwarded-For", "203.0.113.60");
        using var lead = await client.SendAsync(leadRequest);

        Assert.Equal(HttpStatusCode.BadRequest, login1.StatusCode);
        Assert.Equal((HttpStatusCode)429, login2.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, lead.StatusCode);
    }

    [Fact]
    public void Options_LoginAndRefreshDefaultsAndWindowFloor()
    {
        var login = new LoginRateLimitOptions();
        Assert.True(login.Enabled);
        Assert.Equal(5, login.PermitLimit);
        Assert.Equal(TimeSpan.FromSeconds(60), login.Window);
        Assert.Equal(6, login.SegmentsPerWindow);
        login.WindowSeconds = 0;
        Assert.Equal(TimeSpan.FromSeconds(1), login.Window);

        var refresh = new RefreshRateLimitOptions();
        Assert.True(refresh.Enabled);
        Assert.Equal(20, refresh.PermitLimit);
        Assert.Equal(TimeSpan.FromSeconds(60), refresh.Window);
        Assert.Equal(6, refresh.SegmentsPerWindow);
        refresh.WindowSeconds = 0;
        Assert.Equal(TimeSpan.FromSeconds(1), refresh.Window);
    }
}
