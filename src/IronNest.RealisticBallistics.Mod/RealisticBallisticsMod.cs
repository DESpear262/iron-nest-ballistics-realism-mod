using System.Reflection;
using System.Security.Cryptography;
using HarmonyLib;
using Il2Cpp;
using IronNest.RealisticBallistics.Core;
using MelonLoader;
using MelonLoader.Utils;
using UnityEngine;

[assembly: MelonInfo(typeof(IronNest.RealisticBallistics.Mod.RealisticBallisticsMod), "Iron Nest Realistic Ballistics", "0.7.0", "OpenAI Codex")]
[assembly: MelonGame("Iron Nest", "Iron Nest Heavy Turret Simulator")]

namespace IronNest.RealisticBallistics.Mod;

public sealed class RealisticBallisticsMod : MelonMod
{
    private const string SupportedGameAssemblySha256 = "520F6D97D7832CA83C39AAFB3B4C3CFBC58DDB8B7F6E73B4A489B7B6FAECE032";
    private const string HarmonyId = "openai.ironnest.realisticballistics.legacy";
    private static readonly LegacyBallistics Legacy = new();
    private static readonly ProvisionalProjectileCatalog Profiles = new();
    private static readonly FieldEnvironment Environment = new(9.80665,
        new StandardAtmosphere(new Vector3d(5.0, 0.0, 0.0)));
    private static readonly IntegrationOptions Integration = new(0.02, 300, 0);
    private static readonly SolverOptions Solver = new(ElevationSamples: 72, RangeToleranceMeters: 1.0);
    private static readonly ShotSolutionCache ShotCache = new();
    private static long calculatorSequence;
    private static long launchSequence;
    private HarmonyLib.Harmony harmony;
    private static double pendingMapSpeed;
    private static bool pendingMapSpeedValid;
    private static readonly Queue<CachedShotSolution> PendingVisualSolutions = new();
    private static int nextShotSeed = 1729;
    private static int activeScenarioSeed = 1729;
    private readonly SettingsPanel settingsPanel = new();

    internal static CompatibilityReport Compatibility { get; private set; } =
        new(CompatibilityState.NotChecked, string.Empty, Array.Empty<string>());

    public override void OnInitializeMelon()
    {
        BallisticsSettings.Initialize();
        RefreshScenarioSeed();
        Compatibility = CompatibilityGuard.Check(SupportedGameAssemblySha256);
        if (!Compatibility.CanPatch)
        {
            MelonLogger.Error("[RB] Compatibility checks failed; no patches were applied. Stock game remains active.");
            foreach (string error in Compatibility.Errors) MelonLogger.Error($"[RB] {error}");
            return;
        }

        try
        {
            MethodInfo calculator = AccessTools.Method(typeof(ArtilleryComputer), nameof(ArtilleryComputer.OnCalculateButtonPressed));
            MethodInfo fire = AccessTools.Method(typeof(GunController), nameof(GunController.FireShell));
            MethodInfo mapRange = AccessTools.Method(typeof(GunController), nameof(GunController.MapElevationToRange));
            MethodInfo adjustedSpeed = AccessTools.Method(typeof(ShellBlueprint), nameof(ShellBlueprint.GetAdjustedShellSpeed));
            MethodInfo shellVisualInit = AccessTools.Method(typeof(ShellVisual), nameof(ShellVisual.Initialize));
            harmony = new HarmonyLib.Harmony(HarmonyId);
            harmony.Patch(calculator,
                prefix: new HarmonyMethod(typeof(CalculatorPatch), nameof(CalculatorPatch.Prefix)),
                postfix: new HarmonyMethod(typeof(CalculatorPatch), nameof(CalculatorPatch.Postfix)));
            harmony.Patch(fire,
                prefix: new HarmonyMethod(typeof(FirePatch), nameof(FirePatch.Prefix)),
                postfix: new HarmonyMethod(typeof(FirePatch), nameof(FirePatch.Postfix)));
            harmony.Patch(mapRange, postfix: new HarmonyMethod(typeof(RangePatch), nameof(RangePatch.Postfix)));
            harmony.Patch(adjustedSpeed, postfix: new HarmonyMethod(typeof(SpeedPatch), nameof(SpeedPatch.Postfix)));
            harmony.Patch(shellVisualInit, prefix: new HarmonyMethod(typeof(ShellVisualPatch), nameof(ShellVisualPatch.Prefix)));
            PatchGameplaySystems(harmony);
            MelonLogger.Msg($"[RB] Runtime policy active: {BallisticsSettings.Current.Difficulty}. Press F8 for settings.");
            MelonLogger.Warning($"[RB] Projectile data status: {ProvisionalProjectileCatalog.DataStatus}");
            MelonLogger.Msg($"[RB] Build SHA-256: {Compatibility.GameAssemblySha256}");
        }
        catch (Exception ex)
        {
            harmony?.UnpatchSelf();
            Compatibility = new CompatibilityReport(
                CompatibilityState.Incompatible,
                Compatibility.GameAssemblySha256,
                new[] { $"Atomic patch application failed: {ex.GetType().Name}: {ex.Message}" });
            MelonLogger.Error("[RB] Patch transaction failed and was rolled back; stock game remains active.");
            MelonLogger.Error(ex.ToString());
        }
    }

