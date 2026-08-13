using Il2Cpp;

namespace IronNest.RealisticBallistics.Mod;

internal static class CounterBatteryTiming
{
    internal const float Difficulty4Scale = 1.15f;
    internal static bool ShouldScale => BallisticsSettings.Current.Difficulty == BallisticsDifficulty.Difficulty4;
}

/// <summary>Scales the mission-provided stock duration; no mission-specific time is hard-coded.</summary>
internal static class CounterBatteryInitPatch
{
    internal static void Prefix(ref float InitalTime)
    {
        if (CounterBatteryTiming.ShouldScale) InitalTime *= CounterBatteryTiming.Difficulty4Scale;
    }
}

/// <summary>Scales each stock-computed interval after all stock curves, clamps and jitter have run.</summary>
internal static class CounterBatterySchedulePatch
{
    internal static void Postfix(CounterBatteryCinematicImpactSpawner __instance, float __0)
    {
        if (!CounterBatteryTiming.ShouldScale || __instance == null || !__instance._scheduled) return;
        float now = __0;
        float interval = __instance._nextSpawnTime - now;
        if (float.IsFinite(interval) && interval > 0)
            __instance._nextSpawnTime = now + interval * CounterBatteryTiming.Difficulty4Scale;
    }
}
