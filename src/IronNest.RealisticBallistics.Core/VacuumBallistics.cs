namespace IronNest.RealisticBallistics.Core;

public readonly record struct VacuumEnvironment(double GravityMetersPerSecondSquared)
{
    public const double StandardGravity = 9.80665;
    public static VacuumEnvironment EarthStandard => new(StandardGravity);
    public bool IsValid => double.IsFinite(GravityMetersPerSecondSquared) && GravityMetersPerSecondSquared > 0.0;
}

public readonly record struct TrajectoryPoint(double HorizontalMeters, double HeightMeters);

public readonly record struct FlatGroundTrajectory(
    double LaunchAngleRadians,
    double MuzzleVelocityMetersPerSecond,
    double RangeMeters,
    double TimeOfFlightSeconds,
    double MaximumOrdinateMeters)
{
    public double LaunchAngleDegrees => LaunchAngleRadians * 180.0 / Math.PI;
}

public enum FiringSolutionStatus { Reachable, Unreachable, InvalidInput }

public readonly record struct VacuumArcSolution(
    double ElevationRadians,
    double TimeOfFlightSeconds,
    double MaximumOrdinateMeters)
{
    public double ElevationDegrees => ElevationRadians * 180.0 / Math.PI;
}

public readonly record struct FlatGroundFiringSolution(
    FiringSolutionStatus Status,
    double RequestedRangeMeters,
    double MaximumRangeMeters,
    VacuumArcSolution LowArc,
    VacuumArcSolution HighArc)
{
    public bool IsReachable => Status == FiringSolutionStatus.Reachable;
    public bool HasDistinctArcs => IsReachable && Math.Abs(HighArc.ElevationRadians - LowArc.ElevationRadians) > 1e-12;
    public static FlatGroundFiringSolution Invalid(double range) => new(FiringSolutionStatus.InvalidInput, range, double.NaN, default, default);
    public static FlatGroundFiringSolution Unreachable(double range, double maximum) => new(FiringSolutionStatus.Unreachable, range, maximum, default, default);
}

/// <summary>Deterministic Newtonian projectile motion in a vacuum. All values use SI units.</summary>
public static class VacuumBallistics
{
    private const double ReachabilityRoundoff = 1e-12;

    public static TrajectoryPoint PositionAtTime(double speed, double angleRadians, double timeSeconds, VacuumEnvironment environment)
    {
        ValidateLaunch(speed, angleRadians, environment);
        if (!double.IsFinite(timeSeconds) || timeSeconds < 0.0)
            throw new ArgumentOutOfRangeException(nameof(timeSeconds), "Time must be finite and non-negative.");
        double vx = speed * Math.Cos(angleRadians);
        double vy = speed * Math.Sin(angleRadians);
        return new(vx * timeSeconds, vy * timeSeconds - 0.5 * environment.GravityMetersPerSecondSquared * timeSeconds * timeSeconds);
    }

    public static FlatGroundTrajectory EvaluateFlatGroundLaunch(double speed, double angleRadians, VacuumEnvironment environment)
    {
        ValidateLaunch(speed, angleRadians, environment);
        double vy = speed * Math.Sin(angleRadians);
        double flightTime = 2.0 * vy / environment.GravityMetersPerSecondSquared;
        TrajectoryPoint impact = PositionAtTime(speed, angleRadians, flightTime, environment);
        double apex = vy * vy / (2.0 * environment.GravityMetersPerSecondSquared);
        return new(angleRadians, speed, impact.HorizontalMeters, flightTime, apex);
    }

    /// <summary>Solves both branches for a positive horizontal range at the launch altitude.</summary>
    public static FlatGroundFiringSolution SolveFlatGround(double rangeMeters, double speed, VacuumEnvironment environment)
    {
        if (!double.IsFinite(rangeMeters) || rangeMeters <= 0.0 || !IsValidSpeed(speed) || !environment.IsValid)
            return FlatGroundFiringSolution.Invalid(rangeMeters);

        double speedSquared = speed * speed;
        double maximumRange = speedSquared / environment.GravityMetersPerSecondSquared;
        double normalizedRange = rangeMeters / maximumRange;
        if (normalizedRange > 1.0 + ReachabilityRoundoff)
            return FlatGroundFiringSolution.Unreachable(rangeMeters, maximumRange);

        normalizedRange = Math.Clamp(normalizedRange, 0.0, 1.0);
        double lowAngle = 0.5 * Math.Asin(normalizedRange);
        double highAngle = Math.PI / 2.0 - lowAngle;
        FlatGroundTrajectory low = EvaluateFlatGroundLaunch(speed, lowAngle, environment);
        FlatGroundTrajectory high = EvaluateFlatGroundLaunch(speed, highAngle, environment);
        return new(FiringSolutionStatus.Reachable, rangeMeters, maximumRange,
            new(lowAngle, low.TimeOfFlightSeconds, low.MaximumOrdinateMeters),
            new(highAngle, high.TimeOfFlightSeconds, high.MaximumOrdinateMeters));
    }

    private static bool IsValidSpeed(double speed) =>
        double.IsFinite(speed) && speed > 0.0 && double.IsFinite(speed * speed);

    private static void ValidateLaunch(double speed, double angleRadians, VacuumEnvironment environment)
    {
        if (!IsValidSpeed(speed)) throw new ArgumentOutOfRangeException(nameof(speed), "Muzzle velocity must be finite and positive.");
        if (!double.IsFinite(angleRadians) || angleRadians < 0.0 || angleRadians > Math.PI / 2.0)
            throw new ArgumentOutOfRangeException(nameof(angleRadians), "Elevation must be between 0 and pi/2 radians.");
        if (!environment.IsValid) throw new ArgumentOutOfRangeException(nameof(environment), "Gravity must be finite and positive.");
    }
}
