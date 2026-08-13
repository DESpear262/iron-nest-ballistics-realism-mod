using Il2Cpp;
using MelonLoader;

namespace IronNest.RealisticBallistics.Mod;

internal readonly record struct LotSample(long LotId, double FractionalVelocityBias);
internal readonly record struct ChamberedLotSummary(int Count, double FractionalVelocityBias)
{
    internal static ChamberedLotSummary From(IReadOnlyList<LotSample> samples) => samples.Count == 0
        ? default : new(samples.Count, samples.Average(x => x.FractionalVelocityBias));
}

/// <summary>Mission-local shadow ledger; it never mutates stock inventory.</summary>
internal static class LotTracking
{
    private sealed class PowderBatch
    {
        internal int Remaining { get; }
        internal LotSample Sample { get; }
        internal PowderBatch(int remaining, LotSample sample) { Remaining = remaining; Sample = sample; }
    }
    private sealed class ShellLot
    {
        internal long Id { get; }
        internal double Bias { get; }
        internal double LastRequisitionTime { get; set; }
        internal ShellLot(long id, double bias, double lastRequisitionTime) { Id = id; Bias = bias; LastRequisitionTime = lastRequisitionTime; }
    }
    private static readonly object Sync = new();
    private static readonly Queue<PowderBatch> Powder = new();
    private static readonly Dictionary<nint, List<LotSample>> Trays = new();
    private static readonly Dictionary<nint, ChamberedLotSummary> ChamberedPowder = new();
    private static readonly Dictionary<string, ShellLot> CurrentShellLots = new(StringComparer.OrdinalIgnoreCase);
    private static readonly Dictionary<string, Queue<LotSample>> RequisitionedShells = new(StringComparer.OrdinalIgnoreCase);
    private static readonly Dictionary<nint, LotSample> ChamberedShell = new();
    private static long nextLotId;
    private static int missionSeed;
    [ThreadStatic] private static PowderChargeController selectingController;

    internal static void Reset(int seed)
    {
        lock (Sync) { Powder.Clear(); Trays.Clear(); ChamberedPowder.Clear(); CurrentShellLots.Clear(); RequisitionedShells.Clear(); ChamberedShell.Clear(); nextLotId = 0; missionSeed = seed; }
    }

    internal static void EnsureInitialPowder(int count)
    {
        lock (Sync) if (Powder.Count == 0 && count > 0) Powder.Enqueue(new(count, NewSample("powder-initial")));
    }

    internal static void Requisition(string cardId, double realtime)
    {
        lock (Sync)
        {
            if (string.Equals(cardId, "PowderCharges", StringComparison.OrdinalIgnoreCase))
            {
                Powder.Enqueue(new(20, NewSample("powder-requisition")));
                return;
            }
            string shell = NormalizeShellCard(cardId);
            if (shell == null) return;
            if (!CurrentShellLots.TryGetValue(shell, out ShellLot lot) || realtime - lot.LastRequisitionTime > 10.0)
            {
                LotSample sample = NewSample("shell-" + shell);
                lot = new(sample.LotId, sample.FractionalVelocityBias, realtime);
            }
            else lot.LastRequisitionTime = realtime;
            CurrentShellLots[shell] = lot;
            if (!RequisitionedShells.TryGetValue(shell, out Queue<LotSample> queue)) RequisitionedShells[shell] = queue = new();
            queue.Enqueue(new(lot.Id, lot.Bias));
        }
    }

    internal static void BeginSelection(PowderChargeController controller)
    {
        selectingController = controller;
        EnsureInitialPowder(PowderChargeInventory.Instance?.CurrentCharges ?? 0);
    }
    internal static void EndSelection() => selectingController = null;

