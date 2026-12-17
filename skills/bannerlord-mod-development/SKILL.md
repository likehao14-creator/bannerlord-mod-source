---
name: bannerlord-mod-development
description: 骑砍 Mod 工作区的方案、实现、修复、重构、代码或功能性能审查与交付方法；按玩家操作、实际游戏版本和业务所有权完成当前任务。
---

# 骑砍 Mod 开发

工作区开发任务先读本主文，按任务读取下列参考；讨论和只读审查不授权实施。版本、已有探查限制和授权以接收项目入口为准；使用指定版本的源码、脚本、产物和安装目标。

先明确玩家要完成的操作和结果，读取目标工程、相关版本原版或依赖的实际入口、注册和调用链。方法存在不代表战役调用它；“改了没变化”先查实际加载 DLL 和注册实现类。新机制替代旧机制时，处理挡住它的旧过滤和门控，独立开关不挂在其他功能的拦截链中。

- **结构与状态**：设计或修改功能、生命周期、规则与 UI 时读 [code-structure.md](references/code-structure.md)。
- **外部边界**：设计或修改原版/第三方调用、移植算法、划分业务所有权、处理补丁冲突或审查相关依赖时读 [code-isolation.md](references/code-isolation.md)。
- **查错与交付**：修复、验证或交付时读 [diagnosis-and-delivery.md](references/diagnosis-and-delivery.md)。
- **具体取舍**：数据保证、补丁语义、桥接或检查方式有疑问时读 [decision-cases.md](references/decision-cases.md)；案例前提以当前契约为准。
- **Gauntlet 界面**：制作或修改 Prefab/Brush/VM、中文排版、表格、预览与弹窗交互时使用 `bannerlord-gauntlet-ui`；纯 MCM 数值和提示词仍走各自专项技能。

兼容性审计是独立任务，普通开发不触发全量审计；具体故障、原生崩溃、性能实测、AF 和汉化按已有专项技能分流。
