namespace IronNest.RealisticBallistics.Core;

public readonly record struct AtmosphereLayer(double AltitudeMeters, double DensityKgPerCubicMeter,
    double SpeedOfSoundMetersPerSecond, Vector3d WindMetersPerSecond);

/// <summary>Piecewise-linear vertical atmosphere. Values outside the table clamp to the nearest layer.</summary>
public sealed class LayeredAtmosphere : IAtmosphere
{
    private readonly AtmosphereLayer[] layers;
    public LayeredAtmosphere(IEnumerable<AtmosphereLayer> layers)
    {
        this.layers = layers.OrderBy(x => x.AltitudeMeters).ToArray();
        if (this.layers.Length == 0 || this.layers.Any(x => !double.IsFinite(x.AltitudeMeters) ||
            !new AtmosphericState(x.DensityKgPerCubicMeter, x.SpeedOfSoundMetersPerSecond, x.WindMetersPerSecond).IsValid))
            throw new ArgumentException("At least one valid atmosphere layer is required.", nameof(layers));
        for (int i = 1; i < this.layers.Length; i++)
            if (this.layers[i].AltitudeMeters <= this.layers[i - 1].AltitudeMeters)
                throw new ArgumentException("Layer altitudes must be strictly increasing.", nameof(layers));
    }

    public AtmosphericState Sample(double altitudeMeters)
    {
        if (altitudeMeters <= layers[0].AltitudeMeters) return State(layers[0]);
        if (altitudeMeters >= layers[^1].AltitudeMeters) return State(layers[^1]);
        int hi = Array.FindIndex(layers, x => x.AltitudeMeters > altitudeMeters);
        AtmosphereLayer a = layers[hi - 1], b = layers[hi];
        double t = (altitudeMeters - a.AltitudeMeters) / (b.AltitudeMeters - a.AltitudeMeters);
        return new(Lerp(a.DensityKgPerCubicMeter, b.DensityKgPerCubicMeter, t),
            Lerp(a.SpeedOfSoundMetersPerSecond, b.SpeedOfSoundMetersPerSecond, t),
            a.WindMetersPerSecond + (b.WindMetersPerSecond - a.WindMetersPerSecond) * t);
    }

    private static AtmosphericState State(AtmosphereLayer x) => new(x.DensityKgPerCubicMeter,
        x.SpeedOfSoundMetersPerSecond, x.WindMetersPerSecond);
    private static double Lerp(double a, double b, double t) => a + (b - a) * t;
}

public sealed record CompositeForceModel(params IAdditionalForceModel[] Models) : IAdditionalForceModel
{
    public Vector3d Acceleration(Vector3d positionMeters, Vector3d velocity, AtmosphericState atmosphere)
    {
        Vector3d sum = Vector3d.Zero;
        foreach (IAdditionalForceModel model in Models) sum += model.Acceleration(positionMeters, velocity, atmosphere);
        return sum;
    }
}

/// <summary>
/// Continuous Earth-rotation acceleration. Input/output are shot coordinates (+X downrange, +Y right, +Z up),
/// but the cross product is deliberately evaluated in right-handed local ENU coordinates.
/// Bearing is clockwise from true north.
/// </summary>
public sealed record CoriolisForceModel(double LatitudeRadians, double BearingRadians,
    double RotationRateRadiansPerSecond = 7.292115e-5) : IAdditionalForceModel
{
    public Vector3d Acceleration(Vector3d positionMeters, Vector3d v, AtmosphericState atmosphere)
    {
        double sinB = Math.Sin(BearingRadians), cosB = Math.Cos(BearingRadians);
        // Shot -> ENU: down=(sinB,cosB), right=(cosB,-sinB).
        double vE = v.X * sinB + v.Y * cosB;
        double vN = v.X * cosB - v.Y * sinB;
        double sinLat = Math.Sin(LatitudeRadians), cosLat = Math.Cos(LatitudeRadians);
        double aE = 2 * RotationRateRadiansPerSecond * (sinLat * vN - cosLat * v.Z);
        double aN = -2 * RotationRateRadiansPerSecond * sinLat * vE;
        double aU = 2 * RotationRateRadiansPerSecond * cosLat * vE;
        return new(aE * sinB + aN * cosB, aE * cosB - aN * sinB, aU);
    }
}

