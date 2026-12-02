using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Entities.Multiplayer;
using MegaCrit.Sts2.Core.Helpers;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Multiplayer.Game.Lobby;
using MegaCrit.Sts2.Core.Nodes;
using MegaCrit.Sts2.Core.Nodes.Audio;
using MegaCrit.Sts2.Core.Nodes.Screens.CustomRun;
using MegaCrit.Sts2.Core.Runs;

namespace IndependentRun;

[HarmonyPatch(typeof(StartRunLobby))]
internal static class RaceReadyPatches
{
    [HarmonyPostfix]
    [HarmonyPatch(nameof(StartRunLobby.IsAboutToBeginGame))]
    private static void CheckPlayersAndSetup(StartRunLobby __instance, ref bool __result)
    {
        if (__result && RaceRules.Marker(__instance) is { } settings)
        {
            __result = __instance.Players.Count is >= RaceRules.MinimumPlayers and <= RaceRules.MaximumPlayers &&
                RaceRules.HasValidSetup(settings);
        }
    }

    [HarmonyPrefix]
    [HarmonyPatch("UpdatePreferredAscension")]
    private static bool SkipLobbyProgress(StartRunLobby __instance) => RaceRules.Marker(__instance) == null;

    [HarmonyPrefix]
    [HarmonyPatch("BeginRunForAllPlayers")]
    private static void FinalizeSettings(StartRunLobby __instance, ref string seed, ref List<ModifierModel> modifiers)
    {
        if (RaceRules.Marker(__instance) is { } settings)
        {
            if (__instance.Seed != null || NGame.Instance?.DebugSeedOverride != null)
            {
                seed = SeedHelper.GetRandomSeed(null, 12);
            }
            // The native start message carries the shared seed and the resolved hero.
            modifiers = [RaceRules.Seal(settings, seed)];
        }
    }
}

[HarmonyPatch(typeof(NCustomRunScreen), nameof(NCustomRunScreen.BeginRun))]
internal static class RaceStart
{
    private static readonly Action<NCustomRunScreen, bool, NetError> CleanUpLobby =
        AccessTools.MethodDelegate<Action<NCustomRunScreen, bool, NetError>>(
            AccessTools.Method(typeof(NCustomRunScreen), "CleanUpLobby"));

    private static bool Prefix(NCustomRunScreen __instance, string seed, IReadOnlyList<ModifierModel> modifiers)
    {
        if (RaceRules.Marker(__instance.Lobby) == null)
        {
            return true;
        }

        _ = TaskHelper.RunSafely(StartAsync(__instance, __instance.Lobby, seed,
            modifiers.OfType<IndependentRunMarker>().FirstOrDefault()));
        return false;
    }

    private static async Task StartAsync(NCustomRunScreen screen, StartRunLobby lobby, string seed, IndependentRunMarker? settings)
    {
        if (NGame.Instance is not { } game || RaceSaveIsolation.IsActive || RunManager.Instance.IsInProgress)
        {
            return;
        }

        var network = lobby.NetService;
        bool lobbyDetached = false;
        RacePresence? session = null;
        try
        {
            if (settings == null || lobby.Players.Count is < RaceRules.MinimumPlayers or > RaceRules.MaximumPlayers ||
                string.IsNullOrWhiteSpace(seed))
            {
                throw new InvalidOperationException("The competition start message is incomplete.");
            }

            var hero = RaceRules.ResolveHero(settings, lobby.LocalPlayer);
            var launch = new RaceLaunch(hero, seed, settings.Difficulty);
            session = RacePresence.Begin(game, lobby, launch);
            NAudioManager.Instance?.StopMusic();
            // Let the native lobby finish broadcasting and closing the room before detaching it.
            await Task.Yield();
            if (!GodotObject.IsInstanceValid(screen) || !ReferenceEquals(screen.Lobby, lobby))
            {
                return;
            }
            CleanUpLobby(screen, false, NetError.Quit);
            lobbyDetached = true;
            session.Attach();
            await game.Transition.FadeOut(0.8f, hero.CharacterSelectTransitionPath);

            RaceSaveIsolation.Begin();
            await launch.Start(game);
            await game.Transition.FadeIn(0.8f, hero.CharacterSelectTransitionPath);
            MainFile.Log.Info($"Started solo competition run with seed {seed}, hero {hero.Id.Entry}, difficulty {settings.Difficulty}.");
        }
        catch (Exception error)
        {
            MainFile.Log.Error(error.ToString());
            if (!lobbyDetached && GodotObject.IsInstanceValid(screen) && ReferenceEquals(screen.Lobby, lobby))
            {
                CleanUpLobby(screen, true, NetError.InternalError);
            }
            await game.ReturnToMainMenuWithInternalError(error);
        }
        finally
        {
            if (RaceSaveIsolation.IsActive && !RunManager.Instance.IsInProgress)
            {
                RaceSaveIsolation.End();
            }
            if (!RunManager.Instance.IsInProgress)
            {
                RacePresence.End();
                if (lobbyDetached && network.IsConnected)
                {
                    network.Disconnect(NetError.Quit);
                }
            }
        }
    }
}
