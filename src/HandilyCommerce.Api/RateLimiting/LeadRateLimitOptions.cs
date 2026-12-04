namespace HandilyCommerce.Api.RateLimiting;

/// <summary>
/// Rate limit for POST leads (section <c>RateLimiting:Leads</c>). Sliding window per client IP.
/// </summary>
public sealed class LeadRateLimitOptions : RateLimitOptions
{
    public const string SectionName = "RateLimiting:Leads";

    public LeadRateLimitOptions()
    {
        PermitLimit = 5;
        WindowSeconds = 600;
        SegmentsPerWindow = 10;
    }
}