/// <summary>
/// Documented empirical v1 placeholder for right-hand rifling. It applies a small acceleration to shot-right,
/// proportional to dynamic-pressure proxy v². This is not a modified-point-mass yaw-of-repose model.
/// </summary>
public sealed record EmpiricalSpinDriftForceModel(double RightAccelerationAtReferenceSpeedMps2,
    double ReferenceSpeedMetersPerSecond = 500) : IAdditionalForceModel
{
    public Vector3d Acceleration(Vector3d positionMeters, Vector3d velocity, AtmosphericState atmosphere)
    {
        return new(0, RightAccelerationAtReferenceSpeedMps2, 0);
    }
}

public sealed record Difficulty3EnvironmentState(IAtmosphere Atmosphere, double LatitudeDegrees = 40,
    double RotationRateRadiansPerSecond = 7.292115e-5);
public sealed record Difficulty3GunState(double BaseMuzzleVelocityMetersPerSecond, double FractionalVelocityBias,
    double PropellantTemperatureCelsius, double ReferenceTemperatureCelsius = 21.1,
    double FractionalVelocityPerDegreeCelsius = .00075)
{
    public double TemperatureAdjustedMuzzleVelocity => BaseMuzzleVelocityMetersPerSecond *
        (1 + FractionalVelocityBias + (PropellantTemperatureCelsius - ReferenceTemperatureCelsius) * FractionalVelocityPerDegreeCelsius);
}
public sealed record Difficulty3AmmunitionState(string LotId, double FractionalVelocityBias);
public sealed record Difficulty3KnowledgeState(Difficulty3EnvironmentState Environment, Difficulty3GunState Gun,
    Difficulty3AmmunitionState Ammunition)
{
    public double MuzzleVelocityMetersPerSecond => Gun.TemperatureAdjustedMuzzleVelocity * (1 + Ammunition.FractionalVelocityBias);
}
public sealed record Difficulty3ScenarioState(int MissionSeed, Difficulty3KnowledgeState True,
    Difficulty3KnowledgeState Estimated);

/// <summary>Scale parameters are fractional standard deviations except temperatures (degrees C) and wind (m/s).</summary>
public sealed record ScenarioMagnitudeProfile(double GunVelocitySigma, double LotVelocitySigma,
    double TemperatureEstimateSigmaCelsius);

public static class Difficulty3ScenarioFactory
{
    public static Difficulty3ScenarioState Create(int missionSeed, double baseMuzzleVelocityMetersPerSecond,
        IAtmosphere trueAtmosphere, IAtmosphere estimatedAtmosphere, string lotId,
        ScenarioMagnitudeProfile magnitudes, string gunId = "gun")
    {
        var random = new StableRandom(((ulong)(uint)missionSeed + 0x9E3779B97F4A7C15UL) ^ StableHash(gunId));
        double gunBias = random.Gaussian() * magnitudes.GunVelocitySigma;
        var lotRandom = new StableRandom((ulong)(uint)missionSeed ^ StableHash(lotId));
        double lotBias = lotRandom.Gaussian() * magnitudes.LotVelocitySigma;
        double trueTemperature = 21.1 + random.Gaussian() * 6;
        double estimatedTemperature = trueTemperature + random.Gaussian() * magnitudes.TemperatureEstimateSigmaCelsius;
        var truth = new Difficulty3KnowledgeState(new(trueAtmosphere),
            new(baseMuzzleVelocityMetersPerSecond, gunBias, trueTemperature), new(lotId, lotBias));
        // Crew estimates nominal weapon/lot velocity; atmosphere implementation contains its own report error.
        var estimate = new Difficulty3KnowledgeState(new(estimatedAtmosphere),
            new(baseMuzzleVelocityMetersPerSecond, 0, estimatedTemperature), new(lotId, 0));
        return new(missionSeed, truth, estimate);
    }

    private static ulong StableHash(string text)
    {
        ulong hash = 14695981039346656037UL;
        foreach (char c in text ?? string.Empty) { hash ^= c; hash *= 1099511628211UL; }
        return hash;
    }

    private sealed class StableRandom
    {
        private ulong state;
        public StableRandom(ulong seed) => state = seed == 0 ? 1UL : seed;
        private double Next()
        {
            state ^= state >> 12; state ^= state << 25; state ^= state >> 27;
            return ((state * 2685821657736338717UL) >> 11) * (1.0 / (1UL << 53));
        }
        public double Gaussian() => Math.Sqrt(-2 * Math.Log(Math.Max(1e-15, 1 - Next()))) * Math.Cos(2 * Math.PI * Next());
    }
}

