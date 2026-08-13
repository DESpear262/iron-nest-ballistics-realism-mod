namespace IronNest.RealisticBallistics.Core;

public readonly record struct Vector3d(double X, double Y, double Z)
{
    public static Vector3d Zero => default;
    public double Magnitude => Math.Sqrt(X * X + Y * Y + Z * Z);
    public static Vector3d operator +(Vector3d a, Vector3d b) => new(a.X + b.X, a.Y + b.Y, a.Z + b.Z);
    public static Vector3d operator -(Vector3d a, Vector3d b) => new(a.X - b.X, a.Y - b.Y, a.Z - b.Z);
    public static Vector3d operator *(Vector3d a, double s) => new(a.X * s, a.Y * s, a.Z * s);
    public static Vector3d operator /(Vector3d a, double s) => new(a.X / s, a.Y / s, a.Z / s);
    public bool IsFinite => double.IsFinite(X) && double.IsFinite(Y) && double.IsFinite(Z);
}

public readonly record struct AtmosphericState(double DensityKgPerCubicMeter, double SpeedOfSoundMetersPerSecond, Vector3d WindMetersPerSecond)
{
    public bool IsValid => double.IsFinite(DensityKgPerCubicMeter) && DensityKgPerCubicMeter >= 0 &&
        double.IsFinite(SpeedOfSoundMetersPerSecond) && SpeedOfSoundMetersPerSecond > 0 && WindMetersPerSecond.IsFinite;
}

public interface IAtmosphere { AtmosphericState Sample(double altitudeMeters); }

/// <summary>1976 ISA troposphere, clamped at sea level and 11 km, with uniform wind.</summary>
public sealed record StandardAtmosphere(Vector3d WindMetersPerSecond, double SeaLevelTemperatureKelvin = 288.15,
    double SeaLevelPressurePascal = 101325.0) : IAtmosphere
{
    public AtmosphericState Sample(double altitudeMeters)
    {
        double h = Math.Clamp(altitudeMeters, 0.0, 11000.0);
        const double lapse = 0.0065, gas = 287.05287, gamma = 1.4, gravity = 9.80665;
        double t = SeaLevelTemperatureKelvin - lapse * h;
        double p = SeaLevelPressurePascal * Math.Pow(t / SeaLevelTemperatureKelvin, gravity / (gas * lapse));
        return new(p / (gas * t), Math.Sqrt(gamma * gas * t), WindMetersPerSecond);
    }
}

public sealed record UniformAtmosphere(AtmosphericState State) : IAtmosphere
{
    public AtmosphericState Sample(double altitudeMeters) => State;
}

public readonly record struct DragTablePoint(double Mach, double Cd);

public sealed class MachDragTable
{
    private readonly DragTablePoint[] points;
    public MachDragTable(IEnumerable<DragTablePoint> points)
    {
        this.points = points.OrderBy(p => p.Mach).ToArray();
        if (this.points.Length == 0 || this.points.Any(p => !double.IsFinite(p.Mach) || p.Mach < 0 || !double.IsFinite(p.Cd) || p.Cd < 0))
            throw new ArgumentException("Drag table requires finite, non-negative points.", nameof(points));
        for (int i = 1; i < this.points.Length; i++) if (this.points[i].Mach <= this.points[i - 1].Mach)
            throw new ArgumentException("Mach values must be strictly increasing.", nameof(points));
    }
    public double CdAt(double mach)
    {
        if (!double.IsFinite(mach) || mach < 0) throw new ArgumentOutOfRangeException(nameof(mach));
        if (mach <= points[0].Mach) return points[0].Cd;
        if (mach >= points[^1].Mach) return points[^1].Cd;
        int hi = Array.BinarySearch(points, new DragTablePoint(mach, 0), Comparer<DragTablePoint>.Create((a,b) => a.Mach.CompareTo(b.Mach)));
        if (hi >= 0) return points[hi].Cd;
        hi = ~hi; DragTablePoint a = points[hi - 1], b = points[hi];
        return a.Cd + (b.Cd - a.Cd) * (mach - a.Mach) / (b.Mach - a.Mach);
    }
    public static MachDragTable Zero { get; } = new(new[] { new DragTablePoint(0, 0) });
    public static MachDragTable ProvisionalG7Like { get; } = new(new[] {
        new DragTablePoint(0, .12), new(.7, .13), new(.9, .20), new(1.0, .32), new(1.2, .29), new(1.5, .22), new(2, .18), new(3, .15) });
}

