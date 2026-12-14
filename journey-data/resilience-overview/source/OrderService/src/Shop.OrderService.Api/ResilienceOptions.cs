public sealed class ResilienceOptions
{
    public int RetryCount { get; set; } = 3;
    public int RetryDelayMilliseconds { get; set; } = 200;
    public int TimeoutSeconds { get; set; } = 10;
}