public static class Difficulty3Ballistics
{
    public static FieldEnvironment EnvironmentFor(Difficulty3EnvironmentState state, double bearingDegreesClockwiseFromNorth,
        bool coriolisEnabled = true, bool rightHandSpinDriftEnabled = true,
        double empiricalSpinRightAccelerationAt500Mps = 0)
    {
        var forces = new List<IAdditionalForceModel>();
        if (coriolisEnabled) forces.Add(new CoriolisForceModel(state.LatitudeDegrees * Math.PI / 180,
            bearingDegreesClockwiseFromNorth * Math.PI / 180, state.RotationRateRadiansPerSecond));
        if (rightHandSpinDriftEnabled && empiricalSpinRightAccelerationAt500Mps != 0)
            forces.Add(new EmpiricalSpinDriftForceModel(empiricalSpinRightAccelerationAt500Mps));
        return new FieldEnvironment(9.80665, state.Atmosphere) { AdditionalForces = new CompositeForceModel(forces.ToArray()) };
    }

    public static FieldFiringSolution SolveEstimated(double targetRangeMeters, double bearingDegreesClockwiseFromNorth,
        Difficulty3KnowledgeState estimated, FieldProjectile projectile, RegistrationCorrection? registration = null,
        string projectileFamily = "", int chargeFamily = 0, bool coriolisEnabled = true,
        bool rightHandSpinDriftEnabled = true, double empiricalSpinRightAccelerationAt500Mps = 0,
        IntegrationOptions? integration = null, SolverOptions? solver = null)
    {
        double range = targetRangeMeters;
        double bearing = bearingDegreesClockwiseFromNorth * Math.PI / 180;
        if (registration is not null && registration.AppliesTo(projectileFamily, chargeFamily))
        {
            CorrectedAim aim = registration.Apply(range, bearing); range = aim.RangeMeters; bearing = aim.BearingRadians;
        }
        // Solver azimuth is relative deflection in shot coordinates; compass bearing only orients Earth rotation.
        FieldEnvironment environment = EnvironmentFor(estimated.Environment, bearing * 180 / Math.PI,
            coriolisEnabled, rightHandSpinDriftEnabled, empiricalSpinRightAccelerationAt500Mps);
        return FieldFiringSolver.Solve(range, estimated.MuzzleVelocityMetersPerSecond, projectile, environment, integration, solver);
    }

    public static FieldTrajectory PropagateTrue(double elevationRadians, double relativeAzimuthRadians,
        double bearingDegreesClockwiseFromNorth, Difficulty3KnowledgeState truth, FieldProjectile projectile,
        bool coriolisEnabled = true, bool rightHandSpinDriftEnabled = true,
        double empiricalSpinRightAccelerationAt500Mps = 0, IntegrationOptions? integration = null) =>
        FieldBallistics.Simulate(truth.MuzzleVelocityMetersPerSecond, elevationRadians, relativeAzimuthRadians, projectile,
            EnvironmentFor(truth.Environment, bearingDegreesClockwiseFromNorth, coriolisEnabled,
                rightHandSpinDriftEnabled, empiricalSpinRightAccelerationAt500Mps), integration);
}

public readonly record struct CorrectedAim(double RangeMeters, double BearingRadians);
public sealed record RegistrationCorrection(double RangeErrorMeters, double DeflectionErrorMeters,
    DateTimeOffset Timestamp, string ProjectileFamily, int ChargeFamily)
{
    /// <summary>Offsets aim opposite the observed-minus-predicted mean error.</summary>
    public CorrectedAim Apply(double targetRangeMeters, double targetBearingRadians)
    {
        double correctedRange = Math.Max(0, targetRangeMeters - RangeErrorMeters);
        double correctedBearing = targetBearingRadians - Math.Atan2(DeflectionErrorMeters, Math.Max(1, targetRangeMeters));
        return new(correctedRange, correctedBearing);
    }
    public bool AppliesTo(string projectileFamily, int chargeFamily) =>
        string.Equals(ProjectileFamily, projectileFamily, StringComparison.OrdinalIgnoreCase) && ChargeFamily == chargeFamily;
}
