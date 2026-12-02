using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Localization;
using MegaCrit.Sts2.Core.Modding;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Multiplayer.Game.Lobby;
using MegaCrit.Sts2.Core.Multiplayer.Transport.Steam;
using MegaCrit.Sts2.Core.Nodes.CommonUi;
using MegaCrit.Sts2.Core.Nodes.Screens.MainMenu;

namespace IndependentRun;

[ModInitializer(nameof(Initialize))]
public static class MainFile
{
    internal const string ModId = "IndependentRun";
    internal const string ModeName = "Compete With Your Friends";
    internal static readonly MegaCrit.Sts2.Core.Logging.Logger Log =
        new(ModId, MegaCrit.Sts2.Core.Logging.LogType.Generic);

    public static void Initialize()
    {
        new Harmony("ywt.helloworld.IndependentRun").PatchAll(typeof(MainFile).Assembly);
        Log.Info("Independent Run patches loaded.");
    }

    internal static string Text(string english, string chinese) =>
        LocManager.Instance.Language is "zhs" or "zht" ? chinese : english;
}

[HarmonyPatch(typeof(NMainMenu), nameof(NMainMenu._Ready))]
internal static class MainMenuEntryPatch
{
    private const string ButtonName = "IndependentRunButton";
    private const string LabelKey = "INDEPENDENT_RUN";
    private static bool _subscribedToLocale;

    private static void Postfix(NMainMenu __instance)
    {
        var template = __instance.GetNodeOrNull<NMainMenuTextButton>("MainMenuTextButtons/MultiplayerButton");
        if (template?.GetParent() is not Control container || container.HasNode(ButtonName))
        {
            return;
        }

        LoadText();
        if (!_subscribedToLocale)
        {
            LocManager.Instance.SubscribeToLocaleChange(LoadText);
            _subscribedToLocale = true;
        }

        const Node.DuplicateFlags flags = Node.DuplicateFlags.Groups |
            Node.DuplicateFlags.Scripts | Node.DuplicateFlags.UseInstantiation;
        if (template.Duplicate((int)flags) is not NMainMenuTextButton button)
        {
            return;
        }

        button.Name = ButtonName;
        container.AddChild(button);
        container.MoveChild(button, template.GetIndex() + 1);
        button.SetLocalization(LabelKey);
        button.Released += _ =>
        {
            if (!__instance.SubmenuStack.SubmenusOpen && NModalContainer.Instance is { OpenModal: null })
            {
                new CompeteMenu(__instance.SubmenuStack).Open();
            }
        };
        MainFile.Log.Info("Independent Run main-menu entry added.");
    }

    private static void LoadText()
    {
        LocManager.Instance.GetTable("main_menu_ui").MergeWith(new Dictionary<string, string>
        {
            [LabelKey] = MainFile.ModeName,
        });
        string key = IndependentRunMarker.MarkerId.Entry;
        LocManager.Instance.GetTable("modifiers").MergeWith(new Dictionary<string, string>
        {
            [$"{key}.title"] = MainFile.ModeName,
            [$"{key}.description"] = MainFile.Text("Race friends in separate solo runs with the same seed.", "好友使用相同种子，各自进行单人竞速。")
        });
        string cardKey = AscendersJoy.CardId.Entry;
        LocManager.Instance.GetTable("cards").MergeWith(new Dictionary<string, string>
        {
            [$"{cardKey}.title"] = MainFile.Text("Ascender's Joy", "进阶之喜"),
            [$"{cardKey}.description"] = MainFile.Text(
                "Exhaust a card in your Hand. If you win this combat, send a copy to each opponent's opening Hand in their next room with a combat.",
                "消耗一张手牌。赢下本场战斗后，将一张复制品送入每位对手前往新房间后首场战斗的起手。"),
            [$"{cardKey}.selectionScreenPrompt"] = MainFile.Text("Choose a card to Exhaust and send.", "选择一张要消耗并送给其他玩家的牌。"),
        });
    }
}

[HarmonyPatch(typeof(StartRunLobby), nameof(StartRunLobby.SetModifiers))]
internal static class PreserveMarkerPatch
{
    private static void Prefix(StartRunLobby __instance, ref IReadOnlyCollection<ModifierModel> modifiers)
    {
        var marker = __instance.Modifiers.OfType<IndependentRunMarker>().FirstOrDefault();
        if (marker != null && !modifiers.Any(modifier => modifier is IndependentRunMarker))
        {
            modifiers = [.. modifiers, marker];
        }
    }
}

[HarmonyPatch(typeof(SteamHost), nameof(SteamHost.SetHostIsClosed))]
internal static class PreserveLobbyVisibilityPatch
{
    private static bool Prefix(SteamHost __instance, bool isClosed)
    {
        if (isClosed || __instance.LobbyId is not { } lobby || !RoomFlow.IsPublishedRoom(__instance, lobby))
        {
            return true;
        }

        if (!RoomFlow.SetRoomVisibility(lobby))
        {
            MainFile.Log.Warn("Steam could not reopen an Independent Run room.");
        }
        return false;
    }
}