public sealed record FieldProjectile(double MassKilograms, double DiameterMeters, MachDragTable Drag)
{
    public double ReferenceAreaSquareMeters => Math.PI * DiameterMeters * DiameterMeters / 4.0;
    public bool IsValid => double.IsFinite(MassKilograms) && MassKilograms > 0 && double.IsFinite(DiameterMeters) && DiameterMeters > 0 && Drag is not null;

    /// <summary>Adapts the shared data-driven catalog without duplicating its aerodynamic data.</summary>
    public static FieldProjectile FromProfile(ProjectileProfile profile) => new(profile.MassKilograms,
        profile.Aerodynamics.CaliberMeters,
        new MachDragTable(profile.Aerodynamics.DragCurve.Select(p => new DragTablePoint(p.Mach, p.DragCoefficient))));
}

public sealed record FieldEnvironment(double GravityMetersPerSecondSquared, IAtmosphere Atmosphere)
{
    /// <summary>Optional non-drag forces evaluated continuously by the RK4 integrator.</summary>
    public IAdditionalForceModel? AdditionalForces { get; init; }
    public bool IsValid => double.IsFinite(GravityMetersPerSecondSquared) && GravityMetersPerSecondSquared > 0 && Atmosphere is not null;
}

public interface IAdditionalForceModel
{
    Vector3d Acceleration(Vector3d positionMeters, Vector3d groundRelativeVelocityMetersPerSecond,
        AtmosphericState atmosphere);
}

public readonly record struct TrajectoryState(double TimeSeconds, Vector3d PositionMeters, Vector3d VelocityMetersPerSecond);
public enum TrajectoryStatus { Impacted, TimedOut, InvalidInput, NumericalFailure }
public readonly record struct FieldTrajectory(TrajectoryStatus Status, TrajectoryState Impact, double MaximumAltitudeMeters, int Steps)
{
    public bool HasImpact => Status == TrajectoryStatus.Impacted;
    public double DownrangeMeters => Impact.PositionMeters.X;
    public double CrossrangeMeters => Impact.PositionMeters.Y;
}

public sealed record IntegrationOptions(double TimeStepSeconds = .02, double MaximumTimeSeconds = 300, double GroundAltitudeMeters = 0)
{
    public bool IsValid => double.IsFinite(TimeStepSeconds) && TimeStepSeconds > 0 && double.IsFinite(MaximumTimeSeconds) && MaximumTimeSeconds > 0 && double.IsFinite(GroundAltitudeMeters);
}