    public override void OnDeinitializeMelon()
    {
        harmony?.UnpatchSelf();
        harmony = null;
    }

    public override void OnUpdate() => settingsPanel.OnUpdate();
    public override void OnGUI() => settingsPanel.OnGui();

    public override void OnSceneWasLoaded(int buildIndex, string sceneName)
    {
        Legacy.ResetSession();
        ShotCache.Clear();
        RefreshScenarioSeed();
        lock (PendingVisualSolutions) PendingVisualSolutions.Clear();
        LotTracking.Reset(activeScenarioSeed);
        BallisticsSettings.LastSolutionSummary = "No mod solution calculated this scene.";
        MelonLogger.Msg($"[RB] Session correlation reset for scene {buildIndex}:{sceneName}.");
    }

    private static void RefreshScenarioSeed()
    {
        BallisticsSettingsData settings = BallisticsSettings.Current;
        activeScenarioSeed = settings.DeveloperMode && settings.UseFixedScenarioSeed
            ? settings.ScenarioSeed
            : RandomNumberGenerator.GetInt32(1, int.MaxValue);
        nextShotSeed = activeScenarioSeed;
        MelonLogger.Msg($"[RB] Scenario seed selected ({(settings.DeveloperMode && settings.UseFixedScenarioSeed ? "fixed developer" : "random mission")}).");
    }

