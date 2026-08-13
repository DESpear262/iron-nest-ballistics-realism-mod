using UnityEngine;
using UnityEngine.InputSystem;

namespace IronNest.RealisticBallistics.Mod;

/// <summary>
/// Closed-by-default absolute-layout panel. Iron Nest supplies only one IMGUI pass, so interaction is read
/// directly from the new Input System instead of relying on IMGUI control IDs.
/// </summary>
public sealed class SettingsPanel
{
    private const float PlayerContentHeight = 330;
    private const float DeveloperContentHeight = 850;
    private bool visible;
    private float scrollOffset;
    private static int consumedClickFrame = -1;

    public bool Visible => visible;

    public void OnUpdate()
    {
        Keyboard keyboard = Keyboard.current;
        if (keyboard != null && keyboard.f8Key.wasPressedThisFrame) visible = !visible;
        if (!visible || Mouse.current == null) return;

        Rect panel = PanelRect();
        Vector2 mouse = GuiMousePosition();
        if (!panel.Contains(mouse)) return;
        float wheel = Mouse.current.scroll.ReadValue().y;
        if (Math.Abs(wheel) > 0.01f)
            scrollOffset = Mathf.Clamp(scrollOffset - Mathf.Sign(wheel) * 42f, 0, MaximumScroll(panel));
    }

    public void OnGui()
    {
        if (!visible) return;
        Rect panel = PanelRect();
        scrollOffset = Mathf.Clamp(scrollOffset, 0, MaximumScroll(panel));
        GUI.Box(panel, "Iron Nest Realistic Ballistics (F8)");

        Rect viewport = new(panel.x + 10, panel.y + 26, panel.width - 20, panel.height - 38);
        GUI.BeginGroup(viewport);
        float x = 2, y = 2 - scrollOffset, w = viewport.width - 4;
        BallisticsSettingsData s = BallisticsSettings.Current;

        Label(x, ref y, w, $"Difficulty: {s.Difficulty}");
        float buttonWidth = (w - 20) / 6;
        if (Button(new Rect(x, y, buttonWidth, 24), "Legacy", viewport)) SetDifficulty(BallisticsDifficulty.Legacy);
        if (Button(new Rect(x + buttonWidth + 4, y, buttonWidth, 24), "D1", viewport)) SetDifficulty(BallisticsDifficulty.Difficulty1);
        if (Button(new Rect(x + (buttonWidth + 4) * 2, y, buttonWidth, 24), "D2", viewport)) SetDifficulty(BallisticsDifficulty.Difficulty2);
        if (Button(new Rect(x + (buttonWidth + 4) * 3, y, buttonWidth, 24), "D3", viewport)) SetDifficulty(BallisticsDifficulty.Difficulty3);
        if (Button(new Rect(x + (buttonWidth + 4) * 4, y, buttonWidth, 24), "D4", viewport)) SetDifficulty(BallisticsDifficulty.Difficulty4);
        if (Button(new Rect(x + (buttonWidth + 4) * 5, y, buttonWidth, 24), "D5", viewport)) SetDifficulty(BallisticsDifficulty.Difficulty5);
        y += 32;

        GUI.Label(new Rect(x, y, w, 62), DifficultyDescription(s.Difficulty));
        y += 66;

        if (!s.DeveloperMode)
        {
            GUI.Label(new Rect(x, y, w, 72), "D3-D5 use full physics. D3 removes systematic bias; D4 adds player bias with 15% slower counterbattery; D5 restores stock enemy timing.\nAdvanced diagnostic controls are disabled in the configuration file.");
            y += 78;
            GUI.Label(new Rect(x, y, w, 70), BallisticsSettings.LastSolutionSummary);
            GUI.EndGroup();
            return;
        }

        Label(x, ref y, w, $"DEVELOPER CONTROLS — D4/D5 magnitudes: {s.MagnitudePreset}");
        if (Button(new Rect(x, y, (w - 4) / 2, 24), "Amplified validation", viewport)) SetPreset(AdvancedMagnitudePreset.ValidationAmplified);
        if (Button(new Rect(x + (w + 4) / 2, y, (w - 4) / 2, 24), "Research provisional", viewport)) SetPreset(AdvancedMagnitudePreset.ResearchProvisional);
        y += 34;

        Toggle(x, ref y, w, "Wind", s.WindEnabled, value => s.WindEnabled = value, viewport);
        Toggle(x, ref y, w, "Dispersion", s.DispersionEnabled, value => s.DispersionEnabled = value, viewport);
        Toggle(x, ref y, w, "Coriolis (default ON)", s.CoriolisEnabled, value => s.CoriolisEnabled = value, viewport);
        Toggle(x, ref y, w, "Right-hand-rifling spin drift", s.SpinDriftEnabled, value => s.SpinDriftEnabled = value, viewport);
        Toggle(x, ref y, w, "Muzzle-velocity variation", s.MuzzleVelocityVariationEnabled, value => s.MuzzleVelocityVariationEnabled = value, viewport);
        Toggle(x, ref y, w, "Atmosphere / temperature variation", s.AtmosphereVariationEnabled, value => s.AtmosphereVariationEnabled = value, viewport);

        Toggle(x, ref y, w, "Use fixed scenario seed", s.UseFixedScenarioSeed, value => s.UseFixedScenarioSeed = value, viewport);
        if (s.UseFixedScenarioSeed)
            Stepper(x, ref y, w, "Scenario seed", s.ScenarioSeed, 1, value => s.ScenarioSeed = (int)value, "0", viewport: viewport);
        Stepper(x, ref y, w, "Latitude", s.LatitudeDegrees, 1, value => s.LatitudeDegrees = value, "F0", " deg N", viewport);
        Stepper(x, ref y, w, "Registration range", s.RegistrationRangeMeters, 25, value => s.RegistrationRangeMeters = value, "F0", " m", viewport);
        Stepper(x, ref y, w, "Registration deflection", s.RegistrationDeflectionMils, 0.1, value => s.RegistrationDeflectionMils = value, "F1", " mil", viewport);

        AdvancedEffectMagnitudes m = BallisticsSettings.Magnitudes;
        y += 6;
        GUI.Label(new Rect(x, y, w, 44), $"Preset reference: crosswind {m.TruthCrosswindMps:F1} m/s, wind error {m.WindEstimateErrorMps:F1} m/s,\nMV bias {m.MuzzleVelocityBiasFraction:P1}, Coriolis x{m.CoriolisScale:F0}, spin x{m.SpinDriftScale:F0}");
        y += 48;
        GUI.Label(new Rect(x, y, w, 76), "Conventions: 0 deg = North; bearing increases clockwise; latitude defaults to 40 deg N.\nChanges save immediately. Scenario truth refreshes on the next scene/mission load.");
        y += 80;
        GUI.Label(new Rect(x, y, w, 100), BallisticsSettings.LastSolutionSummary);
        GUI.EndGroup();

        if (MaximumScroll(panel) > 0)
            GUI.Label(new Rect(panel.x + panel.width - 150, panel.y + panel.height - 24, 138, 20), $"Scroll {scrollOffset:F0}/{MaximumScroll(panel):F0}");
    }

