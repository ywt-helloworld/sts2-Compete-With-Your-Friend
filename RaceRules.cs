using MegaCrit.Sts2.Core.Entities.Ascension;
using MegaCrit.Sts2.Core.Entities.Multiplayer;
using MegaCrit.Sts2.Core.Helpers;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Characters;
using MegaCrit.Sts2.Core.Multiplayer.Game.Lobby;
using MegaCrit.Sts2.Core.Random;
using MegaCrit.Sts2.Core.Unlocks;

namespace IndependentRun;

internal enum HeroRule
{
    Individual,
    HostChoice,
    SharedRandom,
}

internal static class RaceRules
{
    internal const int MinimumPlayers = 2;
    internal const int MaximumPlayers = 4;
    internal const int MaxDifficulty = AscensionManager.maxAscensionAllowed;
    internal const ulong SoloPlayerId = 1;

    internal static IndependentRunMarker? Marker(StartRunLobby? lobby) =>
        lobby?.Modifiers.OfType<IndependentRunMarker>().FirstOrDefault();

    internal static CharacterModel[] Heroes() => ModelDb.AllCharacters
        .Where(IsPlayableHero)
        .ToArray();

    internal static IndependentRunMarker Create(HeroRule rule, string hero, int difficulty)
    {
        var marker = (IndependentRunMarker)ModelDb.GetById<IndependentRunMarker>(IndependentRunMarker.MarkerId).ToMutable();
        marker.HeroRule = (int)rule;
        marker.SharedHero = hero;
        marker.Difficulty = difficulty;
        return marker;
    }

    internal static IndependentRunMarker Seal(IndependentRunMarker settings, string seed)
    {
        if ((HeroRule)settings.HeroRule != HeroRule.SharedRandom)
        {
            return settings;
        }

        var heroes = Heroes().OrderBy(hero => hero.Id.Entry, StringComparer.Ordinal).ToArray();
        var rng = new Rng(StringHelper.GetDeterministicHashCode(seed), "compete_shared_hero");
        return Create(HeroRule.SharedRandom, heroes[rng.NextInt(heroes.Length)].Id.Entry, settings.Difficulty);
    }

    internal static bool HasValidSetup(IndependentRunMarker settings) =>
        settings.Difficulty is >= 0 and <= MaxDifficulty &&
        (HeroRule)settings.HeroRule switch
        {
            HeroRule.Individual or HeroRule.SharedRandom => true,
            HeroRule.HostChoice => Heroes().Any(hero => hero.Id.Entry == settings.SharedHero),
            _ => false,
        };

    internal static CharacterModel ResolveHero(IndependentRunMarker settings, StartRunLobbyPlayer local)
    {
        if (!HasValidSetup(settings))
        {
            throw new InvalidOperationException("Invalid competition settings received at launch.");
        }

        return (HeroRule)settings.HeroRule == HeroRule.Individual
            ? IsPlayableHero(local.character) ? local.character : throw new InvalidOperationException("A player has no valid hero.")
            : Heroes().Single(hero => hero.Id.Entry == settings.SharedHero);
    }

    internal static ActModel[] CreateActs(string seed) => ActModel.GetRandomList(
        new Rng(StringHelper.GetDeterministicHashCode(seed), "act_selection"), UnlockState.all, isMultiplayer: false)
        .ToArray();

    private static bool IsPlayableHero(CharacterModel? hero) =>
        hero is not null and not RandomCharacter and not RotatingCharacter;
}
