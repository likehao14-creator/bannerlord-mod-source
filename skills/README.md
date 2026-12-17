# Bannerlord Mod Skills

面向《骑马与砍杀 2：霸主》模组制作与维护的 Codex 技能集合，帮助 AI 助手按明确范围完成项目搭建、开发、排查、兼容性审计和 DLL 分析。

本目录包含公开技能说明、参考资料和配套脚本。模组源码见 [仓库首页](../README.md)。

## 下载

旧版技能包仍可下载：[bannerlord-mod-skills-v1.0.0.zip](https://github.com/likehao14-creator/bannerlord-mod-skills/releases/download/v1.0.0/bannerlord-mod-skills-v1.0.0.zip)。也可以打开 [Releases](https://github.com/likehao14-creator/bannerlord-mod-skills/releases) 查看版本与更新说明。

## 技能一览

| 技能 | 适用场景 |
| --- | --- |
| [`bannerlord-mod-bootstrap`](bannerlord-mod-bootstrap) | 创建新的 Bannerlord Mod 工作区或项目。 |
| [`bannerlord-mod-development`](bannerlord-mod-development) | 规划、开发、修复、重构与审查模组代码。 |
| [`bannerlord-mod-tweak`](bannerlord-mod-tweak) | 制作数值调整、小型功能和局部补丁。 |
| [`bannerlord-mod-conflict-audit`](bannerlord-mod-conflict-audit) | 排查单个模组的依赖、加载和运行故障。 |
| [`bannerlord-mod-compatibility-audit`](bannerlord-mod-compatibility-audit) | 审计一组模组的兼容性并维护审查记录。 |
| [`bannerlord-mod-dll-decompile`](bannerlord-mod-dll-decompile) | 只读分析模组或游戏程序集的实现与调用入口。 |

## 怎么选择

- 新建工程时使用 `bannerlord-mod-bootstrap`。
- 实现功能或修复代码时使用 `bannerlord-mod-development`。只做局部数值或行为调整时使用 `bannerlord-mod-tweak`。
- 遇到某个模组无法加载、功能无效或依赖不明时使用 `bannerlord-mod-conflict-audit`。需要系统检查整套模组组合时使用 `bannerlord-mod-compatibility-audit`。
- 需要确认 DLL 内部实现、Harmony 目标或真实调用路径时使用 `bannerlord-mod-dll-decompile`。

## 安装

将所需技能目录复制到 Codex 的技能目录中，例如：

```text
%USERPROFILE%\.codex\skills\<skill-name>\
```

每项技能至少需要包含 `SKILL.md`。如果该技能目录还带有 `references/`、`scripts/`、`assets/` 或 `agents/`，请一并复制，以保留完整功能。

## 许可与来源

技能正文由本仓库维护者编写。部分说明会引用官方文档或其他项目的公开技术资料，具体来源列在相应文件中。

本仓库尚未声明统一开源许可证。公开可见不自动授予转载、改编或再发布权限。使用或分发前，请查看对应文件中的来源说明并取得必要授权。

## 反馈

欢迎通过 GitHub Issues 提交技能错误报告、适用性问题或改进建议。请描述技能名称、使用场景和可复现的问题，避免附上存档、日志或配置中的个人信息。
