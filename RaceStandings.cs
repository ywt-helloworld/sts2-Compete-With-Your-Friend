using System.Text.Json;
using MegaCrit.Sts2.Core.Logging;
using MegaCrit.Sts2.Core.Map;
using MegaCrit.Sts2.Core.Multiplayer.Serialization;
using MegaCrit.Sts2.Core.Multiplayer.Transport;

namespace IndependentRun;

internal enum RacePlayerStatus
{
    Racing,
    Forfeited,
    Summited,
    Disconnected,
}

internal sealed record RacePosition(int Act, int Floor, int Hp, int MaxHp, int[][] Paths)
{
    internal bool IsValid() =>
        Act is >= 0 and < 8 && Floor is >= 0 and <= 512 && Hp >= 0 && MaxHp > 0 &&
        Paths != null && Paths.Length == Act + 1 &&
        Paths.All(path => path is { Length: <= 64 } && path.All(point => point is >= 0 and <= ushort.MaxValue));

    internal static int Pack(MapCoord point) => (point.row << 8) | point.col;
    internal static MapCoord Unpack(int point) => new(point & 255, point >> 8);
}

internal sealed record RaceEntry(ulong Id, RaceScore Score, RacePlayerStatus Status = RacePlayerStatus.Racing,
    RacePosition? Position = null);

internal sealed record RaceReport(RacePlayerStatus Status, RacePosition Position, RaceScore Score);

internal sealed record RaceBoard(RaceEntry[] Entries, ulong[] Winners, bool Dissolved);

internal sealed class RaceStandings(IEnumerable<ulong> players)
{
    private readonly Dictionary<ulong, RaceEntry> _entries =
        players.ToDictionary(id => id, id => new RaceEntry(id, RaceScore.Empty));
    private ulong[] _winners = [];
    private bool _dissolved;

    internal bool Apply(ulong sender, RaceReport report)
    {
        if (_dissolved || !_entries.TryGetValue(sender, out var entry) || entry.Status != RacePlayerStatus.Racing ||
            report.Status is not (RacePlayerStatus.Racing or RacePlayerStatus.Forfeited or RacePlayerStatus.Summited) ||
            report.Position?.IsValid() != true || report.Score?.IsValid() != true ||
            (report.Status != RacePlayerStatus.Summited && report.Score.Badges.Length > 0))
        {
            return false;
        }

        _entries[sender] = entry with
        {
            Position = report.Position,
            Score = report.Score,
            Status = report.Status,
        };
        ResolveWinner();
        return true;
    }

    internal bool Disconnect(ulong id)
    {
        if (!_entries.TryGetValue(id, out var entry) || entry.Status != RacePlayerStatus.Racing)
        {
            return false;
        }
        _entries[id] = entry with { Status = RacePlayerStatus.Disconnected };
        ResolveWinner();
        return true;
    }

    internal void Dissolve()
    {
        _dissolved = true;
        ResolveWinner();
    }

    internal RaceBoard Snapshot() => new(_entries.Values.ToArray(), _winners, _dissolved);

    private void ResolveWinner()
    {
        if (_winners.Length == 0 &&
            (_dissolved || _entries.Values.All(entry => entry.Status != RacePlayerStatus.Racing)))
        {
            int best = _entries.Values.Max(entry => entry.Score.Total);
            _winners = _entries.Values.Where(entry => entry.Score.Total == best).Select(entry => entry.Id).ToArray();
        }
    }
}

// The game discovers INetMessage implementations in enabled mod assemblies.
public struct RaceWireMessage : INetMessage
{
    private const int MaxPayloadLength = 8192;
    internal bool IsBoard { get; private set; }
    internal string Payload { get; private set; }

    internal RaceWireMessage(bool isBoard, string payload)
    {
        IsBoard = isBoard;
        Payload = payload;
    }

    public readonly bool ShouldBroadcast => false;
    public readonly NetTransferMode Mode => NetTransferMode.Reliable;
    public readonly LogLevel LogLevel => LogLevel.Debug;
    public readonly bool ShouldBuffer => false;

    public readonly void Serialize(PacketWriter writer)
    {
        writer.WriteBool(IsBoard);
        writer.WriteString(Payload);
    }

    public void Deserialize(PacketReader reader)
    {
        IsBoard = reader.ReadBool();
        string value = reader.ReadString();
        Payload = value.Length <= MaxPayloadLength ? value : "";
    }

    internal readonly T? Read<T>() where T : class
    {
        try
        {
            return string.IsNullOrEmpty(Payload) ? null : JsonSerializer.Deserialize<T>(Payload);
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
