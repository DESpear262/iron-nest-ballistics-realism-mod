namespace IronNest.RealisticBallistics.Core;

/// <summary>
/// Tunable projectile data used by the ballistic models. The bundled v1 values
/// are playability-oriented engineering fits to super-heavy firing-table research.
/// </summary>
public sealed record ProjectileProfile(
    ShellKey Shell,
    string Family,
    double MassKilograms,
    IReadOnlyDictionary<int, double> MuzzleVelocityMetresPerSecond,
    AerodynamicProfile Aerodynamics,
    LaunchDispersion Dispersion)
{
    public bool TryGetMuzzleVelocity(int charge, out double velocity) =>
        MuzzleVelocityMetresPerSecond.TryGetValue(charge, out velocity);
}

public sealed record ProfileResolution(
    ProjectileProfile Profile,
    ShellKey RequestedShell,
    bool UsedFallback)
{
    public bool IsExact => !UsedFallback;
}

/// <summary>
/// Research-informed v1 profiles for the fictional 800 mm system. HE charge
/// velocities preserve approximately 5-30 km maximum ranges under the field model.
/// </summary>
public sealed class ProvisionalProjectileCatalog
{
    public const string DataStatus = "RESEARCH_INFORMED_V1_PLAYABILITY_TUNED_SPIN_PROVISIONAL";

    private static readonly ShellKey FallbackKey = ShellKey.From("UNKNOWN");
    private readonly IReadOnlyDictionary<ShellKey, ProjectileProfile> profiles;

    public ProvisionalProjectileCatalog()
    {
        // Calibrated for approximately 5 km field-model maximum-range increments.
        double[] baseline = { 225.8, 327.6, 428.8, 519.0, 596.7, 661.3 };
        var map = new Dictionary<ShellKey, ProjectileProfile>();

        AddFamily(map, baseline, "General-purpose HE", 4800.0, 1.000, FamilyParameters.GeneralPurpose,
            "HE", "HCHE", "THRM", "WP", "INCN");
        AddFamily(map, baseline, "Armor-piercing", 7100.0, 0.875, FamilyParameters.ArmorPiercing,
            "AP", "APHE", "ATMC", "DRIL");
        AddFamily(map, baseline, "Carrier/cargo", 4500.0, 1.025, FamilyParameters.CarrierCargo,
            "PCLM", "CLMN", "FLCH", "CYAN", "EQKE", "TEAR");
        AddFamily(map, baseline, "Light/special-purpose", 4000.0, 1.050, FamilyParameters.LightSpecial,
            "LE", "PHGN", "PRPG", "SMK", "STAR");

        // Explicit, conservative fallback: unknown future shell IDs remain
        // visible to callers while receiving an HE-like proof-of-concept curve.
        map[FallbackKey] = Create(FallbackKey, "Unknown fallback", 4800.0, baseline, 1.000, FamilyParameters.Fallback);
        profiles = map;
    }

    public IReadOnlyCollection<ShellKey> KnownShells => profiles.Keys.Where(k => k != FallbackKey).ToArray();

    public ProfileResolution Resolve(ShellKey shell)
    {
        ShellKey normalized = ShellKey.From(shell.Value);
        return profiles.TryGetValue(normalized, out ProjectileProfile? exact)
            ? new ProfileResolution(exact, normalized, false)
            : new ProfileResolution(profiles[FallbackKey], normalized, true);
    }

    public ProfileResolution Resolve(string? shellId) => Resolve(ShellKey.From(shellId));

    private static void AddFamily(
        IDictionary<ShellKey, ProjectileProfile> destination,
        double[] baseline,
        string family,
        double massKilograms,
        double velocityMultiplier,
        FamilyParameters parameters,
        params string[] shellIds)
    {
        foreach (string shellId in shellIds)
        {
            ShellKey key = ShellKey.From(shellId);
            destination.Add(key, Create(key, family, massKilograms, baseline, velocityMultiplier, parameters));
        }
    }

    private static ProjectileProfile Create(
        ShellKey key,
        string family,
        double massKilograms,
        IEnumerable<double> baseline,
        double multiplier,
        FamilyParameters parameters)
    {
        var charges = baseline
            .Select((velocity, index) => new KeyValuePair<int, double>(index + 1, velocity * multiplier))
            .ToDictionary(pair => pair.Key, pair => pair.Value);
        double area = Math.PI * parameters.CaliberMeters * parameters.CaliberMeters / 4.0;
        return new ProjectileProfile(
            key,
            family,
            massKilograms,
            charges,
            new AerodynamicProfile(parameters.CaliberMeters, area, CreateDragCurve(parameters.DragScale)),
            parameters.Dispersion);
    }

    private static IReadOnlyList<DragCurvePoint> CreateDragCurve(double scale)
    {
        // Common effective curve fitted to USN 16-inch firing-table trajectories.
        // It is an engineering analogue, not a measured Iron Nest wind-tunnel curve.
        (double Mach, double Cd)[] source =
        {
            (0.0, 0.16203), (0.5, 0.16203), (0.8, 0.17676), (0.9, 0.22095),
            (1.0, 0.35352), (1.1, 0.47136), (1.2, 0.45663), (1.5, 0.38298),
            (2.0, 0.32406), (2.5, 0.29460), (3.0, 0.27987),
            (4.0, 0.26514), (5.0, 0.26514)
        };
        return source.Select(point => new DragCurvePoint(point.Mach, point.Cd * scale)).ToArray();
    }

    private sealed record FamilyParameters(
        double CaliberMeters,
        double DragScale,
        LaunchDispersion Dispersion)
    {
        private static LaunchDispersion ResearchDispersion(double mvFractionAtReferenceVelocity = .0015) =>
            new(327.6 * mvFractionAtReferenceVelocity, 0.00025, 0.00055);
        public static FamilyParameters GeneralPurpose { get; } =
            new(0.800, 1.00, ResearchDispersion());
        public static FamilyParameters ArmorPiercing { get; } =
            new(0.800, 1.00, ResearchDispersion());
        public static FamilyParameters CarrierCargo { get; } =
            new(0.800, 1.00, ResearchDispersion());
        public static FamilyParameters LightSpecial { get; } =
            new(0.800, 1.00, ResearchDispersion());
        public static FamilyParameters Fallback { get; } =
            new(0.800, 1.00, ResearchDispersion());
    }
}