    internal static bool TryCalculate(ArtilleryComputer computer, float rangeKm, int charge)
    {
        FireMissionCardPrinter selectedPrinter = null;
        foreach (FireMissionCardPrinter candidate in Resources.FindObjectsOfTypeAll<FireMissionCardPrinter>())
        {
            if (candidate != null && candidate.artilleryComputer == computer)
            {
                selectedPrinter = candidate;
                break;
            }
        }
        ShellKey shell = ResolveCalculatorShell(selectedPrinter, computer);
        ProfileResolution profile = Profiles.Resolve(shell);
        BallisticsDifficulty mode = BallisticsSettings.Current.Difficulty;
        if (mode == BallisticsDifficulty.Legacy) return false;
        if (!profile.Profile.TryGetMuzzleVelocity(charge, out double velocity))
        {
            computer.InvokeCalculationError(rangeKm, charge, "InvalidCharge");
            return true;
        }
        FieldProjectile projectile = FieldProjectile.FromProfile(profile.Profile);
        FieldFiringSolution solution;
        if (mode == BallisticsDifficulty.Difficulty1)
        {
            FlatGroundFiringSolution vacuum = VacuumBallistics.SolveFlatGround(rangeKm * 1000.0, velocity, VacuumEnvironment.EarthStandard);
            if (!vacuum.IsReachable)
            {
                computer.InvokeCalculationError(rangeKm, charge, "OutOfRange");
                return true;
            }
            solution = VacuumToField(vacuum, velocity);
        }
        else if (mode is BallisticsDifficulty.Difficulty3 or BallisticsDifficulty.Difficulty4 or BallisticsDifficulty.Difficulty5)
        {
            double bearing = ResolveCalculatorBearing(selectedPrinter);
            bool fullFireControl = mode is BallisticsDifficulty.Difficulty4 or BallisticsDifficulty.Difficulty5;
            Difficulty3ScenarioState scenario = CreateScenario(profile.Profile, charge, velocity,
                systematicBias: fullFireControl);
            BallisticsSettingsData settings = BallisticsSettings.Current;
            AdvancedEffectMagnitudes magnitudes = BallisticsSettings.Magnitudes;
            Difficulty3KnowledgeState calculatorKnowledge = fullFireControl ? scenario.Estimated : scenario.True;
            double correctedRange = Math.Max(1, rangeKm * 1000.0 - (fullFireControl ? settings.RegistrationRangeMeters : 0));
            solution = Difficulty3Ballistics.SolveEstimated(correctedRange, bearing, calculatorKnowledge, projectile,
                coriolisEnabled: settings.CoriolisEnabled,
                rightHandSpinDriftEnabled: settings.SpinDriftEnabled,
                empiricalSpinRightAccelerationAt500Mps: 0.0166 * magnitudes.SpinDriftScale,
                integration: Integration, solver: Solver);
            if (fullFireControl)
                solution = ApplyRegistrationDeflection(solution, settings.RegistrationDeflectionMils);
        }
        else
        {
            solution = FieldFiringSolver.Solve(rangeKm * 1000.0, velocity, projectile, Environment, Integration, Solver);
        }
        if (!solution.IsReachable)
        {
            computer.InvokeCalculationError(rangeKm, charge, "OutOfRange");
            MelonLogger.Msg($"[RB] SOLVE {mode} unreachable shell={shell} charge={charge} rangeKm={rangeKm:F3}");
            return true;
        }

        float low = (float)solution.LowArc.ElevationDegrees;
        float high = (float)solution.HighArc.ElevationDegrees;
        bool printHigh = ShouldPrintHighArc(high);
        computer.lastInputRange = rangeKm;
        computer.lastInputCharge = charge;
        computer.lastValidElevation = low;
        computer.errorActive = false;
        computer.waitingForCalculation = false;
        computer.UpdateRangeOdometer(rangeKm);
        computer.elevationOdometer?.SetValueInstant(low);
        computer.UpdateCalculateButtonState(false);
        PrintSolutionsWithCorrectedBearings(computer, selectedPrinter, rangeKm, charge, low, high,
            solution.LowArc.DeflectionDegrees, solution.HighArc.DeflectionDegrees, printHigh);
        BallisticsSettings.LastSolutionSummary = $"Last {mode}: low {low:F2} deg / high {high:F2} deg " +
            $"({(printHigh ? "printed" : "outside printable 45-60 deg window")}); " +
            $"bearing corrections low {solution.LowArc.DeflectionDegrees:+0.000;-0.000;0.000} deg, high {solution.HighArc.DeflectionDegrees:+0.000;-0.000;0.000} deg.";
        MelonLogger.Msg($"[RB] SOLVE shell={shell} fallback={profile.UsedFallback} charge={charge} rangeKm={rangeKm:F3} " +
            $"velocity={velocity:F3} lowDeg={low:F6} highDeg={high:F6} lowTof={solution.LowArc.Trajectory.Impact.TimeSeconds:F6} " +
            $"highTof={solution.HighArc.Trajectory.Impact.TimeSeconds:F6} highPrinted={printHigh} " +
            $"lowDeflection={solution.LowArc.DeflectionDegrees:F6} highDeflection={solution.HighArc.DeflectionDegrees:F6}");
        return true;
    }

    private static void PrintSolutionsWithCorrectedBearings(ArtilleryComputer computer,
        FireMissionCardPrinter printer, float rangeKm, int charge, float lowElevation, float highElevation,
        double lowCorrectionDegrees, double highCorrectionDegrees, bool printHigh)
    {
        DialInteractable bearingDial = printer?.bearingDial;
        if (bearingDial == null)
        {
            computer.OnCalculationSuccess?.Invoke(lowElevation, rangeKm, charge, false);
            if (printHigh) printer?.HandleCalculationSuccess(highElevation, rangeKm, charge, false);
            return;
        }

        float originalBearing = bearingDial.accumulatedValue;
        try
        {
            // FireMissionCardPrinter resolves bearing synchronously while handling each success event.
            // Change only its backing value: no dial event, turret command, or physical bearing is emitted.
            bearingDial.accumulatedValue = (float)NormalizeBearing(originalBearing + lowCorrectionDegrees);
            computer.OnCalculationSuccess?.Invoke(lowElevation, rangeKm, charge, false);
            if (printHigh)
            {
                bearingDial.accumulatedValue = (float)NormalizeBearing(originalBearing + highCorrectionDegrees);
                printer.HandleCalculationSuccess(highElevation, rangeKm, charge, false);
            }
        }
        finally
        {
            bearingDial.accumulatedValue = originalBearing;
        }
    }

    // Use the elevation returned by the active inverse solver. The lower bound
    // suppresses coincident maximum-range roots; the upper bound is the Iron
    // Nest's actual mechanical/game elevation limit.
    private static bool ShouldPrintHighArc(double elevationDegrees) =>
        double.IsFinite(elevationDegrees) && elevationDegrees > 45.0 && elevationDegrees <= 60.0;

