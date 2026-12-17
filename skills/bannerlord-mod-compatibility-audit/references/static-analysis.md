# 静态分析方法

## 输入与工具

安装 DLL、SubModule.xml、实际 XML/资源/配置及匹配版本原版实现决定事实；说明文档仅提示意图。源码相同版本号不是构建一致证明，应核对入口、签名、IL/构建身份和关键实现。无法证实时并列来源差异，以安装件为准。

`inspect_assembly.py tools` 检测 ilspycmd，不自动安装或联网更新。缺失时检查用户已装 ILSpy/dnSpy 或其他可靠静态读取工具。缺工具记录“当前无法分析托管语义”，继续可分析 XML 等部分，不声称深审完整。

```text
python <skill>/scripts/inspect_assembly.py decompile --game-root <game> --assembly <dll> --output <cache-dir> --reference <dependency-dir>
```

重复 `--reference` 指向本次安装件目录。输出 C#、IL 和 manifest.json；manifest 包含输入/工具身份、命令、输出指纹及成败。工具成功退出不证明依赖全部解决、代码完整或业务可达。缓存必须与 manifest 一致；部分失败保持 partial/failed。

优先核对程序集身份/引用、类型、签名及特性，再看 C#。此 CLI 的 IL 输出有程序集限定的使用位置，不保证包含完整 Assembly/AssemblyRef 表；需要未使用引用、MVID或精确引用版本时，使用可用工具的元数据视图，缺工具则明确该项未知。反射目标、还原不明或复杂 Transpiler 以 IL 辅助。不可用另一游戏版本的代码填补缺口。

## 入口与可达性

从 SubModule.xml 的 DLL/类型、生命周期入口、注册点和门控追到模型、Behavior、事件和 Patch。模型追消费者及替换关系；事件追分发顺序和状态写读。方法存在不代表入口可达。

核心链记录：模块入口 → 注册/门控 → 修改执行 → 原版/其他模块消费者 → 结果/清理。反射、Native、虚调用候选和动态代理明确标追踪终点，不把搜索无命中视作不可达。

状态核对归属、创建、写读、覆盖、销毁和跨场景残留；静态讨论代码支持路径，不安排实验。配置核对默认值、范围、读取和恢复；有配置时绑定内容，未知则给条件结论。

## Harmony

1. 属性之外搜索 Patch/PatchAll、HarmonyMethod、AccessTools、TargetMethod(s)、Prepare、Cleanup及条件注册、Unpatch。静态追目标集合，不调用目标解析器。
2. 记录 owner ID、目标程序集/类型/完整 overload、注册入口和条件。ModuleId 不等于 Harmony owner ID。
3. 分开注册与执行顺序；结合实际 Harmony 版本、优先级、Before/After 和补丁类型。约束循环、动态注册或目标未知时保持条件/未知，不能单靠移动模块解决。
4. Prefix 返回 false 跳过原版及某些后续 Prefix，不是一概跳过所有后续 Patch；按版本检查仍执行的 Prefix、Postfix/Finalizer 与结果消费者。
5. 分析 ref/out、__result、__state、__runOriginal、字段注入及共享 static 的写读；检查 Postfix 在原版被跳过后的假设、异常对其他 Patch 的影响。
6. Transpiler 在重写时转换输入 IL，不是原方法每次执行都运行。核对 pattern、匹配次数、局部变量、标签/异常块、前一转换产物及失败分支。多个转换碰同段 IL 须证明谁破坏谁的前提。
7. ReversePatch、手动 detour 或动态工厂按实际形式分析，不把四类属性扫完视为完整。

官方语义入口（按需要核对，不替代安装 Harmony 的版本证据）：
- https://harmony.pardeike.net/v2/articles/priorities.html
- https://harmony.pardeike.net/v2/articles/patching-prefix.html
- https://harmony.pardeike.net/v2/articles/patching.html

## XML 资源 配置 存档

- XML 查模块声明、文件入口、合并机制、实际键命名空间、替换/追加和消费者；同字符串 ID 在不同对象域不一定冲突。
- 资源查引用链、路径、名称及原版加载规则；不能只凭文件名重复判覆盖。纯资源、UI、Prefab、地图内容保留画像；二进制资源不可解析时注明边界。
- 依赖保留旧 DependedModules、新元数据及其他声明，不把所有条件误当强依赖。版本约束按实际语法分析，不用字符串大小排序。
- 存档查类型定义/字段/容器标识、SyncData 键、恢复、类型和对象身份改变及移除后的依赖。碰撞须确认同一作用域；不能承诺备份即可安全移除或升级。

## 组合筛选与性能

索引关联模块 → 方法/数据/状态/事件/模型/资源域 → 原版消费者。共享索引筛选线索后追写入→读取链和门控交集。不同目标通过消费者连接也要分析。互斥/版本替代件保留画像，报告共同安装/使用限制。

性能按单次工作量 × 理论触发频率 × 对象规模，展开嵌套遍历；查重复注册、全局扫描、缓存失效、异常重试和分配。静态确认扫描或放大，不输出测量值。不因代码长、LINQ 或多个 Tick 直接判严重卡顿。
