# Compete With Your Friends

《杀戮尖塔 2》v0.114.0 的 Windows Mod。每位参赛玩家都需要匹配的游戏版本和玩法 Mod。

## 开始竞速

1. 从主菜单打开 **Compete With Your Friends**。房主点「创建」，其他玩家点「加入」并选中 Steam 好友。
2. 房主设置进阶难度和英雄规则，可指定全员使用同一英雄，也可让玩家自己选择。开局时自动生成全员共用的随机种子。
3. 2～4 人全部准备后一起开局，各自进入一局单人爬塔。地图顶部显示对手所在幕、层数和当前血量。同幕的对手另有路线和位置标记。

进阶 5 及以上时，每人的「进阶之灾」会替换成无色初始牌「进阶之喜」，首战起手可用。打出后选择一张手牌消耗。只有赢下本场战斗才会发送复制品。每位仍在竞速的对手进入新房间后，在遇到的第一场战斗首回合收到复制品。复制品仅在该场战斗中存在，手牌满时进入弃牌堆。胜利前重开会撤销本次待发送的牌，重打已结算的战斗不会重复发送。三次升级依次移除消耗、移除虚无、获得保留。

进入房间后，按 Esc 并选择「重开房间（SL）」可回到刚进房时。战斗会从头开始，购物会退款并撤销获得的物品，事件则重新开放选项。篝火和宝箱也能重开。重开只影响自己的房间，比赛用时继续计算。快照随各自的爬塔推进而更新，退出竞速后清除。竞速进行中和结束后均无存档。

## 胜负

- 默认进阶 8，房主可以调整。每个普通敌人 20 分，问号房 10 分，问号里的普通战斗首次打赢再加 15 分，精英每场 50 分，Boss 每场 250 分，篝火 0 分。战斗获胜时结算该场分数。
- 每次 SL 回到入房前的计分状态并扣 2 分。死亡回到塔底时本轮积分和 SL 扣分一起清零。登顶时，每枚获得的原版徽章再加 10 分。
- 所有人结束后按总分判胜，同分并列。放弃或断线按已有积分计入。房主也可以解散房间，按当时的已同步积分结算。

## Mod 准入

创建或加入前，竞速会检查当前加载的 Mod。允许本 Mod、BaseLib 及其兼容助手、RitsuLib，以及声明不影响玩法的无 DLL 资源包。其他 Mod 会列在提示中，关闭后重启游戏即可参加。房主会确认客机通过检查。带 DLL 的美化 Mod 需要单独确认。

## 安装

从 [GitHub Releases](https://github.com/ywt-helloworld/sts2-Compete-With-Your-Friend/releases/latest) 下载 `Compete-With-Your-Friends-*.zip`。把解压后的 `IndependentRun` 文件夹放入游戏目录的 `mods`，确认里面有 `IndependentRun.dll`、`IndependentRun.json` 和 `IndependentRun.pck`。重启游戏后，从主菜单进入 **Compete With Your Friends**。

## 从源码编译

需要 .NET 9 或更新版本的 SDK。在本目录执行，将路径替换为游戏安装目录。

```powershell
dotnet build -c Release '-p:Sts2Path=D:/SteamLibrary/steamapps/common/Slay the Spire 2'
```

用 Godot 4.5.1 导入并构建卡图包。以下命令在本目录运行，将 `godot` 替换为本机 Godot 可执行文件。

```powershell
godot --headless --path ArtPack --editor --import
$pck = Join-Path (Resolve-Path 'bin/Release/net9.0') 'IndependentRun.pck'
godot --headless --path ArtPack --script res://pack_art.gd -- $pck
```

把 `bin/Release/net9.0` 下的 `IndependentRun.dll`、`IndependentRun.json` 和 `IndependentRun.pck` 放入游戏目录的 `mods/IndependentRun`，再从 Steam 启动游戏并启用该 Mod。