    private static FieldFiringSolution VacuumToField(FlatGroundFiringSolution vacuum, double velocity)
    {
        FieldArc Arc(VacuumArcSolution arc)
        {
            FlatGroundTrajectory t = VacuumBallistics.EvaluateFlatGroundLaunch(velocity, arc.ElevationRadians, VacuumEnvironment.EarthStandard);
            var impact = new TrajectoryState(t.TimeOfFlightSeconds, new Vector3d(t.RangeMeters, 0, 0),
                new Vector3d(velocity * Math.Cos(arc.ElevationRadians), 0, -velocity * Math.Sin(arc.ElevationRadians)));
            return new FieldArc(arc.ElevationRadians, 0, new FieldTrajectory(TrajectoryStatus.Impacted, impact, t.MaximumOrdinateMeters, 0));
        }
        return new FieldFiringSolution(FieldSolutionStatus.Reachable, Arc(vacuum.LowArc), Arc(vacuum.HighArc));
    }

    private static FieldFiringSolution ApplyRegistrationDeflection(FieldFiringSolution solution, double mils)
    {
        double radians = -mils / 1000.0;
        return solution with
        {
            LowArc = solution.LowArc with { AzimuthRadians = solution.LowArc.AzimuthRadians + radians },
            HighArc = solution.HighArc with { AzimuthRadians = solution.HighArc.AzimuthRadians + radians }
        };
    }

    private static double ResolveCalculatorBearing(FireMissionCardPrinter printer) =>
        printer?.bearingDial == null ? 0.0 : NormalizeBearing(printer.bearingDial.AccumulatedValue);

    private static double NormalizeBearing(double bearing) => (bearing % 360.0 + 360.0) % 360.0;

    private static Difficulty3ScenarioState CreateScenario(ProjectileProfile profile, int charge, double velocity,
        string gunIdentity = "calculator", bool systematicBias = true)
    {
        BallisticsSettingsData settings = BallisticsSettings.Current;
        AdvancedEffectMagnitudes m = BallisticsSettings.Magnitudes;
        double crosswind = settings.WindEnabled ? m.TruthCrosswindMps : 0;
        double estimateCrosswind = settings.WindEnabled ? crosswind - m.WindEstimateErrorMps : 0;
        double temperature = settings.AtmosphereVariationEnabled ? m.AirTemperatureOffsetC : 0;
        IAtmosphere truth = CreateLayeredAtmosphere(crosswind, temperature);
        IAtmosphere estimate = CreateLayeredAtmosphere(estimateCrosswind, 0);
        double mvSigma = systematicBias && settings.MuzzleVelocityVariationEnabled ? m.MuzzleVelocityBiasFraction : 0;
        Difficulty3ScenarioState state = Difficulty3ScenarioFactory.Create(activeScenarioSeed, velocity, truth, estimate,
            $"{profile.Family}-C{charge}", new ScenarioMagnitudeProfile(mvSigma, 0,
                settings.MuzzleVelocityVariationEnabled ? m.PropellantTemperatureOffsetC : 0), gunIdentity);
        double omega = 7.292115e-5 * (settings.CoriolisEnabled ? m.CoriolisScale : 0);
        return state with
        {
            True = state.True with { Environment = state.True.Environment with { LatitudeDegrees = settings.LatitudeDegrees, RotationRateRadiansPerSecond = omega } },
            Estimated = state.Estimated with { Environment = state.Estimated.Environment with { LatitudeDegrees = settings.LatitudeDegrees, RotationRateRadiansPerSecond = omega } }
        };
    }

    private static IAtmosphere CreateLayeredAtmosphere(double crosswindMps, double temperatureOffsetC)
    {
        // X is downrange and Y is shot-right. Deliberately strong shear makes D3 wiring visible.
        double densityScale = Math.Clamp(288.15 / (288.15 + temperatureOffsetC), 0.75, 1.25);
        return new LayeredAtmosphere(new[]
        {
            new AtmosphereLayer(0, 1.225 * densityScale, 340.3, new Vector3d(2, crosswindMps * 0.55, 0)),
            new AtmosphereLayer(3000, 0.909 * densityScale, 328.6, new Vector3d(5, crosswindMps * 0.85, 0)),
            new AtmosphereLayer(6000, 0.660 * densityScale, 316.4, new Vector3d(8, crosswindMps * 1.05, 0)),
            new AtmosphereLayer(9000, 0.467 * densityScale, 303.8, new Vector3d(11, crosswindMps * 1.20, 0)),
            new AtmosphereLayer(12000, 0.312 * densityScale, 295.1, new Vector3d(14, crosswindMps * 1.30, 0)),
            new AtmosphereLayer(16000, 0.166 * densityScale, 295.1, new Vector3d(17, crosswindMps * 1.38, 0)),
            new AtmosphereLayer(20000, 0.088 * densityScale, 295.1, new Vector3d(20, crosswindMps * 1.45, 0))
        });
    }

