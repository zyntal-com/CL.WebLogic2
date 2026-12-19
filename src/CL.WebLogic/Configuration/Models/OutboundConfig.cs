using CodeLogic.Core.Configuration;

namespace CL.WebLogic.Configuration.Models;

/// <summary>The shared sender of server-to-server notifications (back-channel logout, webhooks).</summary>
public sealed class OutboundConfig
{
    /// <summary>Most notifications waiting to be sent; more are refused (and logged).</summary>
    [ConfigField(Label = "Queue Size", Min = 10, Max = 1000000, Group = "Outbound", Order = 1, RequiresRestart = true)]
    public int MaxQueue { get; set; } = 10_000;

    /// <summary>Tries per notification (first send plus retries, 2 s, 10 s, 1 min, 5 min… apart).</summary>
    [ConfigField(Label = "Attempts", Min = 1, Max = 10, Group = "Outbound", Order = 2)]
    public int MaxAttempts { get; set; } = 4;

    /// <summary>Seconds one request may take.</summary>
    [ConfigField(Label = "Timeout (s)", Min = 1, Max = 120, Group = "Outbound", Order = 3)]
    public int TimeoutSeconds { get; set; } = 10;

    /// <summary>Consecutive failures to one host before it is skipped for <see cref="BreakerSeconds"/>.</summary>
    [ConfigField(Label = "Breaker Failures", Min = 1, Max = 100, Group = "Outbound", Order = 4)]
    public int BreakerFailures { get; set; } = 5;

    /// <summary>Seconds a failing host is skipped.</summary>
    [ConfigField(Label = "Breaker Seconds", Min = 1, Max = 3600, Group = "Outbound", Order = 5)]
    public int BreakerSeconds { get; set; } = 60;
}
