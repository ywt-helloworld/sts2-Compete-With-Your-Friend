using HarmonyLib;
using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.Saves;
using MegaCrit.Sts2.Core.Saves.Managers;

namespace IndependentRun;

internal static class RaceSaveIsolation
{
    private static ProgressState? _normalProgress;

    internal static bool IsActive => _normalProgress != null;

    internal static void Begin()
    {
        if (IsActive || RunManager.Instance.IsInProgress)
        {
            throw new InvalidOperationException("A run is already active.");
        }

        var saves = SaveManager.Instance;
        _normalProgress = saves.Progress;
        ResetTemporaryProgress();
    }

    internal static void ResetTemporaryProgress() =>
        SaveManager.Instance.Progress = new ProgressState { EnableFtues = false };

    internal static void End()
    {
        if (_normalProgress is { } original)
        {
            SaveManager.Instance.Progress = original;
            _normalProgress = null;
        }
    }
}

[HarmonyPatch(typeof(RunManager), nameof(RunManager.CleanUp))]
internal static class RaceProgressCleanupPatch
{
    private static void Postfix()
    {
        if (RaceSaveIsolation.IsActive && !RaceRoomRestart.IsRestarting &&
            RacePresence.Current?.IsRestartingAttempt != true && !RunManager.Instance.IsInProgress)
        {
            RaceRoomRestart.Clear();
            if (RacePresence.Current?.IsReviewing != true)
            {
                RacePresence.End();
            }
            RaceSaveIsolation.End();
        }
    }
}

[HarmonyPatch]
internal static class RaceSaveTaskGuards
{
    [HarmonyPrefix]
    [HarmonyPatch(typeof(SaveManager), nameof(SaveManager.SaveRun))]
    [HarmonyPatch(new[] { typeof(AbstractRoom), typeof(bool) })]
    private static bool BeforeRunSave(AbstractRoom? preFinishedRoom, ref Task __result)
    {
        if (!RaceSaveIsolation.IsActive)
        {
            return true;
        }
        RaceRoomRestart.TryCapture(preFinishedRoom);
        __result = Task.CompletedTask;
        return false;
    }

    [HarmonyPrefix]
    [HarmonyPatch(typeof(RunSaveManager), nameof(RunSaveManager.SaveRun))]
    [HarmonyPatch(new[] { typeof(SerializableRun), typeof(bool) })]
    private static bool BeforeSerializedRunSave(bool isMultiplayer, ref Task __result)
    {
        if (!RaceSaveIsolation.IsActive || isMultiplayer)
        {
            return true;
        }
        __result = Task.CompletedTask;
        return false;
    }
}

[HarmonyPatch]
internal static class RaceSaveWriteGuards
{
    private static IEnumerable<System.Reflection.MethodBase> TargetMethods()
    {
        yield return AccessTools.Method(typeof(RunSaveManager), nameof(RunSaveManager.DeleteCurrentRun));
        yield return AccessTools.Method(typeof(ProgressSaveManager), nameof(ProgressSaveManager.SaveProgress));
        yield return AccessTools.Method(typeof(SaveManager), nameof(SaveManager.SaveRunHistory));
        yield return AccessTools.Method(typeof(RunManager), nameof(RunManager.WriteReplay));
    }

    private static bool Prefix() => !RaceSaveIsolation.IsActive;
}

[HarmonyPatch(typeof(RunManager), "InitializeShared")]
internal static class RaceShouldSavePatch
{
    private static void Prefix(ref bool shouldSave)
    {
        if (RaceSaveIsolation.IsActive)
        {
            shouldSave = false;
        }
    }
}
