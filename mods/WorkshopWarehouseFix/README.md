# WorkshopWarehouseFix · 工坊仓库修复

版本 1.0.0。修复玩家工坊数量超过原版仓库容量时，打开家族收入界面可能发生的空引用异常。

补丁调整仓库容量，使其与当前工坊模型允许的上限一致，并对缺失仓库条目的查询进行处理。需要 Bannerlord 和 Harmony。它面向特定游戏接口制作，换游戏版本后应重新核对方法签名和财务界面行为。

## 构建

```powershell
dotnet build .\mods\WorkshopWarehouseFix\src\WorkshopWarehouseFix.csproj -c Release -p:GameDir="D:\Games\Mount & Blade II Bannerlord"
```

输出 DLL 位于 `src/bin/`。将 `WorkshopWarehouseFix.dll` 放入 `Modules/WorkshopWarehouseFix/bin/Win64_Shipping_Client/`，并将本目录 `SubModule.xml` 放到 `Modules/WorkshopWarehouseFix/`，在启动器排在 Harmony 后启用。

模组不修改游戏原始文件，也不增加存档结构。取消勾选即可停用；工坊系统的其他问题仍应由对应模组分别处理。
