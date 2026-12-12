# AfStateBridge · AF 状态桥接

版本 1.0.1。向 AnimusForge 对话添加家族、部队和军团状态摘要，让 NPC 对话可以引用当前战役状态。

需要 Bannerlord、Harmony 和 AnimusForge。桥接采用运行时反射；ClanContinuity、PartyRebuild、MartialStratagem 等相关集成属于可选联动，接口仍受对应模组版本约束。

## 构建

```powershell
dotnet build .\mods\AfStateBridge\AfStateBridge.csproj -c Release -p:GameDir="D:\Games\Mount & Blade II Bannerlord"
```

输出位于 `bin/Win64_Shipping_Client/`。将输出 DLL 和本目录 `SubModule.xml` 组成 `Modules/AfStateBridge/`，排在 Harmony、AnimusForge 和需要联动的前置之后启用。需要切换时退出游戏，再通过启动器启停。
