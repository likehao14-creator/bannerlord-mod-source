# 快照 增量 断点

## 输出及身份

```text
BannerlordCompatibilityReports/<environment-id>/
  snapshot.current.json
  snapshot.baseline.json
  audit-state.json
  mods/<safe-name>-<module-key>.md
  groups/<name>.md
  cross-groups/<relation-id>.md
  overall-report.md 或 change-report.md 或 scope-report.md
  cache/<input-sha>/<tool-version>/
```

仅创建适用目录。environment_id 来自解析后的绝对游戏路径；module_key 来自环境与 Modules 相对目录，不只用 ModuleId。移动目录按移除+新增处理。

snapshot 是盘点，不是语义审查。它不读启用清单/日志/存档。模块中非排除文件参与指纹，外部相关配置用 `--config-file` 登记；未登记配置是缺口。原版基线指纹包含游戏 bin 和声明官方候选，身份仍需核实。

## 命令

```text
python <skill>/scripts/audit_workspace.py discover --previous <previous-snapshot>
python <skill>/scripts/audit_workspace.py scan --game-root <game> --output <report-root>/snapshot.current.json --config-file <relevant-external-config>
python <skill>/scripts/audit_workspace.py plan --before <report-root>/snapshot.baseline.json --after <report-root>/snapshot.current.json --state <report-root>/audit-state.json
python <skill>/scripts/audit_workspace.py checkpoint --draft <report-root>/audit-state.draft.json --snapshot <report-root>/snapshot.current.json --state <report-root>/audit-state.json
```

plan 输出 JSON，不改旧状态；scan 不覆盖 baseline。外部配置不能指向日志/存档。读取失败或不稳定文件标 incomplete，不能以成功退出掩盖缺口。

## 状态契约

使用 `assets/audit-state.example.json`。schema_version/rule_version 为 1，改规则时升版。scope 为模块键列表。units 表示 mod/group/cross/overall，包含 status、snapshot_id、inputs、report、report_sha256；inputs 为模块键→指纹，报告路径相对状态目录。

status 为 pending/in_progress/complete/blocked/stale/not_applicable。complete 先满足语义标准，再用 checkpoint 校验快照/输入/报告 SHA-256；它不判断语义质量。blocked 记录 error/gap，not_applicable 有 reason。

relations 用 id、participants（模块键）、mechanisms、units 关联交互与单元。relations_complete=true 仅在当前范围已识别关系覆盖充分、无影响关系判断的动态未知时使用，不为缩小复查置 true；仍不代表未知组合已证明兼容。

## 失效与传播

1. before/after 同环境，状态对应 before；格式/规则不支持或输入不完整时扩大复查，不猜字段。
2. 比较内容、相关外部配置、原版、规则和工具，识别新增/修改/移除，不依赖版本号。
3. 变化 MOD 与全部现有画像重新筛选，comparison_pool 不受旧依赖图限制。缓存只复用未变解析。
4. 沿新旧依赖及数据/状态/事件/机制关系传递 dirty，三方关系整体失效；相关 units 与汇总 stale。移除沿旧关系传播。
5. 新增/移除或关系不完整时，全部组合/汇总过期并扩大关系复查，无须重反编译全部未变 DLL。原版/外部配置/规则/工具变化保守传播。
6. plan 转真实状态后才展示剩余有效结论。复用 unchanged 画像需重绑证据、输入和报告指纹，未完成不置 complete。
7. 每批保存状态。恢复先扫描比较；没有语义审查状态，即便两份盘点相同也重新审查。`unfinished_units` 指示继续项，不以空 diff跳过未完成单元。同快照仅复用指纹一致的结果；报告缺失/变更使对应 unit 过期。
8. 基线仅在本轮范围都有结论或明确缺口且汇总一致后更新；保留旧快照定位历史证据。部分批次不是全局完成。

checkpoint 用同目录临时文件和原子替换，异常不提交半份 JSON。缺失报告/快照不符会拒绝完成记录。不能删除旧问题掩盖失败。
