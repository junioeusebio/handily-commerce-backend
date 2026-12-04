namespace HandilyCommerce.Api.RateLimiting;

/// <summary>
/// Rate limit for POST auth/refresh (section <c>RateLimiting:Refresh</c>). Sliding window per client IP.
/// </summary>
public sealed class RefreshRateLimitOptions : RateLimitOptions
{
    public const string SectionName = "RateLimiting:Refresh";

    public RefreshRateLimitOptions()
    {
        PermitLimit = 20;
        WindowSeconds = 60;
        SegmentsPerWindow = 6;
    }
}