    private static double ResolveGunBearing(GunController gun) =>
        gun?.parentTurret == null ? 0.0 : NormalizeBearing(gun.parentTurret.CurrentAngleCompass);

    private static ShellKey ResolveCalculatorShell(FireMissionCardPrinter printer, ArtilleryComputer computer)
    {
        if (printer != null)
        {
            string displayedShell = printer.ResolveShellTypeForPrint();
            ShellKey displayedKey = ShellKey.From(displayedShell);
            if (displayedKey.Value != "UNKNOWN" && displayedKey.Value != "EMPT")
                return displayedKey;
        }
        if (printer?.shellTypeDial != null && printer.shellDefinitions != null)
        {
            int dialValue = Mathf.RoundToInt(printer.shellTypeDial.AccumulatedValue);
            int index = dialValue - 1;
            if (index >= 0 && index < printer.shellDefinitions.Count)
            {
                ShellDefinition definition = printer.shellDefinitions[index];
                if (definition != null) return ShellKey.From(definition.ShellId);
            }
        }
        return ShellKey.From(computer.shellBlueprint?.shellDefinition?.ShellId);
    }

    internal static void ReplaceRange(GunController gun, float elevation, ref float result)
    {
        BallisticsDifficulty mode = BallisticsSettings.Current.Difficulty;
        if (mode == BallisticsDifficulty.Legacy) return;
        ShellBlueprint blueprint = gun.ChamberedShellBlueprint;
        ProfileResolution profile = Profiles.Resolve(blueprint?.shellDefinition?.ShellId);
        if (blueprint == null || !profile.Profile.TryGetMuzzleVelocity(blueprint.currentPowderCharge, out double velocity))
        {
            pendingMapSpeedValid = false;
            return;
        }
        double radians = elevation * Math.PI / 180.0;
        FieldTrajectory trajectory;
        if (mode == BallisticsDifficulty.Difficulty1)
        {
            FlatGroundTrajectory vacuum = VacuumBallistics.EvaluateFlatGroundLaunch(velocity, radians, VacuumEnvironment.EarthStandard);
            var impact = new TrajectoryState(vacuum.TimeOfFlightSeconds, new Vector3d(vacuum.RangeMeters, 0, 0), Vector3d.Zero);
            trajectory = new FieldTrajectory(TrajectoryStatus.Impacted, impact, vacuum.MaximumOrdinateMeters, 0);
        }
        else if (mode is BallisticsDifficulty.Difficulty3 or BallisticsDifficulty.Difficulty4 or BallisticsDifficulty.Difficulty5)
        {
            Difficulty3ScenarioState scenario = CreateScenario(profile.Profile, blueprint.currentPowderCharge, velocity,
                GunIdentity(gun), mode is BallisticsDifficulty.Difficulty4 or BallisticsDifficulty.Difficulty5);
            BallisticsSettingsData s = BallisticsSettings.Current;
            AdvancedEffectMagnitudes m = BallisticsSettings.Magnitudes;
            trajectory = Difficulty3Ballistics.PropagateTrue(radians, 0, ResolveGunBearing(gun), scenario.True,
                FieldProjectile.FromProfile(profile.Profile), s.CoriolisEnabled, s.SpinDriftEnabled,
                0.0166 * m.SpinDriftScale, Integration);
        }
        else trajectory = FieldBallistics.Simulate(velocity, radians, 0,
            FieldProjectile.FromProfile(profile.Profile), Environment, Integration);
        if (!trajectory.HasImpact) return;
        result = (float)(trajectory.DownrangeMeters / 1000.0);
        double crossrangeKm = trajectory.CrossrangeMeters / 1000.0;
        pendingMapSpeed = Math.Sqrt(result * result + crossrangeKm * crossrangeKm) / trajectory.Impact.TimeSeconds;
        pendingMapSpeedValid = double.IsFinite(pendingMapSpeed) && pendingMapSpeed > 0;
        var computed = new CachedShotSolution(profile.RequestedShell, blueprint.currentPowderCharge, elevation,
            result, crossrangeKm, trajectory.Impact.TimeSeconds);
        ShotCache.Store(gun.GetHashCode(), computed);
    }

