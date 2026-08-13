namespace IronNest.RealisticBallistics.Core;

public enum CompatibilityState
{
    NotChecked,
    CompatibleLegacy,
    Incompatible
}

public readonly record struct ShellKey(string Value)
{
    public static ShellKey From(string? shellId)
    {
        string value = (shellId ?? string.Empty).Trim().ToUpperInvariant();
        if (value == "PLCM") value = "PCLM";
        return new ShellKey(value.Length == 0 ? "UNKNOWN" : value);
    }

    public override string ToString() => Value;
}

public sealed record CalculatorRequest(
    long Sequence,
    DateTimeOffset Timestamp,
    ShellKey SelectedShell,
    float Range,
    int Charge,
    float StockElevation,
    bool StockRejected);

public sealed record LaunchSnapshot(
    long Sequence,
    DateTimeOffset Timestamp,
    string GunName,
    ShellKey ChamberedShell,
    int Charge,
    float Elevation,
    float StockRange,
    float StockPredictedTime,
    float FirePointLocalX,
    float FirePointLocalY);

public sealed record TaggedRound(
    long RoundId,
    LaunchSnapshot Launch,
    long? CalculatorSequence,
    bool CalculatorShellMatched);

public interface IBallisticsMode
{
    string Name { get; }
    bool ReplacesStockBehavior { get; }
    void ObserveCalculator(CalculatorRequest request);
    TaggedRound ObserveLaunch(LaunchSnapshot launch);
}

public sealed class LegacyBallistics : IBallisticsMode
{
    private readonly object sync = new();
    private long nextRoundId;
    private CalculatorRequest? latestCalculator;

    public string Name => "LegacyBallistics";
    public bool ReplacesStockBehavior => false;
    public CalculatorRequest? LatestCalculator { get { lock (sync) return latestCalculator; } }

    public void ObserveCalculator(CalculatorRequest request)
    {
        lock (sync) latestCalculator = request;
    }

    public void ResetSession()
    {
        lock (sync) latestCalculator = null;
    }

    public TaggedRound ObserveLaunch(LaunchSnapshot launch)
    {
        lock (sync)
        {
            long id = ++nextRoundId;
            CalculatorRequest? calculator = latestCalculator;
            return new TaggedRound(
                id,
                launch,
                calculator?.Sequence,
                calculator is not null && calculator.SelectedShell == launch.ChamberedShell);
        }
    }
}

public sealed record CompatibilityReport(
    CompatibilityState State,
    string GameAssemblySha256,
    IReadOnlyList<string> Errors)
{
    public bool CanPatch => State == CompatibilityState.CompatibleLegacy && Errors.Count == 0;
}
