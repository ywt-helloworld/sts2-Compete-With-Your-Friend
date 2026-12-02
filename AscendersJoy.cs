using HarmonyLib;
using MegaCrit.Sts2.Core.CardSelection;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Ascension;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Localization;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.CardPools;
using MegaCrit.Sts2.Core.Models.Cards;

namespace IndependentRun;

public sealed class AscendersJoy() : CardModel(1, CardType.Skill, CardRarity.Basic, TargetType.AllAllies, false)
{
    private const string Art = "res://independent_run/images/ascenders_joy.png";
    internal static ModelId CardId => ModelDb.GetId<AscendersJoy>();

    public override CardPoolModel Pool => ModelDb.CardPool<ColorlessCardPool>();
    public override string PortraitPath => Art;
    protected override string PortraitPngPath => Art;
    public override string BetaPortraitPath => Art;
    public override bool CanBeGeneratedInCombat => false;
    public override bool CanBeGeneratedByModifiers => false;
    public override int MaxUpgradeLevel => 3;
    public override IEnumerable<CardKeyword> CanonicalKeywords => [CardKeyword.Ethereal, CardKeyword.Exhaust];

    protected override bool IsPlayable =>
        RacePresence.Current?.HasCardRecipients == true &&
        Owner.PlayerCombatState?.Hand.Cards.Any(card => card != this) == true;

    protected override async Task OnPlay(PlayerChoiceContext choiceContext, CardPlay cardPlay)
    {
        if (RacePresence.Current is not { HasCardRecipients: true } race || CombatState is not { } combat)
        {
            return;
        }

        var selection = new CardSelectorPrefs(new LocString("cards", $"{Id.Entry}.selectionScreenPrompt"), 1);
        var card = (await CardSelectCmd.FromHand(choiceContext, Owner, selection, card => card != this, this))
            .FirstOrDefault();
        if (card == null)
        {
            return;
        }

        var copy = card.ToSerializable();
        copy.FloorAddedToDeck = null;
        if (await CardCmd.Exhaust(choiceContext, card) is { success: true })
        {
            race.StageCard(combat, copy);
        }
    }

    protected override void OnUpgrade()
    {
        switch (CurrentUpgradeLevel)
        {
            case 1:
                RemoveKeyword(CardKeyword.Exhaust);
                break;
            case 2:
                RemoveKeyword(CardKeyword.Ethereal);
                break;
            case 3:
                AddKeyword(CardKeyword.Retain);
                break;
        }
    }
}

[HarmonyPatch(typeof(AscensionManager), nameof(AscensionManager.ApplyEffectsTo))]
internal static class RaceAscendersJoyPatch
{
    private static void Postfix(AscensionManager __instance, Player player)
    {
        if (!RaceSaveIsolation.IsActive || !__instance.HasLevel(AscensionLevel.AscendersBane) ||
            player.Deck.Cards.LastOrDefault() is not AscendersBane curse)
        {
            return;
        }

        var joy = player.RunState.CreateCard<AscendersJoy>(player);
        joy.FloorAddedToDeck = curse.FloorAddedToDeck;
        player.Deck.RemoveInternal(curse, silent: true);
        player.RunState.RemoveCard(curse);
        player.Deck.AddInternal(joy, silent: true);
    }
}
