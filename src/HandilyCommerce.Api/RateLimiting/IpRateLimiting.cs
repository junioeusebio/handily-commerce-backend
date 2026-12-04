using System.Globalization;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Options;

namespace HandilyCommerce.Api.RateLimiting;

/// <summary>
/// Built-in ASP.NET Core RateLimiter for IP-partitioned policies (leads, login, refresh).
/// Client IP comes from <c>RemoteIpAddress</c>, already rewritten by UseForwardedHeaders (Render X-Forwarded-For).
/// </summary>
public static class IpRateLimiting
{
    public const string LoginPolicy = "login";
    public const string RefreshPolicy = "refresh";
    public const string Title = "Muitas requisições";

    public static IServiceCollection AddIpRateLimiting(this IServiceCollection services, IConfiguration configuration)
    {
        services.Configure<LeadRateLimitOptions>(configuration.GetSection(LeadRateLimitOptions.SectionName));
        services.Configure<LoginRateLimitOptions>(configuration.GetSection(LoginRateLimitOptions.SectionName));
        services.Configure<RefreshRateLimitOptions>(configuration.GetSection(RefreshRateLimitOptions.SectionName));

        services.AddRateLimiter(limiter =>
        {
            limiter.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            limiter.OnRejected = (context, cancellationToken) =>
                WriteRejectionAsync(context.HttpContext, context.Lease, cancellationToken);

            AddIpPolicy<LeadRateLimitOptions>(limiter, LeadRateLimiting.PolicyName);
            AddIpPolicy<LoginRateLimitOptions>(limiter, LoginPolicy);
            AddIpPolicy<RefreshRateLimitOptions>(limiter, RefreshPolicy);
        });

        return services;
    }

    /// <summary>Partition key = client IP (after forwarded headers); "unknown" when absent.</summary>
    public static string PartitionKey(HttpContext httpContext) =>
        httpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown";

    /// <summary>Retry-After in whole seconds (lease metadata, else full window).</summary>
    public static int RetryAfterSeconds(RateLimitLease lease, TimeSpan fallback)
    {
        var retry = lease.TryGetMetadata(MetadataName.RetryAfter, out var retryAfter) ? retryAfter : fallback;
        return Math.Max(1, (int)Math.Ceiling(retry.TotalSeconds));
    }

    public static async ValueTask WriteRejectionAsync(HttpContext httpContext, RateLimitLease lease, CancellationToken cancellationToken)
    {
        var policyName = httpContext.GetEndpoint()?.Metadata.GetMetadata<EnableRateLimitingAttribute>()?.PolicyName;
        var window = WindowFor(httpContext, policyName);
        var seconds = RetryAfterSeconds(lease, window);
        httpContext.Response.Headers.RetryAfter = seconds.ToString(CultureInfo.InvariantCulture);

        var minutes = (int)Math.Ceiling(seconds / 60d);
        var problem = TypedResults.Problem(
            statusCode: StatusCodes.Status429TooManyRequests,
            title: Title,
            detail: DetailFor(policyName, minutes),
            extensions: new Dictionary<string, object?> { ["retryAfterSeconds"] = seconds });

        await problem.ExecuteAsync(httpContext);
    }

    internal static void AddIpPolicy<TOptions>(RateLimiterOptions limiter, string policyName)
        where TOptions : RateLimitOptions
    {
        limiter.AddPolicy(policyName, httpContext =>
        {
            var options = httpContext.RequestServices.GetRequiredService<IOptions<TOptions>>().Value;

            if (!options.Enabled)
            {
                return RateLimitPartition.GetNoLimiter($"{policyName}:disabled");
            }

            return RateLimitPartition.GetSlidingWindowLimiter(
                $"{policyName}:{PartitionKey(httpContext)}",
                _ => new SlidingWindowRateLimiterOptions
                {
                    PermitLimit = Math.Max(1, options.PermitLimit),
                    Window = options.Window,
                    SegmentsPerWindow = Math.Max(1, options.SegmentsPerWindow),
                    QueueLimit = 0,
                    AutoReplenishment = true
                });
        });
    }

    private static TimeSpan WindowFor(HttpContext httpContext, string? policyName) =>
        policyName switch
        {
            LoginPolicy => httpContext.RequestServices.GetRequiredService<IOptions<LoginRateLimitOptions>>().Value.Window,
            RefreshPolicy => httpContext.RequestServices.GetRequiredService<IOptions<RefreshRateLimitOptions>>().Value.Window,
            _ => httpContext.RequestServices.GetRequiredService<IOptions<LeadRateLimitOptions>>().Value.Window
        };

    private static string DetailFor(string? policyName, int minutes) =>
        policyName switch
        {
            LoginPolicy => $"Você fez muitas tentativas de login em pouco tempo. Tente novamente em {minutes} minuto(s).",
            RefreshPolicy => $"Você fez muitas tentativas de renovação de sessão em pouco tempo. Tente novamente em {minutes} minuto(s).",
            _ => $"Você enviou muitos contatos em pouco tempo. Tente novamente em {minutes} minuto(s)."
        };
}