    internal static void ReplaceAdjustedSpeed(ref float result)
    {
        if (BallisticsSettings.Current.Difficulty == BallisticsDifficulty.Legacy) return;
        if (pendingMapSpeedValid) result = (float)pendingMapSpeed;
    }

    internal static void PrepareShot(GunController gun)
    {
        BallisticsDifficulty mode = BallisticsSettings.Current.Difficulty;
        if (mode == BallisticsDifficulty.Legacy)
        {
            return;
        }
        ShellBlueprint blueprint = gun.ChamberedShellBlueprint;
        ProfileResolution profile = Profiles.Resolve(blueprint?.shellDefinition?.ShellId);
        if (blueprint == null || !profile.Profile.TryGetMuzzleVelocity(blueprint.currentPowderCharge, out double nominalVelocity))
        {
            return;
        }
        double nominalElevation = gun.CurrentElevation * Math.PI / 180.0;
        int seed = nextShotSeed++;
        LaunchDispersion dispersion = BallisticsSettings.Current.DispersionEnabled && mode != BallisticsDifficulty.Difficulty1
            ? profile.Profile.Dispersion with { MuzzleVelocitySigmaMps = nominalVelocity * 0.0015 } : default;
        DispersedLaunch launch = ShotDispersion.Apply(nominalVelocity, nominalElevation, 0, dispersion, seed);
        FieldTrajectory trajectory;
        if (mode == BallisticsDifficulty.Difficulty1)
        {
            FlatGroundTrajectory vacuum = VacuumBallistics.EvaluateFlatGroundLaunch(launch.MuzzleVelocityMps,
                launch.ElevationRadians, VacuumEnvironment.EarthStandard);
            var impact = new TrajectoryState(vacuum.TimeOfFlightSeconds,
                new Vector3d(vacuum.RangeMeters, 0, 0), Vector3d.Zero);
            trajectory = new FieldTrajectory(TrajectoryStatus.Impacted, impact, vacuum.MaximumOrdinateMeters, 0);
        }
        else if (mode is BallisticsDifficulty.Difficulty3 or BallisticsDifficulty.Difficulty4 or BallisticsDifficulty.Difficulty5)
        {
            Difficulty3ScenarioState scenario = CreateScenario(profile.Profile, blueprint.currentPowderCharge, nominalVelocity,
                GunIdentity(gun), mode is BallisticsDifficulty.Difficulty4 or BallisticsDifficulty.Difficulty5);
            BallisticsSettingsData s = BallisticsSettings.Current;
            AdvancedEffectMagnitudes m = BallisticsSettings.Magnitudes;
            double lotMultiplier = mode is BallisticsDifficulty.Difficulty4 or BallisticsDifficulty.Difficulty5
                ? LotTracking.PhysicalVelocityMultiplier(gun) : 1.0;
            trajectory = Difficulty3Ballistics.PropagateTrue(launch.ElevationRadians, launch.AzimuthRadians,
                ResolveGunBearing(gun), scenario.True with
                {
                    Gun = scenario.True.Gun with { BaseMuzzleVelocityMetersPerSecond = launch.MuzzleVelocityMps * lotMultiplier }
                }, FieldProjectile.FromProfile(profile.Profile), s.CoriolisEnabled, s.SpinDriftEnabled,
                0.0166 * m.SpinDriftScale, Integration);
        }
        else trajectory = FieldBallistics.Simulate(launch.MuzzleVelocityMps, launch.ElevationRadians,
            launch.AzimuthRadians, FieldProjectile.FromProfile(profile.Profile), Environment, Integration);
        if (!trajectory.HasImpact)
        {
            MelonLogger.Error($"[RB] SHOT failed shell={profile.RequestedShell} charge={blueprint.currentPowderCharge} seed={seed} status={trajectory.Status}");
            return;
        }
        var pendingVisualSolution = new CachedShotSolution(profile.RequestedShell, blueprint.currentPowderCharge,
            gun.CurrentElevation, trajectory.DownrangeMeters / 1000.0, trajectory.CrossrangeMeters / 1000.0,
            trajectory.Impact.TimeSeconds);
        lock (PendingVisualSolutions) PendingVisualSolutions.Enqueue(pendingVisualSolution);
        ShotCache.Store(gun.GetHashCode(), pendingVisualSolution);
        MelonLogger.Msg($"[RB] SHOT shell={profile.RequestedShell} charge={blueprint.currentPowderCharge} seed={seed} " +
            $"rangeKm={pendingVisualSolution.RangeKilometres:F6} crossKm={pendingVisualSolution.CrossrangeKilometres:F6} " +
            $"tof={pendingVisualSolution.TimeOfFlightSeconds:F6}");
    }

