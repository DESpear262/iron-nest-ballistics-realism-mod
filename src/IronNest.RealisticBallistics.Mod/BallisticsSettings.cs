using System.Text.Json;
using MelonLoader;
using MelonLoader.Utils;

namespace IronNest.RealisticBallistics.Mod;

public enum BallisticsDifficulty
{
    Legacy = 0,
    Difficulty1 = 1,
    Difficulty2 = 2,
    Difficulty3 = 3,
    Difficulty4 = 4,
    Difficulty5 = 5
}

public enum AdvancedMagnitudePreset
{
    ValidationAmplified = 0,
    ResearchProvisional = 1
}

/// <summary>Persistent user choices. Advanced-effect magnitudes live in code so saves remain forward compatible.</summary>
public sealed class BallisticsSettingsData
{
    public int SettingsVersion { get; set; } = 3;
    public BallisticsDifficulty Difficulty { get; set; } = BallisticsDifficulty.Difficulty4;
    public AdvancedMagnitudePreset MagnitudePreset { get; set; } = AdvancedMagnitudePreset.ResearchProvisional;
    public bool DeveloperMode { get; set; }
    public bool UseFixedScenarioSeed { get; set; }
    public int ScenarioSeed { get; set; } = 1729;
    public bool WindEnabled { get; set; } = true;
    public bool DispersionEnabled { get; set; } = true;
    public bool CoriolisEnabled { get; set; } = true;
    public bool SpinDriftEnabled { get; set; } = true;
    public bool MuzzleVelocityVariationEnabled { get; set; } = true;
    public bool AtmosphereVariationEnabled { get; set; } = true;
    public double LatitudeDegrees { get; set; } = 40.0;
    public double RegistrationRangeMeters { get; set; }
    public double RegistrationDeflectionMils { get; set; }
}

/// <summary>Named magnitude set consumed by Difficulty 3 truth/estimate generation.</summary>
public readonly record struct AdvancedEffectMagnitudes(
    double TruthCrosswindMps,
    double WindEstimateErrorMps,
    double MuzzleVelocityBiasFraction,
    double PropellantTemperatureOffsetC,
    double AirTemperatureOffsetC,
    double CoriolisScale,
    double SpinDriftScale)
{
    // Deliberately conspicuous on the map. This is a wiring-validation preset, not a realism claim.
    public static AdvancedEffectMagnitudes ValidationAmplified =>
        new(20.0, 4.0, 0.005, 6.0, 4.0, 1.0, 1.0);

    // Provisional tuning anchors. Replace from the planned research/calibration pass.
    public static AdvancedEffectMagnitudes ResearchProvisional =>
        new(8.0, 2.0, 0.0025, 3.0, 2.0, 1.0, 1.0);
}

public static class BallisticsSettings
{
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };
    private static string settingsPath = string.Empty;

    public static BallisticsSettingsData Current { get; private set; } = new();
    public static AdvancedEffectMagnitudes Magnitudes => Current.MagnitudePreset == AdvancedMagnitudePreset.ValidationAmplified
        ? AdvancedEffectMagnitudes.ValidationAmplified
        : AdvancedEffectMagnitudes.ResearchProvisional;

    public static string LastSolutionSummary { get; set; } = "No mod solution calculated this scene.";

    public static void Initialize()
    {
        settingsPath = Path.Combine(MelonEnvironment.UserDataDirectory, "IronNestRealisticBallistics.settings.json");
        Load();
    }

    public static void Load()
    {
        try
        {
            if (File.Exists(settingsPath))
            {
                string json = File.ReadAllText(settingsPath);
                Current = JsonSerializer.Deserialize<BallisticsSettingsData>(json, JsonOptions) ?? new();
                using JsonDocument document = JsonDocument.Parse(json);
                // Schema v1 used numeric value 3 for the old full D3. Preserve
                // that choice by migrating it to the new full D4.
                if (!document.RootElement.TryGetProperty(nameof(BallisticsSettingsData.SettingsVersion), out _) &&
                    Current.Difficulty == BallisticsDifficulty.Difficulty3)
                    Current.Difficulty = BallisticsDifficulty.Difficulty5;
                else if (document.RootElement.TryGetProperty(nameof(BallisticsSettingsData.SettingsVersion), out JsonElement version) &&
                    version.GetInt32() < 3 && Current.Difficulty == BallisticsDifficulty.Difficulty4)
                    Current.Difficulty = BallisticsDifficulty.Difficulty5;
            }
            Normalize();
        }
        catch (Exception ex)
        {
            Current = new BallisticsSettingsData();
            MelonLogger.Warning($"[RB] Settings load failed; defaults retained: {ex.Message}");
        }
    }

    public static void Save()
    {
        Normalize();
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(settingsPath)!);
            string temporaryPath = settingsPath + ".tmp";
            File.WriteAllText(temporaryPath, JsonSerializer.Serialize(Current, JsonOptions));
            File.Move(temporaryPath, settingsPath, true);
        }
        catch (Exception ex)
        {
            MelonLogger.Error($"[RB] Settings save failed: {ex.Message}");
        }
    }

    public static void Mutate(Action<BallisticsSettingsData> change)
    {
        change(Current);
        Save();
    }

    private static void Normalize()
    {
        if (!Enum.IsDefined(typeof(BallisticsDifficulty), Current.Difficulty)) Current.Difficulty = BallisticsDifficulty.Difficulty4;
        Current.SettingsVersion = 3;
        if (!Enum.IsDefined(typeof(AdvancedMagnitudePreset), Current.MagnitudePreset)) Current.MagnitudePreset = AdvancedMagnitudePreset.ResearchProvisional;
        if (!Current.DeveloperMode)
        {
            Current.MagnitudePreset = AdvancedMagnitudePreset.ResearchProvisional;
            Current.UseFixedScenarioSeed = false;
            Current.WindEnabled = Current.DispersionEnabled = Current.CoriolisEnabled = true;
            Current.SpinDriftEnabled = Current.MuzzleVelocityVariationEnabled = Current.AtmosphereVariationEnabled = true;
            Current.RegistrationRangeMeters = 0;
            Current.RegistrationDeflectionMils = 0;
        }
        Current.LatitudeDegrees = Math.Clamp(Current.LatitudeDegrees, -90.0, 90.0);
        Current.RegistrationRangeMeters = Math.Clamp(Current.RegistrationRangeMeters, -5000.0, 5000.0);
        Current.RegistrationDeflectionMils = Math.Clamp(Current.RegistrationDeflectionMils, -500.0, 500.0);
    }
}