    private static Rect PanelRect()
    {
        float width = Mathf.Min(520, Mathf.Max(300, Screen.width - 24));
        float height = Mathf.Min(620, Mathf.Max(260, Screen.height - 24));
        return new Rect(12, 12, width, height);
    }

    private static float MaximumScroll(Rect panel) => Mathf.Max(0,
        (BallisticsSettings.Current.DeveloperMode ? DeveloperContentHeight : PlayerContentHeight) - (panel.height - 38));

    private static string DifficultyDescription(BallisticsDifficulty difficulty) => difficulty switch
    {
        BallisticsDifficulty.Legacy => "Legacy — stock game ballistics and its single firing solution.",
        BallisticsDifficulty.Difficulty1 => "D1: Newtonian — vacuum gravity, shell/charge velocities, and low/high arcs.",
        BallisticsDifficulty.Difficulty2 => "D2: Field — adds aerodynamic drag, atmosphere, wind, and shot dispersion; the calculator knows the conditions.",
        BallisticsDifficulty.Difficulty3 => "D3: Assisted Fire Control — full physics, Coriolis, spin drift, and corrected firing bearings; the computer knows the true conditions and weapon state, so systematic bias is zero.",
        BallisticsDifficulty.Difficulty4 => "D4: Maximum Realism — imperfect estimates, per-barrel and requisition-lot bias, with all stock counterbattery durations and event intervals extended 15% for enemy adjustment.",
        BallisticsDifficulty.Difficulty5 => "D5: Maximum Difficulty — D4 player-side modeling with unmodified stock counterbattery timing, representing presighted enemy artillery.",
        _ => string.Empty
    };
    private static Vector2 GuiMousePosition()
    {
        Vector2 p = Mouse.current?.position.ReadValue() ?? Vector2.zero;
        return new Vector2(p.x, Screen.height - p.y);
    }

    private static bool Button(Rect rect, string text, Rect viewport)
    {
        GUI.Button(rect, text);
        if (Mouse.current == null || !Mouse.current.leftButton.wasPressedThisFrame) return false;
        Rect screenRect = new(viewport.x + rect.x, viewport.y + rect.y, rect.width, rect.height);
        bool hit = viewport.Contains(GuiMousePosition()) && screenRect.Contains(GuiMousePosition());
        if (!hit || consumedClickFrame == Time.frameCount) return false;
        // MelonLoader may invoke OnGUI more than once while the new Input System's
        // wasPressedThisFrame remains true. Consume one hit for the entire frame.
        consumedClickFrame = Time.frameCount;
        return true;
    }

    private static void Label(float x, ref float y, float width, string text)
    {
        GUI.Label(new Rect(x, y, width, 24), text);
        y += 26;
    }

    private static void Toggle(float x, ref float y, float width, string label, bool value, Action<bool> set, Rect viewport)
    {
        Rect rect = new(x, y, width, 24);
        if (Button(rect, $"{(value ? "ON " : "OFF")}  {label}", viewport))
            BallisticsSettings.Mutate(s => set(!value));
        y += 27;
    }

    private static void Stepper(float x, ref float y, float width, string label, double value, double increment,
        Action<double> set, string format, string suffix = "", Rect viewport = default)
    {
        GUI.Label(new Rect(x, y, width - 150, 24), $"{label}: {value.ToString(format)}{suffix}");
        if (Button(new Rect(x + width - 146, y, 70, 24), $"-{increment:g}", viewport))
            BallisticsSettings.Mutate(s => set(value - increment));
        if (Button(new Rect(x + width - 72, y, 70, 24), $"+{increment:g}", viewport))
            BallisticsSettings.Mutate(s => set(value + increment));
        y += 28;
    }

    private static void SetDifficulty(BallisticsDifficulty difficulty) =>
        BallisticsSettings.Mutate(s => s.Difficulty = difficulty);
    private static void SetPreset(AdvancedMagnitudePreset preset) =>
        BallisticsSettings.Mutate(s => s.MagnitudePreset = preset);
}
