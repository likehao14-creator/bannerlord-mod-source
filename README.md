# Bannerlord Mod Source

《骑马与砍杀 2：霸主》自制模组源码集合。每个项目放在 `mods/<模块名>/`，目标游戏版本、前置模组和用法见该项目说明。

本仓库只放源码、模块配置、界面资源和面向玩家的说明，不含游戏 DLL、预编译模组 DLL、游戏存档、运行日志、个人配置或构建缓存。引用的游戏和前置程序集须由使用者自行安装。

## 分享入口

- [模组源码](#项目)按模组提供源码、默认配置与说明。
- [AI 技能](skills/README.md)收录模组开发、排查和兼容性审查的技能与脚本。

## 项目

| 模组 | 版本 | 用途 |
| --- | --- | --- |
| [AFImageTimeout](mods/AFImageTimeout/) | 0.1.0 | 调整 AnimusForge 生图等待时间。 |
| [AFPlayerInputExpander](mods/AFPlayerInputExpander/) | 1.0.7 | 将玩家的简短输入扩写成可发送的对话。 |
| [AFSceneListen](mods/AFSceneListen/) | 0.1.3 | 为 AnimusForge 对话添加倾听状态与心声显示。 |
| [AFTailSlimPatch](mods/AFTailSlimPatch/) | 0.1.1 | 优化 AnimusForge 对话缓存与请求尾部。 |
| [AFWirePrefixLedger](mods/AFWirePrefixLedger/) | 0.1.1 | 追踪 AnimusForge / ReplyTool 请求前缀复用情况。 |
| [AfStateBridge](mods/AfStateBridge/) | 1.0.1 | 向 AnimusForge 对话提供战役状态摘要。 |
| [BattleFormationTools](mods/BattleFormationTools/) | 0.1.12 | 管理战场编组预设与本场调拨。 |
| [KotKAFMFBridge](mods/KotKAFMFBridge/) | 0.1.0 | 同步指定 KotK、AnimusForge 与 MarriageFertility 互动信息。 |
| [KunKunJavelinCavalry](mods/KunKunJavelinCavalry/) | 0.1.0 | 批量预览和调整坤坤编辑器中的标枪骑兵类别。 |
| [NoFriendlyFireFix](mods/NoFriendlyFireFix/) | 1.0.0 | 阻止同队单位间的武器伤害。 |
| [PlayerShieldCleave](mods/PlayerShieldCleave/) | 0.2.2 | 调整玩家挥砍的盾牌穿透、群体攻击与受击硬直。 |
| [QuickSiege](mods/QuickSiege/) | 1.1.0 | 加快玩家参战方的围城器械建造。 |
| [RTSMouseOrders](mods/RTSMouseOrders/) | 0.1.6 | 为 RTSCamera 指挥界面提供鼠标指挥轮盘。 |
| [WorkshopWarehouseFix](mods/WorkshopWarehouseFix/) | 1.0.0 | 修复工坊仓库数据缺失导致的财务界面崩溃。 |

## 构建

需要 Windows、对应的 .NET SDK、正版游戏安装，以及各项目 README 中列出的前置模组。游戏目录可通过 MSBuild 属性或环境变量指定：

```powershell
$env:BANNERLORD_GAME_DIR = 'D:\Games\Mount & Blade II Bannerlord'
dotnet build .\mods\QuickSiege\src\QuickSiege.csproj -c Release
```

其他模组使用其目录中的 `.csproj`；部分前置模组 DLL 也必须安装在指定游戏目录中。构建不等同于游戏内兼容性验收。

## 权利与来源

本仓库尚未声明统一开源许可证。公开托管只表示源码可见，不授予复制、修改或再发布权限；如需使用本仓库中的自制代码，请先取得维护者许可。游戏与前置模组的名称、程序集和兼容信息分别归各自权利人所有，须遵循其许可与分发规则。
