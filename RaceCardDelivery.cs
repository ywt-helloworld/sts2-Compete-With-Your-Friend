using System.Text.Json;
using HarmonyLib;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Hooks;
using MegaCrit.Sts2.Core.Logging;
using MegaCrit.Sts2.Core.Map;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Multiplayer.Serialization;
using MegaCrit.Sts2.Core.Multiplayer.Transport;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.Saves;
using MegaCrit.Sts2.Core.Saves.Runs;

namespace IndependentRun;

internal sealed partial class RacePresence
{
    private readonly record struct CardRoom(int Attempt, int Act, MapCoord? Coord, int Floor);
    private readonly record struct CardFight(CardRoom? Room, ModelId? Encounter);
    private sealed record IncomingCard(SerializableCard Card, CardRoom? RoomAtReceipt);

    private readonly List<IncomingCard> _incomingCards = [];
    private readonly List<SerializableCard> _outgoingCards = [];
    private SerializableCard[] _cardsForCombat = [];
    private ICombatState? _cardCombat;
    private CardFight? _cardFight;
    private int _cardAttempt;
    private bool _firstCombatOfAttempt = true;
    private bool _drawJoyThisCombat;
    private bool _openingPrepared;
    private bool _victoryCommitted;

    private bool IsRacing(ulong id) =>
        !_board.Dissolved && _board.Entries.Any(entry => entry.Id == id && entry.Status == RacePlayerStatus.Racing);

    internal bool HasCardRecipients => ReferenceEquals(Current, this) && RaceSaveIsolation.IsActive &&
        _network.IsConnected && !_board.Dissolved && _localStatus == RacePlayerStatus.Racing &&
        _board.Entries.Any(entry => entry.Id != _localId && entry.Status == RacePlayerStatus.Racing);

    internal void StageCard(ICombatState combat, SerializableCard card)
    {
        if (HasCardRecipients && !_victoryCommitted && ReferenceEquals(combat, _cardCombat))
        {
            _outgoingCards.Add(card);
        }
    }

    internal async Task CommitCardsOnVictory(Task original, ICombatState combat)
    {
        await original;
        if (!ReferenceEquals(Current, this) || !ReferenceEquals(combat, _cardCombat) || _victoryCommitted)
        {
            return;
        }

        _victoryCommitted = true;
        if (HasCardRecipients)
        {
            foreach (var card in _outgoingCards)
            {
                SendWonCard(card);
            }
        }
        _outgoingCards.Clear();
    }

    private void SendWonCard(SerializableCard card)
    {
        string payload = JsonSerializer.Serialize(card, JsonSerializationUtility.GetTypeInfo<SerializableCard>());
        if (payload.Length > RaceCardMessage.MaxPayloadLength)
        {
            MainFile.Log.Warn($"Competition card data exceeds the limit: {card.Id}.");
            return;
        }

        var message = new RaceCardMessage(payload);
        if (IsHost)
        {
            ForwardCard(message, card, _localId);
        }
        else
        {
            _network.SendMessage(message, _hostId);
        }
    }

    private void OnCardMessage(RaceCardMessage message, ulong sender)
    {
        if (IsHost ? sender == _localId || !IsRacing(sender) : sender != _hostId || !IsRacing(_localId))
        {
            return;
        }

        var card = message.Read();
        if (card?.Id is not { } id || ModelDb.GetByIdOrNull<CardModel>(id) is not { } model ||
            card.CurrentUpgradeLevel < 0 || card.CurrentUpgradeLevel > model.MaxUpgradeLevel)
        {
            return;
        }

        if (IsHost)
        {
            ForwardCard(message, card, sender);
        }
        else
        {
            QueueWonCard(card);
        }
    }

    private void ForwardCard(RaceCardMessage message, SerializableCard card, ulong sender)
    {
        if (_board.Dissolved)
        {
            return;
        }
        foreach (var entry in _board.Entries)
        {
            if (entry.Id == sender || entry.Status != RacePlayerStatus.Racing)
            {
                continue;
            }
            if (entry.Id == _localId)
            {
                QueueWonCard(card);
            }
            else
            {
                _network.SendMessage(message, entry.Id);
            }
        }
    }

    private CardRoom? CurrentCardRoom() => RunManager.Instance.DebugOnlyGetState() is { } run
        ? new CardRoom(_cardAttempt, run.CurrentActIndex, run.CurrentMapCoord, run.TotalFloor)
        : _cardFight?.Room;

    private void QueueWonCard(SerializableCard card) =>
        _incomingCards.Add(new IncomingCard(card, CurrentCardRoom()));