public static class FieldBallistics
{
    public static FieldTrajectory Simulate(double muzzleVelocity, double elevationRadians, double azimuthRadians,
        FieldProjectile projectile, FieldEnvironment environment, IntegrationOptions? options = null)
    {
        options ??= new();
        if (!double.IsFinite(muzzleVelocity) || muzzleVelocity <= 0 || !double.IsFinite(elevationRadians) ||
            elevationRadians < 0 || elevationRadians > Math.PI / 2 || !double.IsFinite(azimuthRadians) ||
            !projectile.IsValid || !environment.IsValid || !options.IsValid)
            return new(TrajectoryStatus.InvalidInput, default, double.NaN, 0);
        double ce = Math.Cos(elevationRadians);
        var s = new TrajectoryState(0, new(0, 0, options.GroundAltitudeMeters),
            new(muzzleVelocity * ce * Math.Cos(azimuthRadians), muzzleVelocity * ce * Math.Sin(azimuthRadians), muzzleVelocity * Math.Sin(elevationRadians)));
        double apex = s.PositionMeters.Z; int steps = 0;
        while (s.TimeSeconds < options.MaximumTimeSeconds)
        {
            TrajectoryState previous = s;
            s = StepRk4(s, Math.Min(options.TimeStepSeconds, options.MaximumTimeSeconds - s.TimeSeconds), projectile, environment);
            steps++; apex = Math.Max(apex, s.PositionMeters.Z);
            if (!s.PositionMeters.IsFinite || !s.VelocityMetersPerSecond.IsFinite) return new(TrajectoryStatus.NumericalFailure, s, apex, steps);
            if (s.PositionMeters.Z <= options.GroundAltitudeMeters && s.TimeSeconds > 0)
            {
                double fraction = (previous.PositionMeters.Z - options.GroundAltitudeMeters) /
                    (previous.PositionMeters.Z - s.PositionMeters.Z);
                fraction = Math.Clamp(fraction, 0, 1);
                var impact = new TrajectoryState(previous.TimeSeconds + (s.TimeSeconds - previous.TimeSeconds) * fraction,
                    previous.PositionMeters + (s.PositionMeters - previous.PositionMeters) * fraction,
                    previous.VelocityMetersPerSecond + (s.VelocityMetersPerSecond - previous.VelocityMetersPerSecond) * fraction);
                impact = impact with { PositionMeters = impact.PositionMeters with { Z = options.GroundAltitudeMeters } };
                return new(TrajectoryStatus.Impacted, impact, apex, steps);
            }
        }
        return new(TrajectoryStatus.TimedOut, s, apex, steps);
    }

    private static TrajectoryState StepRk4(TrajectoryState s, double dt, FieldProjectile p, FieldEnvironment e)
    {
        (Vector3d dp, Vector3d dv) F(Vector3d pos, Vector3d vel) => (vel, Acceleration(pos, vel, p, e));
        var k1 = F(s.PositionMeters, s.VelocityMetersPerSecond);
        var k2 = F(s.PositionMeters + k1.dp * (dt/2), s.VelocityMetersPerSecond + k1.dv * (dt/2));
        var k3 = F(s.PositionMeters + k2.dp * (dt/2), s.VelocityMetersPerSecond + k2.dv * (dt/2));
        var k4 = F(s.PositionMeters + k3.dp * dt, s.VelocityMetersPerSecond + k3.dv * dt);
        return new(s.TimeSeconds + dt,
            s.PositionMeters + (k1.dp + k2.dp*2 + k3.dp*2 + k4.dp) * (dt/6),
            s.VelocityMetersPerSecond + (k1.dv + k2.dv*2 + k3.dv*2 + k4.dv) * (dt/6));
    }

    private static Vector3d Acceleration(Vector3d position, Vector3d velocity, FieldProjectile projectile, FieldEnvironment environment)
    {
        AtmosphericState air = environment.Atmosphere.Sample(position.Z);
        if (!air.IsValid) return new(double.NaN, double.NaN, double.NaN);
        Vector3d relative = velocity - air.WindMetersPerSecond; double speed = relative.Magnitude;
        double factor = speed == 0 ? 0 : -.5 * air.DensityKgPerCubicMeter * projectile.ReferenceAreaSquareMeters /
            projectile.MassKilograms * projectile.Drag.CdAt(speed / air.SpeedOfSoundMetersPerSecond) * speed;
        Vector3d extra = environment.AdditionalForces?.Acceleration(position, velocity, air) ?? Vector3d.Zero;
        return relative * factor + new Vector3d(0, 0, -environment.GravityMetersPerSecondSquared) + extra;
    }
}

public enum FieldSolutionStatus { Reachable, Unreachable, InvalidInput, NumericalFailure }
public readonly record struct FieldArc(double ElevationRadians, double AzimuthRadians, FieldTrajectory Trajectory)
{
    public double ElevationDegrees => ElevationRadians * 180 / Math.PI;
    public double DeflectionDegrees => AzimuthRadians * 180 / Math.PI;
}
public readonly record struct FieldFiringSolution(FieldSolutionStatus Status, FieldArc LowArc, FieldArc HighArc)
{
    public bool IsReachable => Status == FieldSolutionStatus.Reachable;
}

