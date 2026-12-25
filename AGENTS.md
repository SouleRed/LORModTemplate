# 仓库工作约定

## 仓库介绍

《废墟图书馆》原生 MOD 的工程模板，用于新建 MOD。使用原版 MOD 加载入口，不依赖 BaseMod。工程为 C# 10、.NET Framework 4.8，编译、部署和改名步骤见 [README](README.md)。

| 位置 | 职责 |
| --- | --- |
| `Source` | 主程序集工程。入口为 `ModEntry.cs`，共用补丁和皮肤读取在 `Shared`，示例脚本在 `Example`。 |
| `Examples/Patches` | 按需取用的补丁示例，不参与编译。 |
| `MOD根目录/TESTMod` | 打包源目录，包含清单、数据、资源和本地化。 |
| `必要程序集` | 编译引用，不随 MOD 整体部署。 |
| `Tools/文字支持查询` | 查询原版字体的字符覆盖。 |
| `游戏缓存参考文件及其开发文档` | 制作文档和原版反编译源码，仅供查阅。 |

## 参考资料的使用

- `工程环境_废墟图书馆MOD制作.md`：查 XML 字段、`Pid` 引用、战斗流程、常用接口和补丁选点。先按标题或关键词定位，再读相关章节。
- `decomp_all`：核对原版类、方法签名、回调时机和调用顺序。文档与反编译源码不一致时，以源码为准，并指出文档的差异。
- `decomp_all` 不存在时，从同目录的 `LibraryOfRuina_Assembly-CSharp_tmp.zip` 解压。它只供本地查阅，不修改，也不纳入版本管理。
- 压缩包只存放原版游戏的反编译源码。制作文档放在压缩包外，直接更新。
- 不收录 LoB 版的源码和文档。该版本仍在更新，需要时另行获取当前版本。

## 代码约定

- 由 XML 引用的脚本类使用原版规定的前缀，如 `DiceCardSelfAbility_`、`DiceCardAbility_`、`PassiveAbility_`、`BehaviourAction_`、`EnemyTeamStageManager_`。XML 中填写去掉前缀后的名称。
- 脚本名在所有已加载的 MOD 间共用，重名时后加载的不会登记。新 MOD 的脚本名要带自己的专属标识。
- 默认启用的 Harmony 补丁放在 `Source/Shared/Patches`，命名空间与 `BaseModPatches` 相同，否则不会注册。同一个原版方法的补丁写在同一个类内。
- 包 ID 只在 `StageModInfo.xml` 的 `Workshop/ID` 设置，代码中使用 `ModEntry.PackageId`。
- 工程通过 Publicizer 直接访问 `Assembly-CSharp` 的非公开成员，虚成员除外。

## 本地化

- 文本位于 `Assemblies/Localize` 的 `cn`、`trcn`、`en`、`jp`、`kr`。增删条目时检查五种语言的对应文件。
- 修改本地化后，用 `Tools/文字支持查询/query.py` 按对应语言检查缺字。加 `--strict` 可排除不保证生效的默认字体候选。
- `coverage.json`、`font-data.js` 和 `assets/atlases` 由 `extract.py` 生成，不手工编辑。

## 操作边界

- 部署、启动游戏、提交、推送和上传工坊，均在用户明确要求后执行。
- 反编译输出、日志和其他临时文件不纳入版本管理。
- 调整目录、入口或工具用法时，同步更新 README 和本文件。
