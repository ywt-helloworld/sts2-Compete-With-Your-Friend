using HarmonyLib;
using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.Saves;
using MegaCrit.Sts2.Core.Saves.Managers;
using MegaCrit.Sts2.Core.Saves.Migrations;

namespace IndependentRun;

internal static class RaceSaveIsolation
{
    private static readonly AccessTools.FieldRef<SaveManager, ProgressSaveManager> ProgressManager =
        AccessTools.FieldRefAccess<SaveManager, ProgressSaveManager>("_progressSaveManager");
    private static readonly AccessTools.FieldRef<SaveManager, MigrationManager> Migrations =
        AccessTools.FieldRefAccess<SaveManager, MigrationManager>("_migrationManager");

    private sealed record ProgressScope(SaveManager Saves, ProgressSaveManager Original);

    private static ProgressScope? _scope;

    internal static bool IsActive => _scope != null;

    internal static void Begin()
    {
        if (IsActive || RunManager.Instance.IsInProgress)
        {
            throw new InvalidOperationException("A run is already active.");
        }

        var saves = SaveManager.Instance;
        // Combat can save directly through the progress manager. Give the race its own
        // manager and store so even a write that bypasses a Harmony guard stays isolated.
        var temporary = new ProgressSaveManager(saves.CurrentProfileId, new RaceProgressStore(), Migrations(saves))
        {
            Progress = new ProgressState { EnableFtues = false }
        };
        _scope = new ProgressScope(saves, ProgressManager(saves));
        ProgressManager(saves) = temporary;
    }

    internal static void ResetTemporaryProgress()
    {
        if (_scope is { } scope)
        {
            ProgressManager(scope.Saves).Progress = new ProgressState { EnableFtues = false };
        }
    }

    internal static void End()
    {
        if (_scope is { } scope)
        {
            ProgressManager(scope.Saves) = scope.Original;
            _scope = null;
        }
    }
}

internal sealed class RaceProgressStore : ISaveStore
{
    public string? ReadFile(string path) => null;
    public Task<string?> ReadFileAsync(string path) => Task.FromResult<string?>(null);
    public void WriteFile(string path, string data) { }
    public void WriteFile(string path, byte[] data) { }
    public Task WriteFileAsync(string path, string data) => Task.CompletedTask;
    public Task WriteFileAsync(string path, byte[] data) => Task.CompletedTask;
    public bool FileExists(string path) => false;
    public bool DirectoryExists(string path) => false;
    public void DeleteFile(string path) { }
    public void RenameFile(string oldPath, string newPath) { }
    public string[] GetFilesInDirectory(string path) => [];
    public string[] GetDirectoriesInDirectory(string path) => [];
    public void CreateDirectory(string path) { }
    public void DeleteDirectory(string path) { }
    public void DeleteTemporaryFiles(string path) { }
    public DateTimeOffset GetLastModifiedTime(string path) => DateTimeOffset.MinValue;
    public int GetFileSize(string path) => 0;
    public void SetLastModifiedTime(string path, DateTimeOffset time) { }
    public string GetFullPath(string path) => throw new NotSupportedException("Race progress has no disk path.");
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
