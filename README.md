# Compete With Your Friends

《杀戮尖塔 2》v0.114.0 的 Windows Mod。每位参赛玩家都需要匹配的游戏版本和玩法 Mod。

## 开始竞速

1. 从主菜单打开 **Compete With Your Friends**。房主点「创建」，其他玩家点「加入」并选中 Steam 好友。
2. 房主设置进阶难度和英雄规则。开局时自动生成全员共用的随机种子。英雄可各自选择，也可以由房主指定或随机抽取一个全员共用的英雄。
3. 2～4 人全部准备后一起开局，各自进入一局单人爬塔。地图顶部显示对手所在幕、层数和当前血量。同幕的对手另有路线和位置标记。

进入房间后，按 Esc 并选择「重开房间（SL）」可回到刚进房时。战斗会从头开始，购物会退款并撤销获得的物品，事件则重新开放选项。篝火和宝箱也能重开。重开只影响自己的房间，比赛用时继续计算。快照随各自的爬塔推进而更新，退出竞速后清除。竞速进行中和结束后均无存档。

## 胜负

- 房主收到第一条登顶消息即确认胜者。仍在爬塔的玩家可以继续，房主可以等待他们结束，也可以解散房间并让所有人返回结算。
- 玩家可以在暂停菜单选择「放弃比赛」，以曾到达的最高层数结算。无人登顶且所有人停止后，最高层获胜，同层并列。
- 死亡后用原种子、英雄和难度从起点重新爬。已经到达的最高层数保留。

## Mod 准入

创建或加入前，竞速会检查当前加载的 Mod。允许本 Mod、BaseLib 及其兼容助手、RitsuLib，以及声明不影响玩法的无 DLL 资源包。其他 Mod 会列在提示中，关闭后重启游戏即可参加。房主会确认客机通过检查。带 DLL 的美化 Mod 需要单独确认。

## 安装

从 [GitHub Releases](https://github.com/ywt-helloworld/sts2-Compete-With-Your-Friend/releases/latest) 下载 `Compete-With-Your-Friends-*.zip`。解压后把整个 `IndependentRun` 文件夹放进游戏目录的 `mods`，确认文件位于 `mods/IndependentRun/IndependentRun.dll` 和 `mods/IndependentRun/IndependentRun.json`。重启游戏后，从主菜单进入 **Compete With Your Friends**。

## 从源码编译

需要 .NET 9 或更新版本的 SDK。在本目录执行，将路径替换为游戏安装目录。

```powershell
dotnet build -c Release '-p:Sts2Path=D:/SteamLibrary/steamapps/common/Slay the Spire 2'
```

把 `bin/Release/net9.0` 下的 `IndependentRun.dll` 和 `IndependentRun.json` 放入游戏目录的 `mods/IndependentRun`，再从 Steam 启动游戏并启用该 Mod。

