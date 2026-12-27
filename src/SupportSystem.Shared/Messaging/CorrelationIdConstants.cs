namespace SupportSystem.Shared.Messaging;

public static class CorrelationIdConstants
{
    public const string HeaderName = "X-Correlation-Id";

    public static string Generate() => Guid.NewGuid().ToString("N")[..12];
}
