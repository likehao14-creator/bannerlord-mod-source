# QuickSiege · 攻城加速

版本 1.1.0。加快玩家参战方的围城器械建造，保留原版器械伤害、射速与战斗逻辑。玩家不在场的 AI 围城不受影响。

需要 Bannerlord 和 Harmony。本项目原先面向 Bannerlord 1.3.15；其他游戏版本须先核对 `DefaultSiegeEventModel.GetConstructionProgressPerHour` 的方法签名。替换整个围城模型的模组可能改变补丁生效范围。

## 构建

在仓库根目录执行：

```powershell
dotnet build .\mods\QuickSiege\src\QuickSiege.csproj -c Release -p:GameDir="D:\Games\Mount & Blade II Bannerlord"
```

输出 DLL 位于 `src/bin/`。创建 `Modules/QuickSiege/bin/Win64_Shipping_Client/`，放入 `QuickSiege.dll`，并将本目录 `SubModule.xml` 放到 `Modules/QuickSiege/`。在启动器启用 Harmony 和 Quick Siege。

取消勾选即可停用。本模组用于单人战役，不更改游戏原始文件，不包含游戏或 Harmony 的 DLL。
