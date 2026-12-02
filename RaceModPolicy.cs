using HarmonyLib;
using MegaCrit.Sts2.Core.Entities.Multiplayer;
using MegaCrit.Sts2.Core.Modding;
using MegaCrit.Sts2.Core.Multiplayer;
using MegaCrit.Sts2.Core.Multiplayer.Game;
using MegaCrit.Sts2.Core.Multiplayer.Game.Lobby;

namespace IndependentRun;

internal static class RaceModPolicy
{
    internal const string ApprovalTag = "IndependentRun/allowed-mods-v1";
    private static readonly HashSet<string> Libraries = new(StringComparer.Ordinal)
    {
        "BaseLib",
        "BaseLibCompatibilityHelper",
        "STS2-RitsuLib",
    };

    internal static bool Allows(ModManifest manifest) =>
        manifest.id is { Length: > 0 } id &&
        (id == MainFile.ModId || Libraries.Contains(id) ||
            (manifest.hasPck && !manifest.hasDll && !manifest.affectsGameplay));

    internal static PeerVersionInfo CheckedVersion()
    {
        var blocked = ModManager.GetLoadedMods()
            .Select(mod => mod.manifest)
            .OfType<ModManifest>()
            .Where(manifest => !Allows(manifest))
            .Select(manifest => manifest.name ?? manifest.id ?? "(unknown)")
            .ToArray();
        if (blocked.Length > 0)
        {
            string mods = string.Join(MainFile.Text(", ", "、"), blocked);
            throw new RoomFlowException(MainFile.Text(
                $"Disable these mods and restart the game to race.\n{mods}",
                $"请关闭以下 Mod 并重启游戏后再参加竞速。\n{mods}"));
        }

        var version = PeerVersionInfo.LocalDefault();
        (version.otherMods ??= []).Add(ApprovalTag);
        return version;
    }
}

[HarmonyPatch(typeof(StartRunLobby), "HandleClientLobbyJoinRequestMessage")]
internal static class RaceAdmissionPatch
{
    private static bool Prefix(StartRunLobby __instance, ulong senderId)
    {
        if (RaceRules.Marker(__instance) == null || __instance.NetService is not INetHostGameService host ||
            host.GetVersionInfoForPeer(senderId)?.otherMods?.Contains(RaceModPolicy.ApprovalTag) == true)
        {
            return true;
        }
        host.DisconnectClient(senderId, NetError.ModMismatch, now: false, "Competition mod check was not completed.");
        return false;
    }
}