public sealed record SolverOptions(double MinimumElevationRadians = .001, double MaximumElevationRadians = Math.PI / 2 - .001,
    int ElevationSamples = 90, double RangeToleranceMeters = .25, double CrossrangeToleranceMeters = .25, int MaximumIterations = 50);

public static class FieldFiringSolver
{
    public static FieldFiringSolution Solve(double targetRangeMeters, double muzzleVelocity, FieldProjectile projectile,
        FieldEnvironment environment, IntegrationOptions? integration = null, SolverOptions? options = null)
    {
        integration ??= new(); options ??= new();
        if (!double.IsFinite(targetRangeMeters) || targetRangeMeters <= 0 || options.ElevationSamples < 4)
            return new(FieldSolutionStatus.InvalidInput, default, default);
        var roots = new List<FieldArc>();
        FieldArc Eval(double angle)
        {
            double az = 0;
            FieldTrajectory tr = default;
            for (int i=0;i<5;i++) { tr = FieldBallistics.Simulate(muzzleVelocity, angle, az, projectile, environment, integration); if (!tr.HasImpact) break; double error = tr.CrossrangeMeters; if (Math.Abs(error) <= options.CrossrangeToleranceMeters) break; az -= Math.Atan2(error, Math.Max(1, tr.DownrangeMeters)); }
            return new(angle, az, tr);
        }
        double a = options.MinimumElevationRadians; FieldArc fa = Eval(a); double ea = fa.Trajectory.DownrangeMeters-targetRangeMeters;
        for(int i=1;i<=options.ElevationSamples;i++)
        {
            double b=options.MinimumElevationRadians+(options.MaximumElevationRadians-options.MinimumElevationRadians)*i/options.ElevationSamples;
            FieldArc fb=Eval(b); double eb=fb.Trajectory.DownrangeMeters-targetRangeMeters;
            if(fa.Trajectory.HasImpact && fb.Trajectory.HasImpact && (ea==0 || Math.Sign(ea)!=Math.Sign(eb)))
            {
                double lo=a, hi=b; FieldArc best=Math.Abs(ea)<Math.Abs(eb)?fa:fb;
                for(int n=0;n<options.MaximumIterations;n++) { double mid=(lo+hi)/2; FieldArc fm=Eval(mid); double em=fm.Trajectory.DownrangeMeters-targetRangeMeters; if(Math.Abs(em)<Math.Abs(best.Trajectory.DownrangeMeters-targetRangeMeters)) best=fm; if(Math.Abs(em)<=options.RangeToleranceMeters) { best=fm; break; } if(Math.Sign(ea)==Math.Sign(em)){lo=mid;ea=em;}else hi=mid; }
                if(!roots.Any(r=>Math.Abs(r.ElevationRadians-best.ElevationRadians)<1e-5)) roots.Add(best);
            }
            a=b; fa=fb; ea=eb;
        }
        if(roots.Count==0) return new(FieldSolutionStatus.Unreachable,default,default);
        roots.Sort((x,y)=>x.ElevationRadians.CompareTo(y.ElevationRadians));
        return new(FieldSolutionStatus.Reachable, roots[0], roots.Count>1?roots[^1]:roots[0]);
    }
}

public readonly record struct LaunchDispersion(double MuzzleVelocitySigmaMps, double ElevationSigmaRadians, double AzimuthSigmaRadians);
public readonly record struct DispersedLaunch(double MuzzleVelocityMps, double ElevationRadians, double AzimuthRadians);
public static class ShotDispersion
{
    public static DispersedLaunch Apply(double speed, double elevation, double azimuth, LaunchDispersion profile, int seed)
    {
        var random = new Random(seed); double Gaussian() { double u1=1-random.NextDouble(),u2=1-random.NextDouble(); return Math.Sqrt(-2*Math.Log(u1))*Math.Cos(2*Math.PI*u2); }
        return new(speed+Gaussian()*profile.MuzzleVelocitySigmaMps, elevation+Gaussian()*profile.ElevationSigmaRadians, azimuth+Gaussian()*profile.AzimuthSigmaRadians);
    }
}
