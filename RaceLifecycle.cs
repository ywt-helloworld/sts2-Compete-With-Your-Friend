using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Helpers;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Nodes;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.Unlocks;

namespace IndependentRun;

internal sealed record RaceLaunch(CharacterModel Hero, string Seed, int Difficulty)
{
    internal Task<RunState> Start(NGame game)
    {
        var player = Player.CreateForNewRun(Hero, UnlockState.all, RaceRules.SoloPlayerId);
        return game.StartNewSingleplayerRun(player, shouldSave: false, RaceRules.CreateActs(Seed),
            Array.Empty<ModifierModel>(), Seed, GameMode.Standard, isCustomGame: true, Difficulty);
    }
}

internal sealed partial class RacePresence
{
    internal void Forfeit()
    {
        if (CanForfeit)
        {
            ConcludeLocal(RacePlayerStatus.Forfeited);
        }
    }

    internal void Dissolve()
    {
        if (_standings == null || _board.Dissolved)
        {
            return;
        }
        if (_localStatus == RacePlayerStatus.Racing)
        {
            PublishLocal(RacePlayerStatus.Racing);
        }
        _standings.Dissolve();
        UpdateBoard();
        Broadcast();
    }

    internal void OnRunEnded(bool isVictory)
    {
        if (IsReviewing || IsRestartingAttempt || _board.Dissolved || _localStatus != RacePlayerStatus.Racing)
        {
            return;
        }
        if (isVictory)
        {
            Scoring.AwardBadges(RunManager.Instance, RaceRules.SoloPlayerId);
            ConcludeLocal(RacePlayerStatus.Summited);
        }
        else
        {
            _ = TaskHelper.RunSafely(RestartAttemptAsync());
        }
    }

    private void ConcludeLocal(RacePlayerStatus status)
    {
        _localStatus = status;
        PublishLocal(status);
        if (IsHost)
        {
            Broadcast();
        }
        _ = TaskHelper.RunSafely(ReviewAsync());
    }

    private async Task RestartAttemptAsync()
    {
        IsRestartingAttempt = true;
        try
        {
            // Let the native kill and combat teardown finish before replacing the local run.
            await Task.Yield();
            await _game.Transition.FadeOut(0.45f);
            if (_board.Dissolved)
            {
                return;
            }

            RunManager.Instance.CleanUp(graceful: false);
            RaceRoomRestart.Clear();
            RaceSaveIsolation.ResetTemporaryProgress();
            _paths.Clear();
            Scoring.Reset();
            _cardAttempt++;
            _firstCombatOfAttempt = true;
            await _launch.Start(_game);
            await _game.Transition.FadeIn(0.45f);
        }
        catch (Exception error)
        {
            MainFile.Log.Error(error.ToString());
            IsRestartingAttempt = false;
            End();
            await _game.ReturnToMainMenuWithInternalError(error);
        }
        finally
        {
            IsRestartingAttempt = false;
        }
    }

    private async Task ReviewAsync()
    {
        if (IsReviewing)
        {
            return;
        }
        IsReviewing = true;
        try
        {
            await Task.Yield();
            await _game.ReturnToMainMenu();
            _view = new RaceResultsView(_game, this);
        }
        catch (Exception error)
        {
            MainFile.Log.Error(error.ToString());
            End();
            await _game.ReturnToMainMenuWithInternalError(error);
        }
    }

    internal string WinnerText()
    {
        string names = string.Join(MainFile.Text(", ", "、"), _board.Winners.Select(id => PlayerName(id)));
        return _board.Winners.Length > 1
            ? MainFile.Text($"Joint winners: {names}", $"并列获胜 · {names}")
            : MainFile.Text($"Winner · {names}", $"获胜 · {names}");
    }
}

[HarmonyPatch(typeof(RunManager), nameof(RunManager.OnEnded))]
internal static class RaceOnRunEndedPatch
{
    private static void Prefix(RunManager __instance, out RacePresence? __state) =>
        __state = RaceSaveIsolation.IsActive && !__instance.HasRunEnded ? RacePresence.Current : null;

    private static void Postfix(bool isVictory, RacePresence? __state) => __state?.OnRunEnded(isVictory);
}

[HarmonyPatch(typeof(NRun), nameof(NRun.ShowGameOverScreen))]
internal static class RaceGameOverPatch
{
    private static bool Prefix() => !(RaceSaveIsolation.IsActive && RacePresence.Current != null);
}
