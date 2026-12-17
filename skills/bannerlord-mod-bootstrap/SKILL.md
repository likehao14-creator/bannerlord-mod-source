---
name: bannerlord-mod-bootstrap
description: 使用共享模板与引擎创建骑砍 Mod 工作区或新项目。
---

# 创建骑砍 Mod 工作区或项目

先读包内 `workspace/Tools/ModToolkit/README.md`；已有工作区读 `Tools/ModToolkit/README.md`。用户给出的路径和已配置环境优先；Windows 可通过 Steam 注册表安装位置与 `steamapps/libraryfolders.vdf` 检查已知 Steam 库，在游戏 `Modules/Native/SubModule.xml` 参考版本，不全盘扫描。多个安装或目标版本不确定时询问用户选择，不默认示例或测试机版本。确认游戏根及安装的 Harmony/MCM 版本、目标工作区、模块 ID 和显示名称；只询问无法从上下文和环境确定的信息。

首次从完整包的 `workspace/Tools/ModToolkit/New-Workspace.ps1` 创建；已有工作区从自身 `Tools/ModToolkit/New-Workspace.ps1` 新增项目。原模板和共享打包引擎是唯一维护源，未合并工具的现有工作区先人工比较合并，不覆盖现有规则。默认遵循包内模型路由，首次可关闭；关闭后按当前宿主与用户授权分工，不设模型回退，不假称模型已切换。

按项目说明完成构建、打包及需要的游戏内验收；不自动部署。实际开发先读工作区根 AGENTS 和必读开发技能。