    internal static void AdjustVisual(ref Vector2 startPos, ref Vector2 targetPos, ref float travelDuration)
    {
        CachedShotSolution pendingVisualSolution;
        lock (PendingVisualSolutions)
        {
            if (PendingVisualSolutions.Count == 0) return;
            pendingVisualSolution = PendingVisualSolutions.Dequeue();
        }
        Vector2 direction = (targetPos - startPos).normalized;
        // Map coordinates use compass-clockwise bearing. The prior CCW perpendicular
        // displayed positive shot-right physics as compass-left (e.g. east -> north).
        Vector2 right = new(direction.y, -direction.x);
        targetPos = startPos + direction * (float)pendingVisualSolution.RangeKilometres + right * (float)pendingVisualSolution.CrossrangeKilometres;
        travelDuration = (float)pendingVisualSolution.TimeOfFlightSeconds;
        pendingMapSpeedValid = false;
    }

    private static string GunIdentity(GunController gun) => gun?.gunName ?? $"gun-{gun?.GetHashCode() ?? 0}";

    private static void PatchGameplaySystems(HarmonyLib.Harmony patcher)
    {
        patcher.Patch(AccessTools.Method(typeof(RequisitionSlot), nameof(RequisitionSlot.FireRequisitionTrigger)),
            prefix: new HarmonyMethod(typeof(LotRequisitionPatch), nameof(LotRequisitionPatch.Prefix)));
        patcher.Patch(AccessTools.Method(typeof(PowderChargeController), nameof(PowderChargeController.OnChargeButtonPressed)),
            prefix: new HarmonyMethod(typeof(LotPowderSelectPatch), nameof(LotPowderSelectPatch.Prefix)),
            postfix: new HarmonyMethod(typeof(LotPowderSelectPatch), nameof(LotPowderSelectPatch.Postfix)));
        patcher.Patch(AccessTools.Method(typeof(PowderChargeInventory), nameof(PowderChargeInventory.TryUseCharge)),
            postfix: new HarmonyMethod(typeof(LotPowderUsePatch), nameof(LotPowderUsePatch.Postfix)));
        patcher.Patch(AccessTools.Method(typeof(PowderChargeController), nameof(PowderChargeController.OnLoadChargesPressed)),
            prefix: new HarmonyMethod(typeof(LotPowderRamPatch), nameof(LotPowderRamPatch.Prefix)));
        patcher.Patch(AccessTools.Method(typeof(ArtilleryReloadController), nameof(ArtilleryReloadController.AnimationEvent_TransferShellToChamber)),
            prefix: new HarmonyMethod(typeof(LotShellChamberPatch), nameof(LotShellChamberPatch.Prefix)));
        patcher.Patch(AccessTools.Method(typeof(CounterBatteryTimer), nameof(CounterBatteryTimer.Init)),
            prefix: new HarmonyMethod(typeof(CounterBatteryInitPatch), nameof(CounterBatteryInitPatch.Prefix)));
        patcher.Patch(AccessTools.Method(typeof(CounterBatteryCinematicImpactSpawner), "ScheduleNext"),
            postfix: new HarmonyMethod(typeof(CounterBatterySchedulePatch), nameof(CounterBatterySchedulePatch.Postfix)));
    }

    internal static void ObserveCalculator(ArtilleryComputer computer, float attemptedRange, int attemptedCharge)
    {
        var request = new CalculatorRequest(
            Interlocked.Increment(ref calculatorSequence),
            DateTimeOffset.UtcNow,
            ShellKey.From(computer.shellBlueprint?.shellDefinition?.ShellId),
            attemptedRange,
            attemptedCharge,
            computer.lastValidElevation,
            computer.errorActive);
        Legacy.ObserveCalculator(request);
        MelonLogger.Msg($"[RB] CALC legacy seq={request.Sequence} shell={request.SelectedShell} range={request.Range:F3} " +
            $"charge={request.Charge} elevation={request.StockElevation:F6} rejected={request.StockRejected}");
    }

