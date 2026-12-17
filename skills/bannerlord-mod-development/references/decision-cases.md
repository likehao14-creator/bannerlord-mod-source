# 决策边界案例

只查当前疑问对应的案例，不将本页当作每轮检查表。案例中的业务事实是示例前提，实际任务使用当前契约。

## 有保证的数据与真实外部输入

**生效补给线网按可通行路线建立，边已匹配原版实际距离，无效据点在入网前过滤。** 读取既有路线与距离，由 Mod 自有规则判断补给和出援，再通过必要的游戏入口执行出援。UI 与实际出援复用同一判断；宿主执行后是否存在相关旧过滤，以实际调用链判断。

直接使用已有距离，不复制距离系统或增加未知距离、BFS 兜底，更不因此改走不受补给约束的出援。若映射确有错误，在数据责任处修入口或映射；已有验证覆盖映射时不再新建验证器。

**读取用户可编辑配置，缺字段确属支持范围。** 在配置入口按真实契约拒绝或使用约定默认值；后续接收明确的数据。减少防御不意味着跳过真实输入校验。

## 明确缺陷与决定修法的未知

**调用方在取消时删除任务，但消费者仍等 Pending。** 修取消通知及受影响出口，使结果正确结束；这属于已有业务闭环，不是额外状态机建设。

**不清楚事件未触发还是触发后被拦截，两者修法不同。** 先查实际注册类、调用路径和已有记录；仍无法区分才考虑一个能定位分支的观测点。不重建全域探查，不为了同一结论逐层加钩子。

## 功能目标与检查方法

**新选择方案允许抢占另一栏选项，旧过滤却把它隐藏。** 删除相冲突的旧过滤，使玩家确实能选；编译通过不能代替这条用户操作路径。

**查询检查失败。** 对照当前批准合同、真实调用链及候选，区分生产缺陷、夹具世界不一致与旧预期失效。已知冲突在相关工作中先厘清，不留到最终验收才处理，也不扩成全项目夹具普查。已知数据契约不因测试难写而改变；无效的二进制检索不能证明功能未编译。

例如，图内节点终点与图外尾段使用不同路径时，应拆开场景并使图、站点及 Native 输出一致，保留拒绝、Pending、恢复和后备候选的有效行为断言，而非仅改查询次数或修改生产逻辑迁就旧夹具。次数只属于具体场景，不是通用性能要求或实机耗时。受影响场景前提一致、有效断言通过且无已知范围内缺口后停止。

## 交付与测试重点

示例：

> 距离计算与出援拦截已修改，构建和相关离线用例通过，可交付试玩；尚未做游戏内确认。请断开目标城镇的补给连接后尝试出援，预期不派兵并显示断供原因。若仍出援，提供出发城镇和目标即可。

只列本次需要的观察点，不让用户执行整套边界组合。若仍有已知的常规出援失败，先修复，不套用上面的交付结论。

## 第三方桥接：只接入需要的能力

假设已批准某 Mod 提供训练倍率。桥接处按约定取得倍率并转换成所需值，自有公式不直接访问第三方单例。外部倍率改变时，按联动契约取当前值，不为隔离冻结成过时副本。

该依赖若可选，缺失行为按已批准默认口径处理；若必需，则缺失时明确报告不可用。没有约定时先查现有契约，不自行补倍率 1、返回成功或建立通用容错框架。

## 移植与共享补丁：函数名不是调用边界

把 `OriginalRule` 改成 `ModRule`，但内部仍调用共享资格判断，未隔离那条判断。应将确属本 Mod 的必要规则一起独立实现，保留真实世界读取和必要引擎动作。

Harmony Reverse Patch 的 `Original` 取 DLL 原始方法体；`Snapshot` 包含建立快照时已应用的 Transpiler，不包含 Prefix/Postfix/Finalizer，后续 Transpiler 不更新该副本。这不自动切断方法体内的外部调用或共享对象。

用 Prefix 跳过原方法，也不能排除之后的 Postfix/Finalizer。选择补丁方式由当前行为需求决定，不按“绕过更多补丁”排序。

## 技术来源与本地依据（2026-10-30 调研）

以下只用于理解对应技术，不是开发前置阅读；实现 API 时核对项目实际依赖版本。

- [Ardalis CleanArchitecture：依赖方向](https://ardalis.github.io/CleanArchitecture/design-decisions/)；[Core 工程](https://github.com/ardalis/CleanArchitecture/blob/main/src/Clean.Architecture.Core/Clean.Architecture.Core.csproj)与 [Infrastructure 工程](https://github.com/ardalis/CleanArchitecture/blob/main/src/Clean.Architecture.Infrastructure/Clean.Architecture.Infrastructure.csproj)：借鉴核心不依赖外部实现，不照搬完整企业模板和验证管线。
- [Microsoft：Anti-Corruption Layer](https://learn.microsoft.com/en-us/azure/architecture/patterns/anti-corruption-layer)：在接入处转换外部语义，可为进程内组件；不为此增加服务。
- [Content Patcher：扩展 API](https://github.com/Pathoschild/StardewMods/blob/develop/ContentPatcher/docs/extensibility.md)：借鉴小接口和明确联动契约，不套用其他游戏的 API。
- [Harmony Reverse Patch](https://harmony.pardeike.net/articles/reverse-patching.html)与 [Prefix](https://harmony.pardeike.net/articles/patching-prefix.html)：上述补丁语义的依据；保留方法体内部依赖的判断是针对上述隔离目标的推论。


### 代码结构

以下作为局部结构判断依据，不要求移植所列框架：

- [OpenRA PathFinder](https://github.com/OpenRA/OpenRA/blob/bleed/OpenRA.Mods.Common/Traits/World/PathFinder.cs) 与 [PathSearch](https://github.com/OpenRA/OpenRA/blob/bleed/OpenRA.Mods.Common/Pathfinder/PathSearch.cs)：明确输入、路径方向及计算职责。
- [Noda Time ParseResult](https://github.com/nodatime/nodatime/blob/main/src/NodaTime/Text/ParseResult.cs)：失败原因随结果传递。
- [Functional Core, Imperative Shell](https://www.destroyallsoftware.com/screencasts/catalog/functional-core-imperative-shell)、[Separate Query from Modifier](https://refactoring.com/catalog/separateQueryFromModifier.html)、[Ousterhout: Abstraction](https://web.stanford.edu/~ouster/CS349W/lectures/abstraction.html)：计算与动作分离、小接口和完整职责。
- [Redux: Deriving Data](https://redux.js.org/usage/deriving-data-selectors)、[Dear ImGui: IMGUI paradigm](https://github.com/ocornut/imgui/wiki/About-the-IMGUI-paradigm)：推导状态和明确 UI 数据归属。
- [Semantic Compression](https://caseymuratori.com/blog_0015)、[Parse, don’t validate](https://lexi-lambda.github.io/blog/2019/11/05/parse-dont-validate/)、[Julia Evans: debugging resources](https://jvns.ca/blog/2019/06/23/a-few-debugging-resources/)：具体需求驱动抽象、保留数据保证和缩短反馈。
- [Google: Small CLs](https://google.github.io/eng-practices/review/developer/small-cls.html)、[Microsoft: exception best practices](https://learn.microsoft.com/en-us/dotnet/standard/exceptions/best-practices-for-exceptions)：聚焦修改和保留异常原因。

完整研究见工程根下 `素材模块/易定位Bug的编程做法研究_20261030.md`（从当前工程根定位，维护源与部署目录层级不同）；[个人排查经历](https://news.ycombinator.com/item?id=33915696)仅说明重复调查的成本。
