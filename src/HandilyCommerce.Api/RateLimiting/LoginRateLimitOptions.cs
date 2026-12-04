namespace HandilyCommerce.Api.RateLimiting;

/// <summary>
/// Rate limit for POST auth/login (section <c>RateLimiting:Login</c>). Sliding window per client IP.
/// </summary>
public sealed class LoginRateLimitOptions : RateLimitOptions
{
    public const string SectionName = "RateLimiting:Login";

    public LoginRateLimitOptions()
    {
        PermitLimit = 5;
        WindowSeconds = 60;
        SegmentsPerWindow = 6;
    }
}
