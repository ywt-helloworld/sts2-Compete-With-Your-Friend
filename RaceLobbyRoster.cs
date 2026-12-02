using Godot;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Multiplayer.Game.Lobby;
using MegaCrit.Sts2.Core.Platform;

namespace IndependentRun;

internal sealed class RaceLobbyRoster
{
    private sealed record Slot(TextureRect Portrait, Label Name, Label Role, Label Status);

    private readonly Slot[] _slots = new Slot[RaceRules.MaximumPlayers];
    private readonly Label _count;
    private readonly Button _invite;

    internal RaceLobbyRoster(VBoxContainer panel, Action invite)
    {
        var header = new HBoxContainer();
        panel.AddChild(header);
        var heading = CompeteStyle.Label(MainFile.Text("Players", "玩家"), 27, "f2ce8a");
        heading.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        header.AddChild(heading);
        _count = CompeteStyle.Label("", 22, "bdcdd1");
        header.AddChild(_count);
        _invite = CompeteStyle.Button(MainFile.Text("Invite friends", "邀请好友"), "35636a");
        _invite.CustomMinimumSize = new Vector2(128, 38);
        _invite.AddThemeFontSizeOverride("font_size", 21);
        _invite.Pressed += invite;
        header.AddChild(_invite);

        for (int index = 0; index < _slots.Length; index++)
        {
            var card = new PanelContainer();
            var style = CompeteStyle.Surface("30454e", 11, 10);
            style.ContentMarginTop = style.ContentMarginBottom = 6;
            card.AddThemeStyleboxOverride("panel", style);
            panel.AddChild(card);
            var row = new HBoxContainer();
            row.AddThemeConstantOverride("separation", 10);
            card.AddChild(row);

            var portrait = new TextureRect
            {
                CustomMinimumSize = new Vector2(34, 34),
                ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
                StretchMode = TextureRect.StretchModeEnum.KeepAspectCovered,
                MouseFilter = Control.MouseFilterEnum.Ignore,
            };
            row.AddChild(portrait);
            var name = CompeteStyle.Label("", 23, "f1f4f4");
            name.Name = "PlayerName";
            name.MouseFilter = Control.MouseFilterEnum.Pass;
            name.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
            name.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
            row.AddChild(name);
            var role = CompeteStyle.Label("", 20, "f0c77c");
            row.AddChild(role);
            var status = CompeteStyle.Label("", 20, "bdcdd1");
            status.Name = "PlayerReady";
            status.CustomMinimumSize = new Vector2(82, 0);
            status.HorizontalAlignment = HorizontalAlignment.Right;
            row.AddChild(status);
            _slots[index] = new Slot(portrait, name, role, status);
        }
    }

    internal void Refresh(StartRunLobby lobby, HeroRule rule, CharacterModel? sharedHero, bool starting)
    {
        var players = lobby.Players.OrderBy(player => player.slotId).ToArray();
        _count.Text = $"{players.Length}/{RaceRules.MaximumPlayers}";
        _invite.Visible = PlatformUtil.SupportsInviteDialog(lobby.NetService.Platform);
        _invite.Disabled = starting || players.Length >= RaceRules.MaximumPlayers;

        for (int index = 0; index < _slots.Length; index++)
        {
            var slot = _slots[index];
            bool occupied = index < players.Length;
            var player = occupied ? players[index] : default;
            string? persona = occupied ? PlatformUtil.GetPlayerNameRaw(lobby.NetService.Platform, player.id) : null;
            string name = occupied
                ? string.IsNullOrWhiteSpace(persona) ? MainFile.Text($"Player {index + 1}", $"玩家 {index + 1}") : persona
                : MainFile.Text("Open slot", "空位");
            slot.Name.Text = name.Replace('\r', ' ').Replace('\n', ' ');
            slot.Name.TooltipText = occupied ? name : "";
            slot.Name.Modulate = occupied ? Colors.White : new Color("c4cdd080");
            slot.Role.Text = occupied && index == 0 ? MainFile.Text("Host", "房主") : "";
            slot.Status.Text = !occupied ? "" : player.isReady
                ? MainFile.Text("Ready", "已准备")
                : MainFile.Text("Not ready", "未准备");
            slot.Status.Modulate = player.isReady ? new Color("8de5bb") : Colors.White;
            var hero = rule == HeroRule.Individual ? player.character : sharedHero;
            slot.Portrait.Texture = occupied ? hero?.CharacterSelectIcon : null;
        }
    }
}
