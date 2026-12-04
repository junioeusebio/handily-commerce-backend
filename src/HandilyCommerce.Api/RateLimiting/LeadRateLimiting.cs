using System.Threading.RateLimiting;

namespace HandilyCommerce.Api.RateLimiting;

/// <summary>
/// Policy name and helpers for POST leads. Registration lives in <see cref="IpRateLimiting"/>.
/// </summary>
public static class LeadRateLimiting
{
    public const string PolicyName = "leads";
    public const string Title = IpRateLimiting.Title;

    /// <summary>Partition key = client IP (after forwarded headers); "unknown" when absent.</summary>
    public static string PartitionKey(HttpContext httpContext) => IpRateLimiting.PartitionKey(httpContext);

    /// <summary>Retry-After in whole seconds (lease metadata, else full window).</summary>
    public static int RetryAfterSeconds(RateLimitLease lease, TimeSpan fallback) =>
        IpRateLimiting.RetryAfterSeconds(lease, fallback);
}