    internal static void ObserveLaunch(GunController gun)
    {
        ShellBlueprint blueprint = gun.ChamberedShellBlueprint;
        Vector3 local = gun.firePoint == null ? Vector3.zero : gun.firePoint.localPosition;
        var launch = new LaunchSnapshot(
            Interlocked.Increment(ref launchSequence),
            DateTimeOffset.UtcNow,
            gun.gunName ?? "<unknown>",
            ShellKey.From(blueprint?.shellDefinition?.ShellId),
            blueprint?.currentPowderCharge ?? -1,
            gun.CurrentElevation,
            gun.CurrentRange,
            gun.PredictedImpactTime,
            local.x,
            local.y);
        TaggedRound round = Legacy.ObserveLaunch(launch);
        MelonLogger.Msg($"[RB] FIRE legacy round={round.RoundId} seq={launch.Sequence} gun={launch.GunName} " +
            $"shell={launch.ChamberedShell} charge={launch.Charge} elevation={launch.Elevation:F6} " +
            $"range={launch.StockRange:F3} tof={launch.StockPredictedTime:F6} calculatorSeq={round.CalculatorSequence?.ToString() ?? "none"} " +
            $"shellMatch={round.CalculatorShellMatched}");
    }
}

internal static class CompatibilityGuard
{
    internal static CompatibilityReport Check(string expectedHash)
    {
        var errors = new List<string>();
        string gameAssembly = Path.Combine(MelonEnvironment.GameRootDirectory, "GameAssembly.dll");
        string hash = File.Exists(gameAssembly)
            ? Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(gameAssembly)))
            : string.Empty;
        if (!string.Equals(hash, expectedHash, StringComparison.OrdinalIgnoreCase))
            errors.Add($"Unsupported GameAssembly.dll hash: {hash}");

        Validate(errors, typeof(ArtilleryComputer), nameof(ArtilleryComputer.OnCalculateButtonPressed), typeof(void));
        Validate(errors, typeof(GunController), nameof(GunController.FireShell), typeof(void));
        Validate(errors, typeof(GunController), nameof(GunController.MapElevationToRange), typeof(float), typeof(float));
        Validate(errors, typeof(ShellBlueprint), nameof(ShellBlueprint.GetAdjustedShellSpeed), typeof(float));
        Validate(errors, typeof(ShellVisual), nameof(ShellVisual.Initialize), typeof(void), typeof(Vector2), typeof(Vector2), typeof(float), typeof(ShellDefinition));

        return new CompatibilityReport(
            errors.Count == 0 ? CompatibilityState.CompatibleLegacy : CompatibilityState.Incompatible,
            hash,
            errors);
    }

    private static void Validate(List<string> errors, Type type, string name, Type returnType, params Type[] parameters)
    {
        MethodInfo method = AccessTools.Method(type, name);
        if (method == null)
        {
            errors.Add($"Missing required method {type.FullName}.{name}().");
            return;
        }
        if (method.ReturnType != returnType || !method.GetParameters().Select(p => p.ParameterType).SequenceEqual(parameters))
            errors.Add($"Unexpected signature for {type.FullName}.{name}().");
    }
}

internal static class CalculatorPatch
{
    internal readonly record struct Attempt(float Range, int Charge);

    internal static bool Prefix(ArtilleryComputer __instance, out Attempt __state)
    {
        float range = __instance.rangeDial == null ? __instance.lastInputRange : __instance.rangeDial.AccumulatedValue;
        float charge = __instance.powderChargeDial == null ? __instance.lastInputCharge : __instance.powderChargeDial.AccumulatedValue;
        __state = new Attempt(range, Mathf.RoundToInt(charge));
        bool handled = RealisticBallisticsMod.TryCalculate(__instance, __state.Range, __state.Charge);
        return !handled;
    }

    internal static void Postfix(ArtilleryComputer __instance, Attempt __state) =>
        RealisticBallisticsMod.ObserveCalculator(__instance, __state.Range, __state.Charge);
}

internal static class RangePatch
{
    internal static void Postfix(GunController __instance, float elevation, ref float __result) =>
        RealisticBallisticsMod.ReplaceRange(__instance, elevation, ref __result);
}

internal static class SpeedPatch
{
    internal static void Postfix(ref float __result) => RealisticBallisticsMod.ReplaceAdjustedSpeed(ref __result);
}

internal static class FirePatch
{
    internal static void Prefix(GunController __instance)
    {
        RealisticBallisticsMod.PrepareShot(__instance);
        RealisticBallisticsMod.ObserveLaunch(__instance);
    }
    internal static void Postfix() { }
}

internal static class ShellVisualPatch
{
    internal static void Prefix(ref Vector2 startPos, ref Vector2 targetPos, ref float travelDuration) =>
        RealisticBallisticsMod.AdjustVisual(ref startPos, ref targetPos, ref travelDuration);
}