    internal static void ChargeConsumed()
    {
        PowderChargeController controller = selectingController;
        if (controller == null) return;
        lock (Sync)
        {
            if (Powder.Count == 0) Powder.Enqueue(new(1, NewSample("powder-reconcile")));
            PowderBatch head = Powder.Dequeue();
            if (!Trays.TryGetValue(controller.GetHashCode(), out List<LotSample> tray)) Trays[controller.GetHashCode()] = tray = new();
            tray.Add(head.Sample);
            if (head.Remaining > 1) { var remainder = new PowderBatch(head.Remaining - 1, head.Sample); var rest = Powder.ToArray(); Powder.Clear(); Powder.Enqueue(remainder); foreach (var x in rest) Powder.Enqueue(x); }
        }
    }

    internal static void Ram(PowderChargeController controller)
    {
        if (controller?.reloadController?.gunController == null) return;
        lock (Sync)
        {
            nint trayKey = controller.GetHashCode(), gunKey = controller.reloadController.gunController.GetHashCode();
            if (!Trays.TryGetValue(trayKey, out List<LotSample> tray)) tray = new();
            ChamberedPowder[gunKey] = ChamberedLotSummary.From(tray);
            Trays.Remove(trayKey);
        }
    }

    internal static void ChamberShell(ArtilleryReloadController reload)
    {
        string id = ShellId(reload?.transferShell) ?? ShellId(reload?.chamberedShell);
        if (reload?.gunController == null || id == null) return;
        lock (Sync)
        {
            LotSample sample = RequisitionedShells.TryGetValue(id, out Queue<LotSample> queue) && queue.Count > 0
                ? queue.Dequeue() : NewSample("shell-initial-" + id);
            ChamberedShell[reload.gunController.GetHashCode()] = sample;
        }
    }

    internal static double PhysicalVelocityMultiplier(GunController gun)
    {
        if (gun == null) return 1;
        lock (Sync)
        {
            nint key = gun.GetHashCode();
            double powder = ChamberedPowder.TryGetValue(key, out ChamberedLotSummary p) ? p.FractionalVelocityBias : 0;
            double shell = ChamberedShell.TryGetValue(key, out LotSample s) ? s.FractionalVelocityBias : 0;
            return Math.Max(0.9, 1 + powder + shell);
        }
    }

    private static LotSample NewSample(string domain)
    {
        long id = ++nextLotId;
        ulong hash = 14695981039346656037UL;
        foreach (char c in $"{missionSeed}:{domain}:{id}") { hash ^= c; hash *= 1099511628211UL; }
        double unit = ((hash >> 11) * (1.0 / (1UL << 53))) * 2 - 1;
        return new(id, unit * 0.0015);
    }
    private static string NormalizeShellCard(string id)
    {
        if (string.IsNullOrWhiteSpace(id) || !id.EndsWith("Shell", StringComparison.OrdinalIgnoreCase)) return null;
        return id[..^5].Replace("SMOKE", "SMK", StringComparison.OrdinalIgnoreCase).ToUpperInvariant();
    }
    private static string ShellId(UnityEngine.GameObject obj) => obj?.GetComponent<ShellBlueprint>()?.shellDefinition?.ShellId?.ToUpperInvariant();
}

internal static class LotRequisitionPatch { internal static void Prefix(RequisitionSlot __instance, bool success) { if (success) LotTracking.Requisition(__instance?.CurrentCard?.CurrentDefinition?.ID, UnityEngine.Time.realtimeSinceStartup); } }
internal static class LotPowderSelectPatch
{
    internal static void Prefix(PowderChargeController __instance) => LotTracking.BeginSelection(__instance);
    internal static void Postfix() => LotTracking.EndSelection();
}
internal static class LotPowderUsePatch { internal static void Postfix(bool __result) { if (__result) LotTracking.ChargeConsumed(); } }
internal static class LotPowderRamPatch { internal static void Prefix(PowderChargeController __instance) => LotTracking.Ram(__instance); }
internal static class LotShellChamberPatch { internal static void Prefix(ArtilleryReloadController __instance) => LotTracking.ChamberShell(__instance); }
