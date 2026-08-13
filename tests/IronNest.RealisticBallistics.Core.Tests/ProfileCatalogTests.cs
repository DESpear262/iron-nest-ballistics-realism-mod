using IronNest.RealisticBallistics.Core;

internal static class ProfileCatalogTests
{
    public static int Run()
    {
        var catalog = new ProvisionalProjectileCatalog();
        Require(ProvisionalProjectileCatalog.DataStatus.Contains("PROVISIONAL"), "Profile status must warn that data are provisional.");
        Require(catalog.KnownShells.Count == 20, "All 20 currently documented stock shell IDs are explicit.");

        ProfileResolution he = catalog.Resolve(" he ");
        ProfileResolution aphe = catalog.Resolve("APHE");
        Require(he.IsExact && aphe.IsExact, "Known shell IDs resolve exactly.");
        Require(he.Profile.Shell == ShellKey.From("HE"), "Exact profiles retain normalized identity.");
        Require(aphe.Profile.MassKilograms != he.Profile.MassKilograms, "Shell families can carry distinct mass.");
        Require(aphe.Profile.MuzzleVelocityMetresPerSecond[2] != he.Profile.MuzzleVelocityMetresPerSecond[2], "Shell families can carry distinct charge velocity.");
        Require(he.Profile.Aerodynamics.CaliberMeters > 0, "Projectile caliber is explicit and positive.");
        double expectedArea = Math.PI * Math.Pow(he.Profile.Aerodynamics.CaliberMeters, 2) / 4.0;
        Near(he.Profile.Aerodynamics.ReferenceAreaSquareMeters, expectedArea, 1e-12, "Reference area derives from caliber.");
        Require(he.Profile.Aerodynamics.DragCurve.Count >= 8, "Mach drag curve has adequate transonic resolution.");
        Require(he.Profile.Aerodynamics.DragCurve.Zip(he.Profile.Aerodynamics.DragCurve.Skip(1), (a, b) => b.Mach > a.Mach).All(value => value), "Drag curve Mach points increase strictly.");
        Require(he.Profile.Aerodynamics.DragCoefficientAtMach(1.0) > he.Profile.Aerodynamics.DragCoefficientAtMach(0.5), "Transonic drag rise is represented.");
        Near(he.Profile.Aerodynamics.DragCoefficientAtMach(0.9), 0.22095, 1e-12, "Research-fit drag coefficient is retained.");
        Near(aphe.Profile.Aerodynamics.DragCoefficientAtMach(2.0), he.Profile.Aerodynamics.DragCoefficientAtMach(2.0), 1e-12, "V1 families share the research-fit drag curve.");
        Near(he.Profile.Aerodynamics.CaliberMeters, 0.8, 1e-12, "Iron Nest projectile caliber is 800 mm.");
        Near(he.Profile.MassKilograms, 4800, 1e-12, "HE mass uses the research-informed playability profile.");
        Near(aphe.Profile.MassKilograms, 7100, 1e-12, "AP mass uses the research-informed playability profile.");
        Near(he.Profile.MuzzleVelocityMetresPerSecond[1], 225.8, 1e-12, "Charge-one HE velocity is calibrated.");
        Require(he.Profile.Dispersion.MuzzleVelocitySigmaMps > 0, "Muzzle-velocity dispersion is explicit.");
        Require(he.Profile.Dispersion.ElevationSigmaRadians > 0 && he.Profile.Dispersion.AzimuthSigmaRadians > 0, "Angular dispersion is explicit by axis.");

        for (int charge = 1; charge <= 6; charge++)
            Require(he.Profile.TryGetMuzzleVelocity(charge, out double velocity) && velocity > 0, $"HE charge {charge} is defined.");
        Require(!he.Profile.TryGetMuzzleVelocity(0, out _), "Invalid charge zero is rejected explicitly.");
        Require(!he.Profile.TryGetMuzzleVelocity(7, out _), "Unsupported charge seven is rejected explicitly.");

        double previous = 0;
        foreach (double velocity in he.Profile.MuzzleVelocityMetresPerSecond.OrderBy(pair => pair.Key).Select(pair => pair.Value))
        {
            Require(velocity > previous, "Muzzle velocity increases monotonically with charge.");
            previous = velocity;
        }

        ProfileResolution alias = catalog.Resolve("PLCM");
        Require(alias.IsExact && alias.Profile.Shell == ShellKey.From("PCLM"), "Documented PLCM typo/alias resolves to PCLM.");

        ProfileResolution unknown = catalog.Resolve("FUTURE_SHELL");
        Require(unknown.UsedFallback, "Unknown shells use an explicit fallback.");
        Require(unknown.RequestedShell == ShellKey.From("FUTURE_SHELL"), "Fallback resolution preserves requested identity for diagnostics.");
        Require(unknown.Profile.Shell == ShellKey.From("UNKNOWN"), "Fallback profile is unmistakably identified.");
        Require(unknown.Profile.Aerodynamics.DragCurve.Count > 0 && unknown.Profile.Dispersion.MuzzleVelocitySigmaMps > 0, "Fallback has complete Difficulty-2 data.");

        var standardAtmosphere = new StandardAtmosphere(Vector3d.Zero);
        AtmosphericState seaLevel = standardAtmosphere.Sample(0);
        Require(seaLevel.DensityKgPerCubicMeter > 0 && seaLevel.SpeedOfSoundMetersPerSecond > 0, "Default atmosphere is coherent.");
        Require(seaLevel.WindMetersPerSecond == Vector3d.Zero, "Difficulty-2 default wind is explicitly calm.");
        return 30;
    }

    private static void Near(double actual, double expected, double tolerance, string message)
    {
        if (Math.Abs(actual - expected) > tolerance)
            throw new InvalidOperationException($"{message} Expected {expected}, got {actual}.");
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
