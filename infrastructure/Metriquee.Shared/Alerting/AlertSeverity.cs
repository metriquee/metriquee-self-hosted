namespace Metriquee.Shared.Alerting;

/// <summary>Operator-facing severity of an alert, lowest to highest.</summary>
public enum AlertSeverity
{
    Info,
    Warning,
    Critical
}

public static class AlertSeverities
{
    public const string Info = "info";
    public const string Warning = "warning";
    public const string Critical = "critical";

    public static bool IsValid(string? value) =>
        value is Info or Warning or Critical;

    public static AlertSeverity Parse(string? value) => value switch
    {
        Critical => AlertSeverity.Critical,
        Warning => AlertSeverity.Warning,
        _ => AlertSeverity.Info
    };
}
