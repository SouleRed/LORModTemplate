# Library of Ruina MOD Template

《废墟图书馆》原生 MOD 模板。使用原版 MOD 加载入口，可独立编译和部署。

## 目录结构

| 位置 | 用途 |
| --- | --- |
| `Source/ModEntry.cs` | 读取包 ID，加载美术、资产包、音频、阵型和本地化，注册骰子特效与 Harmony 补丁。按补丁命名空间逐类注册，单个类的失败写入 `Assemblies/Error.txt`。 |
| `Source/Shared/Skins` | 传统工坊 `Resource/CharacterSkin` 的读取。 |
| `Source/Shared/Patches` | 模板默认启用的补丁。同一个原版方法的 Prefix、Postfix 等写在同一个类内。 |
| `Source/Example` | 简单的被动、BUFF、书页与骰子脚本。示例由数据或脚本名引用后生效。 |
| `Examples/Patches` | 原模板保留的按需补丁示例，放在主工程外。需要时将对应补丁移入 `Source/Shared/Patches`，并使用与 `BaseModPatches` 相同的命名空间。复制前先替换其中的资源键、动作名和示例 ID。 |
| `必要程序集` | 编译引用。游戏 DLL 不随 MOD 一起部署。 |
| `MOD根目录/TESTMod` | 打包源目录。包含 `StageModInfo.xml`、`Data`、`Resource` 和 `Assemblies`。 |
| `Tools/文字支持查询` | 离线查询原版字体能否显示指定文字的工具。 |
| `游戏缓存参考文件及其开发文档` | MOD 制作文档和原版游戏的反编译源码，仅供查阅，不参与编译和部署。 |

## 本地化

`Assemblies/Localize` 提供简中 `cn`、繁中 `trcn`、英语 `en`、日语 `jp` 和韩语 `kr` 的 XML 结构。每种语言的 `etc/etc.xml` 中有一个可用 `TextDataModel.GetText("TESTMod_ExampleText")` 读取的示例。

首次加载和游戏语言切换共用同一个读取入口。读取当前语言目录中的 XML。战斗书页、核心书页、被动、书籍及接待名称会同步应用到游戏数据。

自定义阵型在初始化时读取 `Data/FormationInfo.xml`。剧情可放在 `Data/StoryText/<语言>`，按当前语言、简中、根目录的顺序查找，剧情效果仍放在 `Data/StoryEffect`。

## 参考资料

`游戏缓存参考文件及其开发文档` 中包含：

| 文件 | 内容 |
| --- | --- |
| `工程环境_废墟图书馆MOD制作.md` | MOD 目录与 XML 格式、程序集工程、战斗流程和常用接口说明，直接在仓库中更新。 |
| `LibraryOfRuina_Assembly-CSharp_tmp.zip` | 原版 `Assembly-CSharp.dll` 的反编译源码，内容相对固定。 |

查阅源码前在仓库根目录解压，得到的 `decomp_all` 只留在本地，不纳入版本管理：

```powershell
Expand-Archive -LiteralPath '.\游戏缓存参考文件及其开发文档\LibraryOfRuina_Assembly-CSharp_tmp.zip' -DestinationPath '.\游戏缓存参考文件及其开发文档'
```

## 文字支持查询

原版字体没有收录的字符无法正常显示。用浏览器打开 `Tools/文字支持查询/index.html` 可以粘贴文本查看缺字和字形。命令行查询需要 Python 3.9 或更新版本，例如检查简中本地化：

```powershell
python '.\Tools\文字支持查询\query.py' --lang cn --xml '.\MOD根目录\TESTMod\Assemblies\Localize\cn' --strict
```

语言、显示位置和其他参数见[工具说明](Tools/文字支持查询/README.md)。

## 编译与部署

使用 PowerShell 7 和 .NET 8 或更新的 SDK。工程目标为 `net48`，通过 NuGet 还原 Krafs.Publicizer。仅编译可以执行：

```powershell
dotnet build .\Source\TESTMod.csproj -c Release
```

本地部署时关闭游戏，双击 `BuildAndDeploy.cmd` 或执行：

```powershell
.\BuildAndDeploy.ps1
```

脚本从 `Source` 下唯一的主工程读取 Release 产物路径，将 DLL 写入 MOD 的 `Assemblies` 后整体部署。多程序集工程可通过项目属性 `AdditionalModAssemblies` 指定要一并部署的输出。源 MOD 取自 `MOD根目录` 下唯一含 `StageModInfo.xml` 的直接子目录。部署目录以源文件夹命名，覆盖同名目录前会比较两个清单的 `Workshop/ID`。

Steam 库无法自动确定时可以指定本机工坊根目录：

```powershell
.\BuildAndDeploy.ps1 -WorkshopRoot 'D:\SteamLibrary\steamapps\workshop\content\1256670'
```

模板已随 `Assemblies` 提供 Harmony、MonoMod、Mono.Cecil 和 NAudio。新引入的运行时 DLL 放在此目录，主程序集的编译产物由部署脚本生成。

## 新建 MOD 后改名

- **包 ID**在 `StageModInfo.xml` 的 `Workshop/ID` 设置，运行时初始化和部署脚本都从该字段读取。数据或脚本中的跨包引用需要使用实际 ID。
- **程序集与 C# 命名空间**可分别修改工程的 `AssemblyName`、`RootNamespace` 和源码中的显式命名空间。程序集改名后，更新 `.gitignore` 的生成 DLL 规则，并从 `Assemblies` 移走旧名主 DLL。
- **工程文件名和 MOD 文件夹名**可独立修改。部署脚本会根据实际文件名和路径定位，不需要改写脚本。改名后原安装目录仍在本机，应手动移除旧副本以免同一包被加载两次。
