using IronNest.RealisticBallistics.Core;

namespace IronNest.RealisticBallistics.Mod;

internal readonly record struct CachedShotSolution(
    ShellKey Shell,
    int Charge,
    double ElevationDegrees,
    double RangeKilometres,
    double CrossrangeKilometres,
    double TimeOfFlightSeconds);

/// <summary>
/// Explicit per-gun result storage. This replaces the transient global speed
/// hand-off used by Difficulty 1 and is safe for multiple gun instances.
/// </summary>
internal sealed class ShotSolutionCache
{
    private readonly object sync = new();
    private readonly Dictionary<nint, CachedShotSolution> byGun = new();

    public void Store(nint gunKey, CachedShotSolution solution)
    {
        lock (sync) byGun[gunKey] = solution;
    }

    public bool TryGet(nint gunKey, ShellKey shell, int charge, double elevationDegrees, out CachedShotSolution solution)
    {
        lock (sync)
        {
            if (byGun.TryGetValue(gunKey, out solution) &&
                solution.Shell == shell && solution.Charge == charge &&
                Math.Abs(solution.ElevationDegrees - elevationDegrees) <= 0.02)
                return true;
            solution = default;
            return false;
        }
    }

    public void Clear()
    {
        lock (sync) byGun.Clear();
    }
}
