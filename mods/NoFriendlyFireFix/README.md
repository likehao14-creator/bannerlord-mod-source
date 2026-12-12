# NoFriendlyFireFix · 同队免伤

版本 1.0.0。通过 Harmony 调整命中结算，阻止同一队伍中人类单位之间的武器伤害。无需 Bloodlust 或 AnimusForge；安装 Harmony 后可作为独立补丁使用。

保护范围包括玩家误伤同队士兵和同队士兵彼此误伤。马匹、骑马冲撞、非同队单位及未经过该命中入口的脚本伤害不在保护范围内。命中音效仍然保留。

## 构建

```powershell
dotnet build .\mods\NoFriendlyFireFix\src\NoFriendlyFireFix.csproj -c Release -p:GameDir="D:\Games\Mount & Blade II Bannerlord"
```

输出位于本模组 `bin/Win64_Shipping_Client/`。将它与 `SubModule.xml` 组合成 `Modules/NoFriendlyFireFix/` 后启用。代码依赖游戏 `Agent.RegisterBlow` 的当前签名，换游戏版本时应重新核对。

停用模组即可撤销效果。本仓库只提供源码，不携带游戏和 Harmony 的程序集。
