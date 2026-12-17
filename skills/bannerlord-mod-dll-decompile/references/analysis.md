# 定向反编译与证据边界

## 工具入口

ILSpy：`ILSpy 命令行工具`。
工程：`目标模组工程`。
优先用工程 `tools/harmonydump/` 和已存在dnlib项目；SDK/工具版本先核现场，不因旧记录的安装失败永久锁版本，也不为分析任务自动升级全局工具。

Codex 已配置可选 `ilspy-mcp`（本机 1.2.1，stdio）；只在当前会话实际提供其工具时使用。可定向调用 `decompile_type` / `decompile_method`、`disassemble_method`、`get_type_members`、`find_usages` 等；`assemblyPath` 使用本次已核的绝对路径。它分析托管程序集，不执行被分析代码或修改原DLL；`export_project` 会向指定目录写源码，须明确隔离输出。工具未加载或不能处理目标时沿用 CLI/dnlib，不因安装记录假定已连通；静态引用仍不等于运行时触发。

```text
ilspycmd -l c <实际DLL>
ilspycmd -t <类型全名> <实际DLL>
```

按完整命令引用带空格路径。只在需要跨类型分析时输出隔离目录；原始DLL只读。在 Codex 中使用 rg 搜索内容，使用 rg --files 定位文件；工具名以当前会话可用能力为准。

## 混淆分支

BadImageFormatException、非法元数据或ConfusedByAttribute只是线索；先排除损坏、错误格式/分支和工具不兼容。不是所有模组都混淆，标记也不保证识别出所有保护。

确认为dnlib可读而ILSpy拒绝的元数据时，复制到工程分析区再规范化。记录原件/分析件SHA。规范化可能改变IL/元数据、强签名或触发防篡改，分析件不部署、不当等价原件。

`KeepOldMaxStack`只在相应用例中处理maxstack计算失败，不宣称所有DLL必须开启。`DummyLogger.NoThrowInstance`会吞写入错误，不将其输出视作验证通过；保留诊断并逐项核目标方法。无法恢复的方法改查原IL，仍失败则明确未知，不说“跳过不影响结论”。

随旧技能保留的 `scripts/Analyzer.cs` 是历史模板，默认不运行：仅扫方法属性、可能覆盖输出并忽略writer错误，不能作为完整挂载清单或发布工具。使用工程现役工具并先确认输出路径无覆盖风险。

## 元数据与Harmony

- TypeRef/MemberRef证明存在静态引用，不证明执行。反射、字符串拼接、动态加载和事件桥接可能没有直接引用。
- 属性需同时扫类与方法，合并声明，并核构造函数签名、参数类型与命名字段；不把打印出来的裸整数按直觉解释。
- 本机0Harmony实核：`HarmonyPatch(Type, string, MethodType)`中的1为 `MethodType.Getter`，不是“第一个重载”。重载选择按argumentTypes等完整签名确定。
- 工程harmonydump输出是声明层线索；另外查 `PatchAll`、`CreateClassProcessor`、`Patch`、`TargetMethod(s)`、`Prepare`、`AccessTools` 及调用者。
- 代码式Patch仍可能被MCM、场景或生命周期条件守卫，不一概认定与开关无关。
- 最终以运行时patch owner/实际目标、挂载日志和功能触发交叉核对。

## 字符串与IL常见坑

元数据 `#Strings` 通常UTF-8且允许后缀共享；查名字加末尾零，不能要求前导零或简单split后认定不存在。字符串字面量 `#US` 常为UTF-16；反射属性名需要区分 `get_` 方法前缀。嵌套类型的反射 `Outer+Inner` 与元数据结构不同，不能整串字节未命中就判缺失。

按字节搜索只能定位线索，编码/压缩/拼接会漏。调用方向、写入主体、泛型闭合类型、ref/out等最终靠元数据和IL核对。

反编译C#可有伪代码/类型转换错误。特别核 `call` 与 `callvirt`、基类调用、异常边界、getter的副作用和调用参数先求值；这些细节决定候选是否等价。
