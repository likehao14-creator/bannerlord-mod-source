# XML数值覆盖

## 先证明数据类别支持合并

在相关模块的ModuleData按字段定位数据，再读取SubModule.xml的XmlName id、path和IncludedGameTypes。文件名、数据类别Id、对象唯一键是三件事。

对当前版本加载器核 `MBObjectManager.LoadXML`、`GetMergedXmlForManaged`、`MergeElementAttributes` 等实际路径。某些类别按元素名和UniqueAttributes（常为id）合并属性，后加载的同名属性覆盖；子节点与整体替换规则须另核，不能把一类的规则泛化到全部XML。

`_replaceWhileMerging`可能清空原属性，使用前核当前实现及对其他模组的影响。加载顺序须显式验证，而不是假定官方与社区默认顺序永远正确。

## 最小候选

优先只写目标对象与需要变更的属性，保留必要唯一键和结构。只有加载器要求完整定义时才复制完整对象，并记录来源版本。整份复制原版会带回旧值、覆盖别的模组，未来新增字段也不会自动进入旧副本。

隔离目录示例：

```text
模组源码/ExampleOverride/
  SubModule.xml
  ModuleData/override.xml
```

SubModule引用当前已核的XmlName类别与相对路径；纯数据模块可不含DLL和SubModules段。依赖Id、GameType和版本从现役官方/相邻成功模块核取，不固定抄旧模板。

## 验证

1. XML能解析、对象键唯一、引用对象存在，模块Id不重复。
2. 枚举同数据类别的其他修改者与有效加载顺序。
3. 按实际合并规则计算或测试合并后的结果；稀疏覆盖不能仅拿文件键集合与原版全量比较。
4. 每个变化都在需求内，非目标属性及子节点保持。
5. 用实际游戏场景验证读取到的新值。XML解析通过仅是结构验证。

数据是全局静态定义时通常同时影响玩家与AI。需要主体、天气、技能等运行条件时，先查现成配置/模型接口，确需逻辑再转Harmony。