    internal void PrepareCardDelivery(CombatState combat)
    {
        _cardCombat = combat;
        _openingPrepared = false;
        _outgoingCards.Clear();

        var fight = new CardFight(CurrentCardRoom(), combat.Encounter?.Id);
        if (fight == _cardFight && (fight.Room?.Coord != null || RaceRoomRestart.IsRestarting))
        {
            // An SL of this fight reuses the old opening hand. Only a first victory can send its cards.
            return;
        }

        _cardFight = fight;
        _victoryCommitted = false;
        _cardsForCombat = _incomingCards
            .Where(delivery => delivery.RoomAtReceipt == null || delivery.RoomAtReceipt != fight.Room)
            .Select(delivery => delivery.Card).ToArray();
        _incomingCards.RemoveAll(delivery => delivery.RoomAtReceipt == null || delivery.RoomAtReceipt != fight.Room);
        _drawJoyThisCombat = _firstCombatOfAttempt;
        _firstCombatOfAttempt = false;
    }

    internal async Task FillOpeningHand(Task original, ICombatState combat, Player player)
    {
        await original;
        if (!ReferenceEquals(Current, this) || _board.Dissolved || _openingPrepared ||
            player.PlayerCombatState is not { TurnNumber: 1 } playerCombat)
        {
            return;
        }

        _openingPrepared = true;
        if (_cardsForCombat.Length + playerCombat.Hand.Cards.Count >= CardPile.MaxCardsInHand &&
            OpeningJoy(playerCombat) is { } joy)
        {
            await CardPileCmd.Add(joy, PileType.Hand);
        }

        foreach (var saved in _cardsForCombat)
        {
            CardModel card;
            try
            {
                card = CardModel.FromSerializable(saved);
            }
            catch (Exception error)
            {
                MainFile.Log.Warn($"Could not restore competition card {saved.Id}: {error.Message}");
                continue;
            }
            combat.AddCard(card, player);
            await CardPileCmd.AddGeneratedCardToCombat(card, PileType.Hand, player);
        }
    }

    internal void PrioritizeStartingJoy(Player player)
    {
        if (player.PlayerCombatState is { TurnNumber: 1 } combat && OpeningJoy(combat) is { } joy)
        {
            combat.DrawPile.MoveToTopInternal(joy);
        }
    }

    private CardModel? OpeningJoy(PlayerCombatState combat) =>
        _drawJoyThisCombat ? combat.DrawPile.Cards.FirstOrDefault(card => card is AscendersJoy) : null;
}

[HarmonyPatch(typeof(CombatManager), nameof(CombatManager.SetUpCombat))]
internal static class RacePrepareCardDeliveryPatch
{
    private static void Postfix(CombatState state)
    {
        if (RaceSaveIsolation.IsActive)
        {
            RacePresence.Current?.PrepareCardDelivery(state);
        }
    }
}

[HarmonyPatch(typeof(Hook), nameof(Hook.AfterCombatVictory))]
internal static class RaceCardVictoryPatch
{
    private static void Postfix(ICombatState combatState, ref Task __result)
    {
        if (RaceSaveIsolation.IsActive && RacePresence.Current is { } race)
        {
            __result = race.CommitCardsOnVictory(__result, combatState);
        }
    }
}

[HarmonyPatch(typeof(Hook), nameof(Hook.BeforeHandDraw))]
internal static class RaceOpeningHandPatch
{
    private static void Postfix(ICombatState combatState, Player player, ref Task __result)
    {
        if (RaceSaveIsolation.IsActive && RacePresence.Current is { } race &&
            player.PlayerCombatState?.TurnNumber == 1)
        {
            __result = race.FillOpeningHand(__result, combatState, player);
        }
    }
}

[HarmonyPatch(typeof(CardPileCmd), nameof(CardPileCmd.Draw),
    [typeof(PlayerChoiceContext), typeof(decimal), typeof(Player), typeof(bool)])]
internal static class RaceStartingJoyDrawPatch
{
    private static void Prefix(Player player, bool fromHandDraw)
    {
        if (fromHandDraw && RaceSaveIsolation.IsActive)
        {
            RacePresence.Current?.PrioritizeStartingJoy(player);
        }
    }
}

public struct RaceCardMessage : INetMessage
{
    internal const int MaxPayloadLength = 8192;
    private string _payload;

    internal RaceCardMessage(string payload) => _payload = payload;

    public readonly bool ShouldBroadcast => false;
    public readonly NetTransferMode Mode => NetTransferMode.Reliable;
    public readonly LogLevel LogLevel => LogLevel.Debug;
    public readonly bool ShouldBuffer => false;

    public readonly void Serialize(PacketWriter writer) => writer.WriteString(_payload);

    public void Deserialize(PacketReader reader)
    {
        string payload = reader.ReadString();
        _payload = payload.Length <= MaxPayloadLength ? payload : "";
    }

    internal readonly SerializableCard? Read()
    {
        try
        {
            return string.IsNullOrEmpty(_payload)
                ? null
                : JsonSerializer.Deserialize(_payload, JsonSerializationUtility.GetTypeInfo<SerializableCard>());
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
