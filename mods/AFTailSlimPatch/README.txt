AFTailSlimPatch v0.1.1（AF 对话缓存优化）
整合版单 DLL（AFTailSlimPatch.dll）同时提供两项 AF 缓存优化（默认全部开启）：
1. 外层对话尾包瘦身：以 Priority.First 挂载 AnimusForge.ConversationPromptCache.Begin，去除尾包重复近期对话、回忆与过往行为，并将静态/基线上下文前移至历史前固定位。
2. 内层前缀缓存保活：挂载 AnimusForge.ConversationPromptCacheStore.Begin，在日内记忆压缩/滑窗裁出或 TTL 过期时复用已提交的冻结 system 前缀，减少历史窗口变化引起的缓存重建。系统提示正文变化时仍会重建。

一、正式切换说明
- 正式切换至本整合版时，请在启动器/管理器中停用旧独立模组 AFCacheKeepPatch（保留旧独立工程仅作回退用）。
- 若未停用旧版且旧版已挂载（Harmony owner: afcachekeeppatch），本模块会自动识别并跳过内层保活挂载以避免双挂，且卸载时不会移除旧版补丁。

二、功能开关（默认全开，重启游戏生效）
在 AFTailSlimPatch.dll 同目录（bin\Win64_Shipping_Client\）下创建对应空文件即可单独关闭对应功能，删除后重启恢复：
- AFTailSlimPatch.off ：关闭外层尾包瘦身
- AFCacheKeepPatch.off：关闭内层前缀缓存保活

日志路径：Modules\AFTailSlimPatch\Logs\TailSlim.log
日志内通过 [AFTailSlimPatch]、[TailSlim] / channel=...、[CacheKeep] 明确区分开关与两项功能的运行状态。

三、回退方式
- 单项回退：在 DLL 同目录新建 AFTailSlimPatch.off 或 AFCacheKeepPatch.off，重启游戏即可单独关闭对应功能。
- 完整回退：恢复升级前的 AFTailSlimPatch 模组文件，清除本次新增的 .off 文件，并在启动器重新启用旧独立模组 AFCacheKeepPatch。
