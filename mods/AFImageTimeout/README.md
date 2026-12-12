# AFImageTimeout · AF 生图等待调整

版本 0.1.0。为 AnimusForge 1.9.5 的生图请求设置 300 秒等待上限，适用于 Bannerlord 1.4.8。服务端仍可能有自己的超时限制。

需要 Bannerlord 与 Harmony，并将本模组排在 AnimusForge 之后启用。

```powershell
dotnet build .\mods\AFImageTimeout\AFImageTimeout.csproj -c Release -p:GameDir="D:\Games\Mount & Blade II Bannerlord"
```

将输出与 `SubModule.xml` 组成 `Modules/AFImageTimeout/`，在启动器启用。换 AnimusForge 版本后应重新核对被补丁的方法和属性。
