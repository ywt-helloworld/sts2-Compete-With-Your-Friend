using System.Text.Json.Serialization;
using HarmonyLib;
using MegaCrit.Sts2.Core.Hooks;
using MegaCrit.Sts2.Core.Map;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.Runs;

namespace IndependentRun;

internal sealed record RaceScore(int RoomPoints, int Restarts, string[] Badges)
{
    internal const int BadgePoints = 10;
    internal const int RestartCost = 2;
    internal static readonly RaceScore Empty = new(0, 0, []);

    [JsonIgnore] public int Total => RoomPoints + Badges.Length * BadgePoints - Restarts * RestartCost;

    internal bool IsValid() =>
        RoomPoints is >= 0 and <= 1_000_000 &&
        Restarts is >= 0 and <= 1_000_000 &&
        Badges is { Length: <= 64 } &&
        Badges.All(id => id is { Length: > 0 and <= 64 }) &&
        Badges.Distinct(StringComparer.Ordinal).Count() == Badges.Length;
}

internal sealed class RaceScoring
{
    private sealed class RoomScore
    {
        internal int Points;
        internal bool WonQuestionFight;
        internal readonly HashSet<(int? Id, ModelId? Encounter)> Victories = [];
    }

    private readonly Dictionary<(int Act, MapCoord Coord), RoomScore> _rooms = [];
    private string[] _badges = [];
    private int _restarts;

    internal RaceScore Snapshot() => new(_rooms.Values.Sum(room => room.Points), _restarts, _badges);

    internal void EnterRoom(IRunState run)
    {
        if (run.CurrentMapPoint is { PointType: MapPointType.Unknown, coord: var coord })
        {
            _rooms.TryAdd((run.CurrentActIndex, coord), new RoomScore { Points = 10 });
        }
    }

    internal void Win(IRunState run, CombatRoom room)
    {
        if (run.CurrentMapPoint is not { } point ||
            room.RoomType is not (RoomType.Monster or RoomType.Elite or RoomType.Boss))
        {
            return;
        }

        EnterRoom(run);
        var key = (run.CurrentActIndex, point.coord);
        if (!_rooms.TryGetValue(key, out var score))
        {
            _rooms.Add(key, score = new RoomScore());
        }
        int enemies = room.RoomType == RoomType.Monster ? room.Encounter.MonstersWithSlots.Count : 0;
        if (score.Victories.Add((room.Id, room.ModelId)))
        {
            AwardCombat(score, point.PointType == MapPointType.Unknown, room.RoomType, enemies);
        }
    }

    private static void AwardCombat(RoomScore score, bool question, RoomType room, int enemies)
    {
        score.Points += room switch
        {
            RoomType.Monster => enemies * 20,
            RoomType.Elite => 50,
            RoomType.Boss => 250,
            _ => 0,
        };
        if (question && room == RoomType.Monster && !score.WonQuestionFight)
        {
            score.Points += 15;
            score.WonQuestionFight = true;
        }
    }

    internal void RestartRoom(int act, MapCoord coord)
    {
        // The SL restores the checkpoint from before the room. Remove only that room's awards.
        _rooms.Remove((act, coord));
        _restarts++;
    }

    internal void Reset()
    {
        _rooms.Clear();
        _restarts = 0;
        _badges = [];
    }

    internal void AwardBadges(RunManager run, ulong localPlayerId)
    {
        _badges = ScoreUtility.GetBadges(run.ToSave(null), localPlayerId, won: true)
            .Select(badge => badge.Id).Distinct(StringComparer.Ordinal).ToArray();
    }
}

[HarmonyPatch(typeof(Hook), nameof(Hook.AfterCombatVictory))]
internal static class RaceScoreVictoryPatch
{
    private static void Postfix(IRunState runState, CombatRoom room, ref Task __result)
    {
        if (RaceSaveIsolation.IsActive && RacePresence.Current is { } session)
        {
            __result = ScoreAfterVictory(__result, session, runState, room);
        }
    }

    private static async Task ScoreAfterVictory(Task original, RacePresence session, IRunState run, CombatRoom room)
    {
        await original;
        if (ReferenceEquals(RacePresence.Current, session) && session.TracksScore)
        {
            session.Scoring.Win(run, room);
        }
    }
}
