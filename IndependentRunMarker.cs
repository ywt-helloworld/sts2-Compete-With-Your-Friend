using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Saves.Runs;

namespace IndependentRun;

public sealed class IndependentRunMarker : ModifierModel
{
    internal static ModelId MarkerId => ModelDb.GetId<IndependentRunMarker>();

    [SavedProperty] public int HeroRule { get; set; }
    [SavedProperty] public string SharedHero { get; set; } = "";
    [SavedProperty] public int Difficulty { get; set; }

    public override bool ShouldReceiveCombatHooks => false;
}
