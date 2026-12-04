namespace HandilyCommerce.Api.RateLimiting;

/// <summary>Sliding window per client IP. Derived types set endpoint-specific defaults.</summary>
public class RateLimitOptions
{
    /// <summary>Master switch (default: true).</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>Max requests per client IP inside <see cref="WindowSeconds"/>.</summary>
    public int PermitLimit { get; set; } = 5;

    /// <summary>Window length in seconds.</summary>
    public int WindowSeconds { get; set; } = 60;

    /// <summary>Sliding window segments.</summary>
    public int SegmentsPerWindow { get; set; } = 6;

    public TimeSpan Window => TimeSpan.FromSeconds(Math.Max(1, WindowSeconds));
}
