using IronNest.RealisticBallistics.Core;

static void Require(bool condition, string message)
{
    if (!condition) throw new InvalidOperationException(message);
}

Require(ShellKey.From(" he ") == new ShellKey("HE"), "Shell keys normalize case and whitespace.");
Require(ShellKey.From("PLCM") == new ShellKey("PCLM"), "Known shell alias is normalized.");
Require(ShellKey.From(null) == new ShellKey("UNKNOWN"), "Missing shell IDs remain explicit.");

var legacy = new LegacyBallistics();
Require(!legacy.ReplacesStockBehavior, "Legacy mode must never claim to replace stock behavior.");
var calc = new CalculatorRequest(1, DateTimeOffset.UnixEpoch, ShellKey.From("HCHE"), 6.67f, 2, 40.02f, false);
legacy.ObserveCalculator(calc);
var launch = new LaunchSnapshot(1, DateTimeOffset.UnixEpoch, "GunLeft", ShellKey.From("HE"), 2, 40.02f, 6.67f, 25.56f, 8.55f, 5.35f);
TaggedRound first = legacy.ObserveLaunch(launch);
Require(first.RoundId == 1, "Round IDs start at one.");
Require(first.CalculatorSequence == 1, "Launch correlates with the latest calculator request.");
Require(!first.CalculatorShellMatched, "Calculator/chamber shell mismatch is preserved.");

legacy.ObserveCalculator(calc with { Sequence = 2, SelectedShell = ShellKey.From("HE") });
TaggedRound second = legacy.ObserveLaunch(launch with { Sequence = 2 });
Require(second.RoundId == 2 && second.CalculatorShellMatched, "Matching shell identity is recorded.");
legacy.ResetSession();
TaggedRound afterReset = legacy.ObserveLaunch(launch with { Sequence = 3 });
Require(afterReset.CalculatorSequence is null, "Scene reset clears stale calculator correlation.");

var incompatible = new CompatibilityReport(CompatibilityState.Incompatible, "BAD", new[] { "hash mismatch" });
Require(!incompatible.CanPatch, "Incompatible reports must fail closed.");
var compatible = new CompatibilityReport(CompatibilityState.CompatibleLegacy, "OK", Array.Empty<string>());
Require(compatible.CanPatch, "Compatible reports enable an atomic patch transaction.");

int profileAssertions = ProfileCatalogTests.Run();
int fieldAssertions = FieldBallisticsTests.Run();
int difficulty3Assertions = Difficulty3Tests.Run();

static void Near(double actual, double expected, double tolerance, string message)
{
    if (Math.Abs(actual - expected) > tolerance)
        throw new InvalidOperationException($"{message} Expected {expected}, got {actual}.");
}

var earth = VacuumEnvironment.EarthStandard;
FlatGroundTrajectory thirty = VacuumBallistics.EvaluateFlatGroundLaunch(500.0, Math.PI / 6.0, earth);
Near(thirty.RangeMeters, 22077.504, 1.0, "30-degree range fixture.");
Near(thirty.TimeOfFlightSeconds, 50.9858, 0.01, "30-degree flight-time fixture.");
Near(thirty.MaximumOrdinateMeters, 3186.613, 1.0, "30-degree apex fixture.");
FlatGroundTrajectory fortyFive = VacuumBallistics.EvaluateFlatGroundLaunch(500.0, Math.PI / 4.0, earth);
Near(fortyFive.RangeMeters, 25492.905, 1.0, "45-degree range fixture.");
Near(fortyFive.TimeOfFlightSeconds, 72.1048, 0.01, "45-degree flight-time fixture.");
FlatGroundTrajectory sixty = VacuumBallistics.EvaluateFlatGroundLaunch(500.0, Math.PI / 3.0, earth);
Near(sixty.RangeMeters, thirty.RangeMeters, 1e-8, "Complementary elevations have equal range.");
Require(sixty.TimeOfFlightSeconds > thirty.TimeOfFlightSeconds, "High arc remains airborne longer.");

FlatGroundFiringSolution inverse = VacuumBallistics.SolveFlatGround(thirty.RangeMeters, 500.0, earth);
Require(inverse.IsReachable && inverse.HasDistinctArcs, "Sub-maximum range has two arcs.");
Near(inverse.LowArc.ElevationDegrees, 30.0, 1e-10, "Inverse low arc.");
Near(inverse.HighArc.ElevationDegrees, 60.0, 1e-10, "Inverse high arc.");
Near(inverse.LowArc.TimeOfFlightSeconds, thirty.TimeOfFlightSeconds, 1e-10, "Forward/inverse low timing.");
Near(inverse.HighArc.TimeOfFlightSeconds, sixty.TimeOfFlightSeconds, 1e-10, "Forward/inverse high timing.");

double maximumRange = 500.0 * 500.0 / earth.GravityMetersPerSecondSquared;
FlatGroundFiringSolution maximum = VacuumBallistics.SolveFlatGround(maximumRange, 500.0, earth);
Require(maximum.IsReachable && !maximum.HasDistinctArcs, "Maximum range has one coincident arc.");
Near(maximum.LowArc.ElevationDegrees, 45.0, 1e-10, "Maximum-range elevation.");
Require(VacuumBallistics.SolveFlatGround(maximumRange + 1.0, 500.0, earth).Status == FiringSolutionStatus.Unreachable, "Beyond maximum is unreachable.");
Require(VacuumBallistics.SolveFlatGround(0.0, 500.0, earth).Status == FiringSolutionStatus.InvalidInput, "Zero range is invalid.");
Require(VacuumBallistics.SolveFlatGround(1000.0, 0.0, earth).Status == FiringSolutionStatus.InvalidInput, "Zero speed is invalid.");
Require(VacuumBallistics.SolveFlatGround(1000.0, 500.0, new VacuumEnvironment(0.0)).Status == FiringSolutionStatus.InvalidInput, "Zero gravity is invalid.");
Require(VacuumBallistics.SolveFlatGround(double.NaN, 500.0, earth).Status == FiringSolutionStatus.InvalidInput, "Non-finite range is invalid.");
Require(VacuumBallistics.SolveFlatGround(1000.0, double.MaxValue, earth).Status == FiringSolutionStatus.InvalidInput, "Overflowing speed is invalid.");

TrajectoryPoint apex = VacuumBallistics.PositionAtTime(500.0, Math.PI / 6.0, thirty.TimeOfFlightSeconds / 2.0, earth);
Near(apex.HeightMeters, thirty.MaximumOrdinateMeters, 1e-10, "Forward primitive reaches apex.");
TrajectoryPoint impact = VacuumBallistics.PositionAtTime(500.0, Math.PI / 6.0, thirty.TimeOfFlightSeconds, earth);
Near(impact.HorizontalMeters, thirty.RangeMeters, 1e-10, "Forward primitive reaches impact range.");
Near(impact.HeightMeters, 0.0, 1e-10, "Impact returns to launch altitude.");
Require(VacuumBallistics.EvaluateFlatGroundLaunch(500.0, Math.PI / 6.0, new VacuumEnvironment(1.62)).RangeMeters > thirty.RangeMeters, "Configured lower gravity increases range.");

Console.WriteLine($"PASS: 11 legacy scaffold assertions + {profileAssertions} provisional profile assertions + 27 Difficulty 1 analytical assertions + {fieldAssertions} Difficulty 2 assertions + {difficulty3Assertions} Difficulty 3 assertions");
