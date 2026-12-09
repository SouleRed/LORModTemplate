# Library of Ruina MOD Template

《废墟图书馆》原生 MOD 模板。使用原版 MOD 加载入口，可独立编译和部署。

## 目录结构

| 位置 | 用途 |
| --- | --- |
| `Source/ModInitializer.cs` | 读取包 ID，协调资源、本地化和 Harmony 注册。补丁按类注册，单个类的失败写入 `Assemblies/Error.txt`。 |
| `Source/Shared/Resources` | 美术、AssetBundle、音频和骰子特效类登记。 |
| `Source/Shared/Skins` | 传统工坊 `Resource/CharacterSkin` 的读取。 |
| `Source/Shared/Localization` | 本地化 XML 和自定义阵型加载。 |
| `Source/Shared/Patches` | 模板默认启用的补丁。同一个原版方法的 Prefix、Postfix 等写在同一个类内。 |
| `Source/Example` | 简单的被动、BUFF、书页与骰子脚本。示例由数据或脚本名引用后生效。 |
| `Examples/Patches` | 原模板保留的按需补丁示例，放在主工程外。需要时挑选对应补丁接入，例如外部动作音效、书籍分组或特定 UI 修复。复制前先替换其中的资源键、动作名和示例 ID。 |
| `必要程序集` | 编译引用。游戏 DLL 不随 MOD 一起部署。 |
| `MOD根目录/TESTMod` | 打包源目录。包含 `StageModInfo.xml`、`Data`、`Resource` 和 `Assemblies`。 |

## 本地化

`Assemblies/Localize` 提供简中 `cn`、繁中 `trcn`、英语 `en`、日语 `jp` 和韩语 `kr` 的 XML 结构。每种语言的 `etc/etc.xml` 中有一个可用 `TextDataModel.GetText("TESTMod_ExampleText")` 读取的示例。

首次加载和游戏语言切换共用同一个读取入口。先加载 `cn` 的条目，再由当前语言的同 ID 条目覆盖。需要回退的条目应在 `cn` 提供一份基础文本。战斗书页、核心书页、被动、书籍及接待名称会同步应用到游戏数据。

自定义阵型在初始化时读取 `Assemblies/Localize/FormationInfo.txt`。剧情可放在 `Data/StoryText/<语言>`，按当前语言、简中、根目录的顺序查找，剧情效果仍放在 `Data/StoryEffect`。

## 编译与部署

使用 PowerShell 7 和 .NET 8 或更新的 SDK。工程目标为 `net48`，通过 NuGet 还原 Krafs.Publicizer。仅编译可以执行：

```powershell
dotnet build .\Source\TESTMod.csproj -c Release
```

本地部署时关闭游戏，双击 `BuildAndDeploy.cmd` 或执行：

```powershell
.\BuildAndDeploy.ps1
```

脚本从 `Source` 下唯一的主工程读取 Release 产物路径，将 DLL 写入 MOD 的 `Assemblies` 后整体部署。源 MOD 取自 `MOD根目录` 下唯一含 `StageModInfo.xml` 的直接子目录。部署目录以源文件夹命名，覆盖同名目录前会比较两个清单的 `Workshop/ID`。

Steam 库无法自动确定时可以指定本机工坊根目录：

```powershell
.\BuildAndDeploy.ps1 -WorkshopRoot 'D:\SteamLibrary\steamapps\workshop\content\1256670'
```

模板已随 `Assemblies` 提供 Harmony、MonoMod、Mono.Cecil 和 NAudio。新引入的运行时 DLL 放在此目录，主程序集的编译产物由部署脚本生成。

## 新建 MOD 后改名

- **包 ID**在 `StageModInfo.xml` 的 `Workshop/ID` 设置，运行时初始化和部署脚本都从该字段读取。数据或脚本中的跨包引用需要使用实际 ID。
- **程序集与 C# 命名空间**可分别修改工程的 `AssemblyName`、`RootNamespace` 和源码中的显式命名空间。程序集改名后，更新 `.gitignore` 的生成 DLL 规则，并从 `Assemblies` 移走旧名主 DLL。
- **工程文件名和 MOD 文件夹名**可独立修改。部署脚本会根据实际文件名和路径定位，不需要改写脚本。改名后原安装目录仍在本机，应手动移除旧副本以免同一包被加载两次。
