namespace IronNest.RealisticBallistics.Core;

/// <summary>One tunable point in a projectile's Mach-dependent drag table.</summary>
public readonly record struct DragCurvePoint(double Mach, double DragCoefficient);

/// <summary>
/// Data-driven aerodynamic geometry and drag. Bundled values are research-informed
/// engineering analogues for a fictional 800 mm system and remain replaceable as a unit.
/// </summary>
public sealed record AerodynamicProfile(
    double CaliberMeters,
    double ReferenceAreaSquareMeters,
    IReadOnlyList<DragCurvePoint> DragCurve)
{
    public double DragCoefficientAtMach(double mach)
    {
        if (!double.IsFinite(mach) || mach < 0 || DragCurve.Count == 0)
            throw new ArgumentOutOfRangeException(nameof(mach));

        if (mach <= DragCurve[0].Mach) return DragCurve[0].DragCoefficient;
        for (int index = 1; index < DragCurve.Count; index++)
        {
            DragCurvePoint upper = DragCurve[index];
            if (mach <= upper.Mach)
            {
                DragCurvePoint lower = DragCurve[index - 1];
                double fraction = (mach - lower.Mach) / (upper.Mach - lower.Mach);
                return lower.DragCoefficient + fraction * (upper.DragCoefficient - lower.DragCoefficient);
            }
        }

        return DragCurve[^1].DragCoefficient;
    }
}

/// <summary>One-sigma variation in physical launch variables; values are projectile-specific.</summary>
public sealed record DispersionProfile(
    double MuzzleVelocitySigmaMps,
    double ElevationSigmaRadians,
    double AzimuthSigmaRadians);
