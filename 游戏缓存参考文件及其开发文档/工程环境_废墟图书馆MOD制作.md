# 废墟图书馆 MOD 开发环境说明

本文档说明《废墟图书馆》原生 MOD 接口环境下，常见的 MOD 根目录结构、XML 数据与本地化格式，以及 DLL 程序集工程中的代码组织与常见定义。

## 环境路径定位

《废墟图书馆》的 Steam AppID 为 `1256670`。游戏可能安装在任意 Steam 库中，因此工程文档、构建脚本和部署脚本不应写死盘符或 Steam 安装目录。路径定位按以下顺序进行：

1. 优先读取 Steam 为 AppID `1256670` 注册的卸载信息，从 `InstallLocation` 取得游戏根目录。
2. 若卸载注册表项不存在，则从 Steam 注册表取得 Steam 根目录，并解析 `steamapps/libraryfolders.vdf` 中登记的所有库。
3. 在各库中查找 `steamapps/appmanifest_1256670.acf`，再从清单的 `installdir` 得到游戏根目录。
4. `Managed`、`BaseMod` 等目录由游戏根目录派生；创意工坊目录在 Steam 库中按 `steamapps/workshop/content/1256670` 定位。

主要数据来源：

| 数据来源 | 读取内容 | 用途 |
|---|---|---|
| `...\Uninstall\Steam App 1256670` | `InstallLocation` | 直接取得游戏根目录 |
| `HKCU\Software\Valve\Steam` | `SteamPath` | 定位当前用户的 Steam 根目录 |
| `HKLM\SOFTWARE\WOW6432Node\Valve\Steam` | `InstallPath` | Steam 根目录的机器级备用来源 |
| `steamapps/libraryfolders.vdf` | Steam 库路径列表 | 查找游戏所在库及其他内容库 |
| `steamapps/appmanifest_1256670.acf` | `installdir` | 在指定 Steam 库中确认游戏安装目录 |

创意工坊内容目录没有独立且可靠的游戏注册表值，需要由 Steam 库路径派生。多库环境下优先检查游戏所在库，再检查其他已登记的 Steam 库。

以下 PowerShell 代码可作为构建、部署和诊断脚本的统一路径入口：

```powershell
$appId = '1256670'

$uninstallKeys = @(
    "HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\Steam App $appId",
    "HKLM:\SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall\Steam App $appId",
    "HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\Steam App $appId",
    "HKCU:\Software\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall\Steam App $appId"
)

$gameRoot = $uninstallKeys |
    Where-Object { Test-Path -LiteralPath $_ } |
    ForEach-Object { (Get-ItemProperty -LiteralPath $_).InstallLocation } |
    Where-Object { $_ -and (Test-Path -LiteralPath (Join-Path $_ 'LibraryOfRuina.exe')) } |
    Select-Object -First 1

$steamRoots = @(
    (Get-ItemProperty -LiteralPath 'HKCU:\Software\Valve\Steam' -ErrorAction SilentlyContinue).SteamPath,
    (Get-ItemProperty -LiteralPath 'HKLM:\SOFTWARE\WOW6432Node\Valve\Steam' -ErrorAction SilentlyContinue).InstallPath
) | Where-Object { $_ } | ForEach-Object { [IO.Path]::GetFullPath($_) } | Select-Object -Unique

$libraryRoots = [Collections.Generic.List[string]]::new()

if ($gameRoot) {
    $commonRoot = Split-Path -Parent $gameRoot
    $steamAppsRoot = Split-Path -Parent $commonRoot
    $inferredLibraryRoot = Split-Path -Parent $steamAppsRoot
    if ($inferredLibraryRoot -and -not $libraryRoots.Contains($inferredLibraryRoot)) {
        $libraryRoots.Add($inferredLibraryRoot)
    }
}

foreach ($steamRoot in $steamRoots) {
    if (-not $libraryRoots.Contains($steamRoot)) {
        $libraryRoots.Add($steamRoot)
    }

    $libraryFile = Join-Path $steamRoot 'steamapps\libraryfolders.vdf'
    if (Test-Path -LiteralPath $libraryFile) {
        $libraryText = Get-Content -LiteralPath $libraryFile -Raw
        $libraryPatterns = @(
            '(?m)^\s*"path"\s*"([^"]+)"',
            '(?m)^\s*"\d+"\s*"([^"]+)"'
        )
        foreach ($pattern in $libraryPatterns) {
            foreach ($match in [regex]::Matches($libraryText, $pattern)) {
                $libraryRoot = [IO.Path]::GetFullPath($match.Groups[1].Value.Replace('\\', '\'))
                if (-not $libraryRoots.Contains($libraryRoot)) {
                    $libraryRoots.Add($libraryRoot)
                }
            }
        }
    }
}

$gameLibraryRoot = $null
foreach ($libraryRoot in $libraryRoots) {
    $manifest = Join-Path $libraryRoot "steamapps\appmanifest_$appId.acf"
    if (-not (Test-Path -LiteralPath $manifest)) {
        continue
    }

    $gameLibraryRoot = $libraryRoot
    if (-not $gameRoot) {
        $manifestText = Get-Content -LiteralPath $manifest -Raw
        $installDir = [regex]::Match($manifestText, '(?m)^\s*"installdir"\s*"([^"]+)"').Groups[1].Value
        if ($installDir) {
            $gameRoot = Join-Path $libraryRoot "steamapps\common\$installDir"
        }
    }
    break
}

if (-not $gameRoot -or -not (Test-Path -LiteralPath (Join-Path $gameRoot 'LibraryOfRuina.exe'))) {
    throw '未能从 Steam 注册表和库清单定位《废墟图书馆》。'
}

$workshopCandidates = [Collections.Generic.List[string]]::new()
if ($gameLibraryRoot) {
    $workshopCandidates.Add((Join-Path $gameLibraryRoot "steamapps\workshop\content\$appId"))
}
foreach ($libraryRoot in $libraryRoots) {
    $candidate = Join-Path $libraryRoot "steamapps\workshop\content\$appId"
    if (-not $workshopCandidates.Contains($candidate)) {
        $workshopCandidates.Add($candidate)
    }
}

$workshopRoot = $workshopCandidates |
    Where-Object { Test-Path -LiteralPath $_ } |
    Select-Object -First 1

if (-not $workshopRoot -and $gameLibraryRoot) {
    $workshopRoot = Join-Path $gameLibraryRoot "steamapps\workshop\content\$appId"
}

$gameExe = Join-Path $gameRoot 'LibraryOfRuina.exe'
$managedRoot = Join-Path $gameRoot 'LibraryOfRuina_Data\Managed'
$baseModRoot = Join-Path $managedRoot 'BaseMod'

[pscustomobject]@{
    GameRoot    = $gameRoot
    GameExe     = $gameExe
    ManagedRoot = $managedRoot
    BaseModRoot = $baseModRoot
    WorkshopRoot = $workshopRoot
}
```

后续脚本统一使用这些派生变量：

| 变量 | 含义 |
|---|---|
| `$gameRoot` | 游戏根目录 |
| `$gameExe` | 游戏主程序 |
| `$managedRoot` | 游戏托管程序集目录 |
| `$baseModRoot` | BaseMod 原版 XML 与参考数据目录 |
| `$workshopRoot` | AppID `1256670` 的创意工坊 MOD 总目录 |

具体 MOD 根目录通过 `Join-Path $workshopRoot 'MOD目录名或工坊ID'` 生成，不依赖本机盘符。

---

## 一、MOD 根目录、XML 与资源结构

本章以游戏 `Assembly-CSharp.dll` 中参与 `XmlSerializer` 反序列化的数据类型为依据，并结合默认邀请编辑器和常见社区 MOD 的实际结构进行整理。原生加载器通常会忽略未映射的 XML 节点，因此 XML 能够加载不等于其中每个标签都会产生运行时效果。

下文的“推荐结构”采用偏完整的样板兼容写法，会保留三类标签：

- **有效字段**：游戏会反序列化且存在明确运行时读取逻辑。
- **默认值占位**：字段有效，但写入的值等于默认值；保留是为了方便对照游戏样板和后续编辑。
- **兼容占位**：默认邀请编辑器或社区工程经常保留，但当前版本没有相应的运行时读取逻辑；保留主要用于维持结构一致性。

推荐示例采用较完整的兼容结构。默认值占位和兼容占位可以保留，也可以在确认不需要相关编辑工具后删除；两种写法的运行时结果通常相同。

### 1. MOD 根目录的典型结构

原生接待 / 书页 / 角色类 MOD 的常见目录结构如下：

```text
某个MOD根目录
├─ StageModInfo.xml
├─ Data
│  ├─ StageInfo.xml
│  ├─ EnemyUnitInfo.xml
│  ├─ EquipPage_Enemy.xml
│  ├─ EquipPage_Librarian.xml
│  ├─ Dropbook.xml
│  ├─ CardDropTable.xml
│  ├─ CardInfo.xml
│  ├─ Deck_Enemy.xml
│  ├─ PassiveList.xml
│  ├─ BookStory.xml
│  ├─ Combat_Dialog.xml
│  ├─ StoryText
│  └─ StoryEffect
├─ Resource
│  ├─ CharacterSkin
│  ├─ CombatPageArtwork
│  ├─ MotionSound
│  ├─ StoryBgm
│  ├─ StoryBgSprite
│  └─ StoryStanding
└─ Assemblies
   ├─ ModAssembly.dll
   ├─ 其他依赖 DLL
   ├─ Localize
   │  ├─ cn
   │  ├─ en
   │  ├─ jp
   │  └─ kr
   └─ 其他由主程序集自行约定并加载的资源目录
```

各目录的常见用途：

- `StageModInfo.xml`
  - MOD 元信息与 Data 文件路径清单
- `Data`
  - 原生接待、单位、核心书页、战斗书页、被动、卡组、掉落、剧情台词等数据
- `Resource`
  - 原生资源目录，常由游戏本体直接读取
- `Assemblies`
  - DLL 程序集、依赖库、自定义本地化、自定义特效资源

其中 `Resource/CharacterSkin`、`Resource/CombatPageArtwork`、`Resource/MotionSound`、`Resource/StoryBgm`、`Resource/StoryBgSprite`、`Resource/StoryStanding` 是原生加载器认识的固定目录。社区 MOD 中常见的 `Assemblies/AB`、`Assemblies/Artwork`、`Assemblies/AudioClips`、`Assemblies/CustomEffect`、`Resource/Stage` 等目录并不是统一的原生规范，必须由对应 DLL 自行加载；不能只创建目录便期待游戏自动识别。

### 2. StageModInfo.xml 内容格式

`StageModInfo.xml` 常见格式如下：

```xml
<?xml version="1.0" encoding="utf-8"?>
<NormalInvitation xmlns:xsd="http://www.w3.org/2001/XMLSchema" xmlns:xsi="http://www.w3.org/2001/XMLSchema-instance">
  <Version>1.1</Version>
  <Workshop>
    <ID>ExampleMod</ID>
    <Title>MOD标题</Title>
    <Description>MOD描述</Description>
    <Tag>Invitation</Tag>
    <PreviewImage>预览图路径</PreviewImage>
  </Workshop>
  <InvitationFile>
    <Stage Exist="true">
      <Path>\Data\StageInfo.xml</Path>
    </Stage>
    <EnemyUnit Exist="true">
      <Path>\Data\EnemyUnitInfo.xml</Path>
    </EnemyUnit>
    <EquipPage_Enemy Exist="true">
      <Path>\Data\EquipPage_Enemy.xml</Path>
    </EquipPage_Enemy>
    <EquipPage_Librarian Exist="true">
      <Path>\Data\EquipPage_Librarian.xml</Path>
    </EquipPage_Librarian>
    <DropBook Exist="true">
      <Path>\Data\Dropbook.xml</Path>
    </DropBook>
    <CardDropTable Exist="true">
      <Path>\Data\CardDropTable.xml</Path>
    </CardDropTable>
    <CardInfo Exist="true">
      <Path>\Data\CardInfo.xml</Path>
    </CardInfo>
    <Deck Exist="true">
      <Path>\Data\Deck_Enemy.xml</Path>
    </Deck>
    <Dialog Exist="true">
      <Path>\Data\Combat_Dialog.xml</Path>
    </Dialog>
    <BookDesc Exist="true">
      <Path>\Data\BookStory.xml</Path>
    </BookDesc>
    <Passive Exist="true">
      <Path>\Data\PassiveList.xml</Path>
    </Passive>
  </InvitationFile>
</NormalInvitation>
```

字段说明：

- `Workshop/ID`
  - 包 ID
- `Workshop/Title`
  - MOD 标题
- `Workshop/Description`
  - MOD 描述
- `Workshop/Tag`
  - 工坊标签；可以为空，社区接待常填写 `Invitation`
- `Workshop/PreviewImage`
  - 工坊预览图路径；本地开发时常是绝对路径，发布后不应把它当作运行时资源路径使用
- `InvitationFile/*/@Exist`
  - 邀请编辑器记录“文件是否存在”的兼容属性。`ModContent` 加载数据时只判断对应文件节点是否为 `null`，并不读取这个布尔值；因此 `Exist="false"` 不能可靠地禁用文件
- `InvitationFile/*/Path`
  - 相对 MOD 根目录的路径；路径可指向 `Data` 下更深的子目录。加载器会先移除开头的一个 `\` 或 `/`，所以社区常见的 `\Data\...` 与 `Data\...` 都可使用

`InvitationFile` 当前数据类声明了 `Stage`、`EnemyUnit`、`EquipPage_Enemy`、`EquipPage_Librarian`、`DropBook`、`CardDropTable`、`CardInfo`、`Deck`、`Dialog`、`BookDesc`、`Passive`、`CardAbility`。不使用的项目应整个省略，不要保留 `Exist="false"` 的空节点。

`CardAbility` 是保留在数据类型中的兼容入口。对应的 `LoadAbilityText()` 未被 `ModContent` 的加载流程调用，且其路径处理不完整，因此不能作为可靠的能力描述加载方式。战斗书页能力描述通常由程序集加载结果或 DLL 自定义本地化加载器提供，`StageModInfo.xml` 一般不配置该节点。

### 3. ID、包 ID 与 `Pid` 引用规则

MOD 数据在运行时通常使用 `LorId(packageId, id)` 标识。条目自身的 `ID`/`id` 只写整数；加载器会把当前 `StageModInfo.xml` 中的 `Workshop/ID` 写入该条目的 `packageId`。

凡底层字段类型是 `LorIdXml` 的引用节点，都可以使用 `Pid`：

```xml
<!-- 省略 Pid：引用当前 MOD 的 100001 -->
<Card>100001</Card>
```

```xml
<!-- 空 Pid 与省略相同：仍引用当前 MOD -->
<Card Pid="">100001</Card>
```

```xml
<!-- 引用另一个 MOD -->
<Card Pid="OtherModPackageId">100001</Card>
```

```xml
<!-- 引用原版 -->
<Card Pid="@origin">100001</Card>
```

解析规则来自 `LorId.MakeLorId`：

| `Pid` 写法 | 最终引用 |
|---|---|
| 不写或 `Pid=""` | 当前 XML 所属 MOD |
| `Pid="某个包ID"` | 指定 MOD |
| `Pid="@origin"` | 原版数据，`packageId` 为空 |

当前原生接口中支持 `Pid` 的常见位置：

- `StageInfo/Wave/Unit`
- `StageInfo/Invitation/Book`
- `StageInfo/RewardItems/Item`
- `EquipPage_*/EquipEffect/Passive`
- `Deck_Enemy/Deck/Card`
- `CardDropTable/DropTable/Card`
- `Dropbook/BookUse/DropItem`

以下常见整数引用不是 `LorIdXml`，原生格式不接受 `Pid`：

- `EnemyUnitInfo/Enemy/BookId`：固定引用同一 MOD 的核心书页
- `EnemyUnitInfo/Enemy/DropTable/DropItem`：固定引用同一 MOD 的掉落书
- `EnemyUnitInfo/Enemy/Emotion`：原版情感卡整数 ID
- `EquipPage_*/EquipEffect/OnlyCard`：纯整数列表。原版 `BookModel` 通过无包 ID 的重载解析为原版书页；引用 MOD 书页需要由 DLL 扩展解析规则
- `EquipPage_*/EquipEffect/Card`：情感等级解锁书页结构，卡牌 ID 为原版整数 ID
- `StageInfo/Condition/Stage`：字段类型为 `int`，通过原版舞台 ID 重载查询，不支持跨包引用

`EquipPage_Enemy.xml` 和 `EquipPage_Librarian.xml` 的 `<Version>` 会影响裸写 `<Passive>` 的包解析规则：版本高于 `1.0` 时指向当前 MOD，`1.0` 及以下按原版 ID 解释。`BookXmlRoot.version` 的默认值为 `1.1`，省略节点时仍按 `1.1` 处理；显式写出可使引用语义更直观。其他 Data 根类型没有对应的 `Version` 字段，出现该节点时会被当作未知节点忽略。

### 4. Data 目录中的常见 XML

#### 4.1 `StageInfo.xml`

- 作用：
  - 接待舞台信息
- Root 类型：
  - `StageXmlRoot`
- 列表字段：
  - `list`
- 列表节点：
  - `<Stage>`

推荐结构：

```xml
<?xml version="1.0" encoding="utf-8"?>
<StageXmlRoot>
  <Stage id="1">
    <Wave>
      <Unit>101</Unit>
      <Formation>1</Formation>
      <FormationType>Default</FormationType>
      <AvailableUnit>3</AvailableUnit>
      <emotionCardList />
      <ManagerScript>ExampleStageManager</ManagerScript>
    </Wave>
    <StageType>Invitation</StageType>
    <MapInfo>ExampleMap</MapInfo>
    <FloorNum>1</FloorNum>
    <Name>示例接待</Name>
    <Chapter>7</Chapter>
    <Invitation Combine="BookRecipe">
      <Book>10001</Book>
    </Invitation>
    <Condition>
      <Level>0</Level>
    </Condition>
    <Story Condition="Start">Example_Start.xml</Story>
    <Story Condition="End">Example_End.xml</Story>
    <IsChapterLast>false</IsChapterLast>
    <StoryType>ExampleGroup</StoryType>
    <invitationtype>false</invitationtype>
  </Stage>
</StageXmlRoot>
```

常见标签：

| 标签/属性 | 含义 |
|---|---|
| `Stage/@id` | 当前 MOD 内的舞台整数 ID；必填 |
| `Wave` | 一个波次；重复书写表示多波次 |
| `Wave/Unit` | 该波次敌方单位 ID，支持 `Pid` |
| `Formation` | 阵型 ID，通常为 `1` |
| `FormationType` | `Default` 或 `AscendingOrder` |
| `AvailableUnit` | 玩家本波次最多可上阵人数 |
| `emotionCardList` | 敌方情感卡组的原版整数 ID 列表；不需要自定义时可像样板一样保留空节点 |
| `AggroScript` | `EnemyUnitAggroSetter` 脚本名；没有自定义索敌器时可省略或保留空节点 |
| `ManagerScript` | `EnemyTeamStageManager` 脚本名；没有自定义舞台管理器时可省略或保留空节点 |
| `StageType` | 通常为 `Invitation`；`Creature` 用于异想体战斗类舞台 |
| `MapInfo` | 地图资源/地图管理器标识，可重复写入候选地图 |
| `FloorNum` | 可使用楼层数 |
| `Name` | XML 内部显示名；自定义本地化通常再按舞台 ID 覆盖 |
| `Chapter` | 章节层级，影响 UI 位置及部分默认资源 |
| `Invitation/@Combine` | 邀请方式：`BookRecipe`、`BookValue` 或 `BookSpecial` |
| `Invitation/Book` | 邀请需要的书，支持 `Pid`；`BookRecipe` 时按具体书组合判断 |
| `Invitation/Value` | `BookValue` 邀请所需书籍价值 |
| `Invitation/Num` | `BookValue` 邀请所需投入数量 |
| `Condition/Level` | 图书馆等级条件 |
| `Condition/Stage` | 需要通关的原版舞台整数 ID，可重复；不支持 `Pid` |
| `Story/@Condition` | `Start`、`PrevBattle`、`End` |
| `Story` 文本 | `Data/StoryText` 与 `Data/StoryEffect` 中的剧情文件名，应包含 `.xml` 扩展名 |
| `IsChapterLast` | 是否将舞台视为章节末尾。值为 `true` 且舞台尚未通关时，后续章节区块不会显示；一般接待使用 `false` |
| `StoryType` | 剧情分组/章节显示用字符串；没有剧情时可省略 |
| `invitationtype` | 写入 `isStageFixedNormal`。对于非 `BookValue` 邀请，它决定舞台是否按普通邀请处理，并影响邀请界面的配方显示；标签名固定为小写，一般使用 `false` |
| `FloorOnly` | 只允许指定楼层，可重复 |
| `ExceptFloor` | 排除指定楼层，可重复 |
| `RewardItems/Item` | 舞台直接奖励，`Type="Equip"`（核心书页）或 `Type="Card"`（战斗书页），支持 `Pid` |

`IsChapterLast` 与 `invitationtype` 均为有效字段，完整模板显式保留其常用值 `false`。`emotionCardList`、`AggroScript`、`ManagerScript`、`Story`、`RewardItems` 等列表或字符串节点可以为空；空节点用于保持模板结构，不会添加实际数据。

#### 4.2 `EnemyUnitInfo.xml`

- 作用：
  - 敌方单位信息
- Root 类型：
  - `EnemyUnitClassRoot`
- 列表字段：
  - `list`
- 列表节点：
  - `<Enemy>`

推荐结构：

```xml
<?xml version="1.0" encoding="utf-8"?>
<EnemyUnitClassRoot>
  <Enemy ID="101">
    <Name>示例敌人</Name>
    <FaceType>Skin</FaceType>
    <NameID>-1</NameID>
    <MinHeight>170</MinHeight>
    <MaxHeight>170</MaxHeight>
    <Unknown>false</Unknown>
    <Gender>N</Gender>
    <Retreat>false</Retreat>
    <BookId>201</BookId>
    <BodyId>0</BodyId>
    <Exp>10</Exp>
    <DropBonus>0</DropBonus>
    <DropTable Level="0">
      <DropItem Prob="1">301</DropItem>
    </DropTable>
    <AiScript>ExampleEnemyAI</AiScript>
  </Enemy>
</EnemyUnitClassRoot>
```

常见标签：

| 标签/属性 | 含义 |
|---|---|
| `Enemy/@ID` | 当前 MOD 内的敌方单位 ID；必填，注意这里是大写 `ID` |
| `Name` | MOD 敌人的直接显示名 |
| `FaceType` | `Skin` 使用核心书页皮肤；`Random` 使用随机外观 |
| `NameID` | 原版角色名 ID；MOD 敌人已有 `Name` 时通常写 `-1` 或省略 |
| `MinHeight`、`MaxHeight` | 随机身高范围；两者相同即固定身高 |
| `Unknown` | 是否在接待准备 UI 隐藏单位信息 |
| `Gender` | `F`、`M`、`N`、`Creature`、`EGO` |
| `Retreat` | 是否使用撤退相关行为 |
| `BookId` | 可重复，随机选择其中一本作为敌方核心书页；只能指向当前 MOD |
| `BodyId` | 原版身体外观 ID；使用自定义核心书页皮肤时通常不参与最终外观，但默认样板和社区 MOD 常保留 `<BodyId>0</BodyId>` |
| `Exp` | 击败后经验相关数值 |
| `DropBonus` | 掉落加成 |
| `DropTable/@Level` | 该掉落表对应的情感等级 |
| `DropItem/@Prob` | 掉落权重/概率参数 |
| `DropItem` 文本 | 当前 MOD 的 `Dropbook.xml` 条目 ID，不支持 `Pid` |
| `Emotion/@Level`、`State` | 指定等级的敌方情感卡；`State` 为 `Positive` 或 `Negative` |
| `AiScript` | `EnemyUnitAI` 脚本名；不需要自定义 AI 时可省略或留空 |

`EnemyUnitClassRoot` 没有 `Version` 字段；其中的 `<Version>` 会被当作未知节点忽略，不影响敌人数据的解析。`<AiScript />`、`<BodyId>0</BodyId>`、`<Exp>0</Exp>`、`<DropBonus>0</DropBonus>` 是常见的默认值占位。

#### 4.3 `EquipPage_Enemy.xml`

- 作用：
  - 敌方核心书页
- Root 类型：
  - `BookXmlRoot`
- 列表字段：
  - `bookXmlList`
- 列表节点：
  - `<Book>`

推荐结构：

```xml
<?xml version="1.0" encoding="utf-8"?>
<BookXmlRoot>
  <Version>1.1</Version>
  <Book ID="201">
    <Name>示例敌方核心书页</Name>
    <TextId>-1</TextId>
    <BookIcon>ExampleIcon</BookIcon>
    <EquipEffect>
      <HpReduction>0</HpReduction>
      <HP>100</HP>
      <DeadLine>0</DeadLine>
      <Break>50</Break>
      <SpeedMin>2</SpeedMin>
      <Speed>7</Speed>
      <SpeedDiceNum>0</SpeedDiceNum>
      <SResist>Normal</SResist>
      <PResist>Normal</PResist>
      <HResist>Normal</HResist>
      <SBResist>Normal</SBResist>
      <PBResist>Normal</PBResist>
      <HBResist>Normal</HBResist>
      <MaxPlayPoint>4</MaxPlayPoint>
      <StartPlayPoint>4</StartPlayPoint>
      <AddedStartDraw>0</AddedStartDraw>
      <Passive>1</Passive>
      <Passive Pid="@origin">10008</Passive>
    </EquipEffect>
    <Rarity>Unique</Rarity>
    <CharacterSkin>ExampleSkin</CharacterSkin>
    <CharacterSkinType>Custom</CharacterSkinType>
    <SkinGender>N</SkinGender>
    <Chapter>7</Chapter>
    <Episode>-1</Episode>
    <RangeType>Hybrid</RangeType>
    <NotEquip>true</NotEquip>
    <RandomFace>false</RandomFace>
    <SpeedDiceNum>1</SpeedDiceNum>
    <SuccessionPossibleNumber>9</SuccessionPossibleNumber>
  </Book>
</BookXmlRoot>
```

`BookXmlRoot` 是常见 Data 根类型中实际映射 `Version` 的类型。建议显式写为 `1.1`，使裸写的 `<Passive>1</Passive>` 明确按当前 MOD 的被动解析。

常见标签：

| 标签/属性 | 含义 |
|---|---|
| `Book/@ID` | 当前 MOD 内核心书页 ID；必填 |
| `Name` | MOD 核心书页的直接名称 |
| `TextId` | 原版本地化文本 ID；MOD 书页通常写 `-1` 或省略，并用自定义本地化覆盖 |
| `BookIcon` | 故事/核心书页图标键；为空时会按 `Chapter` 选择原版章节图标 |
| `Option` | 可重复；有效值为 `None`、`Basic`、`MultiDeck`。`None` 没有额外效果，通常直接省略整个标签 |
| `Category` | 可重复；常用 `DeckFixed` 表示使用固定敌方卡组，其他值多为原版特殊体系 |
| `EquipEffect/HP`、`Break` | 体力与混乱抗性上限 |
| `HpReduction` | 初始体力上限扣减；字段有效，默认样板通常保留 `0` |
| `DeadLine` | 原版锁血下限；字段有效，不需要锁血时默认样板通常保留 `0` |
| `SpeedMin`、`Speed` | 速度骰子最小值与最大值 |
| `SResist/PResist/HResist` | 斩击/突刺/打击体力抗性 |
| `SBResist/PBResist/HBResist` | 斩击/突刺/打击混乱抗性 |
| `MaxPlayPoint` | 光芒上限；未写时默认 `3` |
| `StartPlayPoint` | 开场光芒；未写时默认 `3` |
| `AddedStartDraw` | 开场额外抽牌数 |
| `Passive` | 被动 ID，支持 `Pid`，可以重复 |
| `OnlyCard` | 专属书页整数 ID。原版 `BookModel` 使用无包 ID 的重载读取，因此默认指向原版书页；MOD 书页引用规则需由 DLL 扩展 |
| `Card/@Level`、`Emotion` | 核心书页随情感等级生成特殊书页的原版结构；仅在使用该系统时配置 |
| `Rarity` | `Common`、`Uncommon`、`Rare`、`Unique`、`Special` |
| `CharacterSkin` | `Resource/CharacterSkin` 下的皮肤目录名；可重复以随机选择 |
| `CharacterSkinType` | `Custom` 使用 MOD 皮肤，`Lor` 使用原版皮肤 |
| `SkinGender` | 皮肤性别/外观类型 |
| `Chapter`、`Episode` | 章节与篇章数据；社区终局接待常用 `Chapter=7`、`Episode=-1` |
| `RangeType` | `Melee`、`Range`、`Hybrid`，控制可装备书页类型 |
| `NotEquip` | `true` 时玩家不能正常装备该核心书页，敌方专用书页通常设为 `true` |
| `RandomFace` | 是否使用随机脸部部件；固定皮肤通常保留样板值 `false` |
| 外层 `SpeedDiceNum` | 基础速度骰子数量；真正被 `BookModel` 使用的是这里，不是 `EquipEffect` 内的同名旧字段 |
| `SuccessionPossibleNumber` | 被动槽位数量 |
| `SoundInfo` | 动作音效配置；属性为 `Motion`、`WinExternal`、`Win`、`LoseExternal`、`Lose` |

抗性从弱到强依次为 `Weak`、`Vulnerable`、`Normal`、`Endure`、`Resist`、`Immune`。`EquipEffect/SpeedDiceNum` 可以反序列化，但 `BookModel.SetOriginalSpeedNum()` 实际读取 `Book` 外层的 `SpeedDiceNum`；内层节点仅作为兼容占位，实际速度骰子数量应配置在外层节点。

#### 4.4 `EquipPage_Librarian.xml`

- 作用：
  - 可供司书使用的核心书页
- Root 类型：
  - `BookXmlRoot`
- 列表字段：
  - `bookXmlList`
- 列表节点：
  - `<Book>`

结构与 `EquipPage_Enemy.xml` 完全相同，区别只是由 `StageModInfo.xml` 的不同入口加载，并加入玩家可获得的核心书页表。推荐完整结构：

```xml
<?xml version="1.0" encoding="utf-8"?>
<BookXmlRoot>
  <Version>1.1</Version>
  <Book ID="202">
    <Name>示例玩家核心书页</Name>
    <BookIcon>ExampleIcon</BookIcon>
    <EquipEffect>
      <HpReduction>0</HpReduction>
      <HP>100</HP>
      <DeadLine>0</DeadLine>
      <Break>50</Break>
      <SpeedMin>2</SpeedMin>
      <Speed>7</Speed>
      <SpeedDiceNum>0</SpeedDiceNum>
      <SResist>Normal</SResist>
      <PResist>Normal</PResist>
      <HResist>Normal</HResist>
      <SBResist>Normal</SBResist>
      <PBResist>Normal</PBResist>
      <HBResist>Normal</HBResist>
      <MaxPlayPoint>4</MaxPlayPoint>
      <StartPlayPoint>4</StartPlayPoint>
      <AddedStartDraw>0</AddedStartDraw>
      <Passive>1</Passive>
    </EquipEffect>
    <Rarity>Unique</Rarity>
    <CharacterSkin>ExampleSkin</CharacterSkin>
    <CharacterSkinType>Custom</CharacterSkinType>
    <SkinGender>N</SkinGender>
    <Chapter>7</Chapter>
    <Episode>-1</Episode>
    <RangeType>Hybrid</RangeType>
    <NotEquip>false</NotEquip>
    <RandomFace>false</RandomFace>
    <SpeedDiceNum>1</SpeedDiceNum>
    <SuccessionPossibleNumber>9</SuccessionPossibleNumber>
  </Book>
</BookXmlRoot>
```

玩家核心书页通常把 `NotEquip` 设为 `false` 或直接省略。其余字段含义与上一节相同。

#### 4.5 `CardInfo.xml`

- 作用：
  - 战斗书页
- Root 类型：
  - `DiceCardXmlRoot`
- 列表字段：
  - `cardXmlList`
- 列表节点：
  - `<Card>`

推荐结构：

```xml
<?xml version="1.0" encoding="utf-8"?>
<DiceCardXmlRoot>
  <Card ID="100001">
    <Name>示例战斗书页</Name>
    <TextId>-1</TextId>
    <Artwork>Example.png</Artwork>
    <Rarity>Rare</Rarity>
    <Spec Range="Near" Cost="2" Affection="One" EmotionLimit="0" />
    <Script>ExampleSelfAbility</Script>
    <ScriptDesc />
    <BehaviourList>
      <Behaviour Min="4" Dice="8" Type="Atk" Detail="Slash" Motion="J" MotionDefault="N" EffectRes="ExampleSlash" Script="ExampleDiceAbility" ActionScript="ExampleAction" Desc="???" />
    </BehaviourList>
    <Chapter>7</Chapter>
    <SpecialEffect />
    <SkinChange />
    <SkinChangeType>EGO</SkinChangeType>
    <SkinHeight>0</SkinHeight>
    <MapChange />
    <Priority>0</Priority>
    <PriorityScript />
    <Category>None</Category>
    <MaxCooltimeForEgo>9</MaxCooltimeForEgo>
    <MaxNum>150</MaxNum>
  </Card>
</DiceCardXmlRoot>
```

常见标签与属性：

| 标签/属性 | 含义 |
|---|---|
| `Card/@ID` | 当前 MOD 内战斗书页 ID；必填 |
| `Name` | MOD 战斗书页名称；使用 DLL 本地化后可再覆盖 |
| `TextId` | 原版文本 ID；MOD 书页通常省略或写 `-1` |
| `Artwork` | `Resource/CombatPageArtwork` 中的图片文件名/资源名 |
| `Rarity` | `Common`、`Uncommon`、`Rare`、`Unique`、`Special` |
| `Option` | 可重复；常用 `OnlyPage`、`ExhaustOnUse`、`EGO`、`EgoPersonal`、`Personal`、`NoInventory`、`EgoChange`。没有选项时省略，`CardOption` 没有 `None` |
| `Keyword` | 卡牌检索与 UI 关键词键，可重复；没有时省略 |
| `Spec/@Range` | `Near`、`Far`、`FarArea`、`FarAreaEach`、`Special`、`Instance` |
| `Spec/@Cost` | 基础光芒费用 |
| `Spec/@Affection` | 作用范围，常用 `One`；其余为 `Team`、`All`、`Passive`、`TeamNear` |
| `Spec/@EmotionLimit` | 情感等级使用限制；普通书页通常为 `0` 或省略 |
| `Script` | `DiceCardSelfAbility_XXX` 的 `XXX`；空能力时省略或留空 |
| `ScriptDesc` | 兼容字段。`DiceCardItemModel.GetScriptDesc()` 从书页本地化表取得能力描述，不读取这里的字符串；通常保留为空 |
| `BehaviourList/Behaviour` | 按顺序定义书页骰子 |
| `Chapter` | 章节分类 |
| `Priority` | 基础 AI 选牌优先级；默认 `0` |
| `PriorityScript` | `DiceCardPriority_XXX` 的 `XXX`，用于动态计算 AI 优先级 |
| `Category` | 原版特殊体系分类；普通书页为 `None`。默认样板通常显式保留 `<Category>None</Category>` |

`Behaviour` 属性：

| 属性 | 含义 |
|---|---|
| `Min`、`Dice` | 骰子最小值与最大值 |
| `Type` | `Atk`（进攻）、`Def`（防御）、`Standby`（反击骰子） |
| `Detail` | `Slash`、`Penetrate`、`Hit`、`Guard`、`Evasion`、`None` |
| `Motion` | 角色动作枚举：斩击常用 `J`，突刺 `Z`，打击 `H`，防御 `G`，闪避 `E`，远程 `F`，特殊动作 `S1`～`S15` |
| `MotionDefault` | 非 `N` 时允许在特定结算分支改用指定默认动作；普通骰子省略即可，默认 `N` |
| `EffectRes` | `DiceAttackEffect_XXX` 的 `XXX`，即攻击节点特效资源/脚本名 |
| `Script` | `DiceCardAbility_XXX` 的 `XXX`，即骰子能力 |
| `ActionScript` | `BehaviourAction_XXX` 的 `XXX`，控制交锋动作时间轴 |
| `Desc` | 骰子数据中的旧描述字段。能力文本通常按 `Script` 从 `BattleCardAbilities` 取得；`???` 是常见占位值 |

以下字段分别对应换肤、地图切换和 EGO 数量限制等特殊系统。普通书页可保留空值或默认值：

- `SkinChange`、`SkinChangeType`（`EGO` 或 `Normal`）、`SkinHeight`：书页演出期间更换皮肤。
- `MapChange`：地图切换标识。
- `MaxCooltimeForEgo`：EGO 冷却上限，默认 `9`。
- `MaxNum`：部分特殊获取/生成流程的数量上限，默认 `150`。

`SpecialEffect` 存在于数据类中，但没有对应的运行时读取入口；`ScriptDesc` 也不是最终能力描述来源，二者属于兼容占位。`SkinChange`、`SkinChangeType`、`SkinHeight`、`MapChange`、`PriorityScript`、`MaxCooltimeForEgo`、`MaxNum` 是有效字段，空值或默认值不会改变普通书页表现。`DiceCardXmlRoot` 没有 `Version` 字段，其中的 `<Version>` 会作为未知节点被忽略。

#### 4.6 `PassiveList.xml`

- 作用：
  - 被动
- Root 类型：
  - `PassiveXmlRoot`
- 列表字段：
  - `list`
- 列表节点：
  - `<Passive>`

推荐结构：

```xml
<?xml version="1.0" encoding="utf-8"?>
<PassiveXmlRoot>
  <Passive ID="1">
    <Negative>false</Negative>
    <IsHide>false</IsHide>
    <Rarity>Unique</Rarity>
    <Lock>false</Lock>
    <CanGivePassive>true</CanGivePassive>
    <CanReceivePassive>false</CanReceivePassive>
    <InnerType>-1</InnerType>
    <Cost>4</Cost>
    <Script>Example</Script>
    <Name>示例被动</Name>
    <Desc>示例被动描述</Desc>
  </Passive>
</PassiveXmlRoot>
```

| 标签/属性 | 含义 |
|---|---|
| `Passive/@ID` | 当前 MOD 内被动 ID；必填 |
| `Level` | 旧被动等级字段，默认 `-1`；当前被动归属主要按 `Cost` 和稀有度处理，普通 MOD 可省略 |
| `Negative` | 是否按负面被动分类显示 |
| `IsHide` | 是否在被动 UI 中隐藏 |
| `Param` | 传给特定原版/自定义逻辑的整数参数，可重复；脚本不用时省略 |
| `Rarity` | 被动稀有度 |
| `Lock` | 是否锁定该被动槽位，阻止正常归属操作 |
| `CanGivePassive` | 该被动能否从本核心书页转移给其他核心书页 |
| `CanReceivePassive` | 该被动所在槽位能否在归属界面被其他被动替换；不是“该角色能否接受被动”的总开关 |
| `InnerType` | 同类被动互斥/归属判重 ID；无特殊分组时用 `-1` 或省略 |
| `Cost` | 被动归属费用 |
| `Script` | `PassiveAbility_XXX` 的 `XXX`；纯占位被动可以为空 |
| `Name`、`Desc` | MOD 内置名称与描述；可由自定义 `PassiveDesc` 本地化覆盖 |

默认样板通常会显式保留 `Negative`、`IsHide`、`Lock`、`CanGivePassive`、`CanReceivePassive`、`InnerType`、`Cost` 等字段，即使其中部分值等于默认值；推荐结构沿用这一习惯。追求精简时可以省略与默认值相同的标签。`PassiveXmlRoot` 没有 `Version` 字段。

#### 4.7 `Deck_Enemy.xml`

- 作用：
  - 敌方卡组
- Root 类型：
  - `DeckXmlRoot`
- 列表字段：
  - `deckXmlList`
- 列表节点：
  - `<Deck>`

最小结构：

```xml
<?xml version="1.0" encoding="utf-8"?>
<DeckXmlRoot>
  <Deck ID="201">
    <Card>100001</Card>
    <Card>100001</Card>
    <Card Pid="@origin">200001</Card>
  </Deck>
</DeckXmlRoot>
```

- `Deck/@ID` 通常与使用该卡组的敌方核心书页 ID 相同。
- `<Card>` 按出现次数加入卡组，允许重复，支持 `Pid`。
- 核心书页带有 `<Category>DeckFixed</Category>` 时，`BookModel` 会按核心书页 ID 查找这里的固定卡组。
- 普通敌方核心书页也会在创建敌人时按自身 `DeckId` 建立卡组；未配置条目会得到空卡组。
- `DeckXmlRoot` 没有 `Version` 字段。

#### 4.8 `Dropbook.xml`

- 作用：
  - 掉落书籍
- Root 类型：
  - `BookUseXmlRoot`
- 列表字段：
  - `bookXmlList`
- 列表节点：
  - `<BookUse>`

推荐结构：

```xml
<?xml version="1.0" encoding="utf-8"?>
<BookUseXmlRoot>
  <BookUse ID="301">
    <Text>-1</Text>
    <Name>示例敌人之书</Name>
    <TextId />
    <BookIcon>ExampleIcon</BookIcon>
    <Chapter>7</Chapter>
    <BookValue>0</BookValue>
    <EquipProb>-1</EquipProb>
    <DropItemState>Equip</DropItemState>
    <option>None</option>
    <Exp>0</Exp>
    <DropNum>8</DropNum>
    <DropItem Type="Equip">202</DropItem>
  </BookUse>
</BookUseXmlRoot>
```

| 标签/属性 | 含义 |
|---|---|
| `BookUse/@ID` | 当前 MOD 内掉落书 ID；敌人掉落表和邀请配方引用它 |
| `Text` | 原版文本 ID；MOD 掉落书通常为 `-1` 或省略 |
| `Name` | MOD 掉落书名称 |
| `TextId` | 原版通用文本键；MOD 已直接写 `Name` 时通常省略 |
| `BookIcon` | 书籍图标键；为空时按 `Chapter` 使用章节图标 |
| `Chapter`、`BookValue`、`Episode` | 章节、邀请价值与篇章分类 |
| `EquipProb` | 核心书页类奖励的基础概率。仅 `0 < 值 < 1` 时采用配置值；其他值使用默认值 `0.3`，因此样板中的 `-1` 表示默认 30% |
| `DropItemState` | 掉落状态的兼容字段；可反序列化，但当前奖励流程不读取，常见占位值为 `Equip` |
| 小写 `option` | `BookOption` 类型的兼容字段；可反序列化，但当前奖励流程不读取，常见占位值为 `None` |
| `Exp` | 掉落书经验的兼容字段；可反序列化，但当前奖励流程不读取，常见占位值为 `0` |
| `DropNum` | 燃烧书籍时抽取奖励的次数，默认 `8` |
| `DropItem/@Type` | `Equip` 表示核心书页，`Card` 表示战斗书页 |
| `DropItem/@Pid` | 目标包 ID，遵循通用 `Pid` 规则 |
| `DropItem` 文本 | 奖励条目的整数 ID |

`EquipProb` 会被 `RandomGachaGenerator.SelectRandomItem()` 读取，用于划分核心书页类奖励与战斗书页类奖励的基础概率。默认值 `0.3` 表示核心书页类占 30%、战斗书页类占 70%；随后再按奖励稀有度选择具体分组。某一类奖励不存在时，实际抽取会在剩余的有效分组间重新归一化。`DropItemState`、小写的 `option`、`Exp` 可以反序列化，但不参与当前奖励计算；它们属于邀请编辑器格式的兼容字段。`BookUseXmlRoot` 没有 `Version` 字段，其中的 `<Version>` 会作为未知节点被忽略。

#### 4.9 `CardDropTable.xml`

- 作用：
  - 战斗书页掉落表
- Root 类型：
  - `CardDropTableXmlRoot`
- 列表字段：
  - `dropTableXmlList`
- 列表节点：
  - `<DropTable>`

最小结构：

```xml
<?xml version="1.0" encoding="utf-8"?>
<CardDropTableXmlRoot>
  <DropTable ID="301">
    <Card>100001</Card>
    <Card Pid="@origin">200001</Card>
  </DropTable>
</CardDropTableXmlRoot>
```

常见标签：

| 标签/属性 | 含义 |
|---|---|
| `DropTable/@ID` | 需要与对应的 `Dropbook.xml/BookUse/@ID` 相同；加载器按该 ID 查找并合并数据 |
| `Card` | 加入对应掉落书奖励池的战斗书页，支持 `Pid`，可重复 |

`Dropbook.xml` 与 `CardDropTable.xml` 并不是两套独立奖励系统。MOD 数据加载顺序如下：

1. `Dropbook.xml/BookUse/DropItem` 先转换为该掉落书的基础 `DropItemList`。
2. 加载器使用 `BookUse/@ID` 查找同包中 ID 相同的 `CardDropTable/DropTable`。
3. 找到匹配项后，将其中每个 `<Card>` 以 `DropItemType.Card` 追加到同一个 `DropItemList`。
4. 燃烧书籍时，`RandomGachaGenerator` 从合并后的 `DropItemList` 中抽取奖励，最多抽取 `DropNum` 次；奖励池提前耗尽时会提前停止。

因此，两份文件的职责可以理解为：

| 数据位置 | 常见用途 | 是否进入最终奖励池 |
|---|---|---|
| `Dropbook.xml/DropItem Type="Equip"` | 配置核心书页奖励 | 是，直接加入 |
| `Dropbook.xml/DropItem Type="Card"` | 直接配置战斗书页奖励 | 是，直接加入 |
| `CardDropTable.xml/DropTable/Card` | 集中配置战斗书页奖励 | 是，按相同 ID 追加 |

推荐将核心书页写在 `Dropbook.xml`，战斗书页写在同 ID 的 `CardDropTable.xml`，这样结构与默认编辑器一致。直接在 `Dropbook.xml` 中写 `Type="Card"` 也有效，但同一张战斗书页不要同时写在两个位置，否则它会被重复追加到奖励列表，并可能改变抽取权重与剩余数量计算。

只有 `CardDropTable` 而没有同 ID 的 `BookUse` 时，不会凭空创建可燃烧的书籍；只有 `BookUse` 而没有同 ID 的 `DropTable` 时，则只使用其中直接声明的 `DropItem`。`CardDropTableXmlRoot` 没有 `Version` 字段。

#### 4.10 `BookStory.xml`

- 作用：
  - 书籍名称、书籍描述、书页描述等
- Root 类型：
  - `BookDescRoot`
- 列表字段：
  - `bookDescList`

最小结构：

```xml
<?xml version="1.0" encoding="utf-8"?>
<BookDescRoot>
  <bookDescList>
    <BookDesc BookID="202">
      <BookName>示例玩家核心书页</BookName>
      <TextList>
        <Desc>第一段核心书页故事。</Desc>
        <Desc>第二段核心书页故事。</Desc>
      </TextList>
      <PassiveList>
        <Passive>用于故事界面的附加文本。</Passive>
      </PassiveList>
    </BookDesc>
  </bookDescList>
</BookDescRoot>
```

- `BookDescRoot` 下必须有小写开头的 `<bookDescList>` 包装层，这是字段名本身，不是 `<BookDesc>` 的直接列表。
- `BookDesc/@BookID` 是当前 MOD 的掉落书或核心书页整数 ID；该格式没有 `Pid`。
- `BookName` 是书名。
- `TextList/Desc` 可重复，作为书籍故事正文段落。
- `PassiveList/Passive` 是书籍故事面板的附加文本列表，不会创建战斗被动；不需要时整个节点省略。

#### 4.11 `Combat_Dialog.xml`

- 作用：
  - 战斗台词
- Root 类型：
  - `BattleDialogRoot`
- 关键字段：
  - `groupName`
  - `characterList`
- 常见节点：
  - `<GroupName>`
  - `<Character>`

最小结构：

```xml
<?xml version="1.0" encoding="utf-8"?>
<BattleDialogRoot>
  <GroupName>Example</GroupName>
  <Character ID="202">
    <Type ID="START_BATTLE">
      <BattleDialog ID="0">战斗开始台词。</BattleDialog>
    </Type>
    <Type ID="BATTLE_VICTORY">
      <BattleDialog ID="0">战斗胜利台词。</BattleDialog>
    </Type>
    <Type ID="DEATH">
      <BattleDialog ID="0">死亡台词。</BattleDialog>
    </Type>
  </Character>
</BattleDialogRoot>
```

- `GroupName` 是对话分组名，可省略。
- `Character/@ID` 在 MOD 加载时会被解析为整数，并与当前 MOD 包 ID 组成核心书页 `LorId`；通常填写核心书页 ID。
- `Type/@ID` 是触发类型，常用 `START_BATTLE`、`BATTLE_VICTORY`、`DEATH`、`COLLEAGUE_DEATH`、`KILLS_OPPONENT`、`ENCOUNTERS_OPPONENT`、`SPECIAL_EVENT`。
- `BattleDialog/@ID` 是同一触发类型下的台词条目 ID，文本内容是实际台词。
- `BattleDialogRoot` 没有 `Version` 字段；空的 `Type` 和空的 `BattleDialog` 没有内容价值，可省略。

#### 4.12 字段状态速查

下表汇总完整模板中容易混淆的有效字段、默认值占位和兼容占位：

| 位置 | 标签 | 状态 | 建议 |
|---|---|---|---|
| `StageModInfo/InvitationFile/*` | `Exist` | 兼容占位；加载流程不读取其值 | 通常写 `true`；禁用文件时删除整个文件节点 |
| `StageInfo/Stage` | `IsChapterLast` | 有效字段；参与章节进度 UI 判断 | 一般接待写 `false` |
| `StageInfo/Stage` | `invitationtype` | 有效字段；参与普通邀请判断和邀请 UI | 标签名固定为小写，一般写 `false` |
| `StageInfo/Wave` | 空 `emotionCardList` | 有效字段；空列表不添加情感卡 | 默认值占位 |
| `EnemyUnitInfo/Enemy` | `BodyId`、`Exp`、`DropBonus`、空 `AiScript` | 有效字段；示例值通常不改变自定义皮肤敌人的表现 | 默认值占位 |
| `EquipPage_*/Book/EquipEffect` | 内层 `SpeedDiceNum` | 可反序列化；实际数量读取外层同名字段 | 兼容占位，通常写 `0` |
| `EquipPage_*/Book` | `HpReduction=0`、`DeadLine=0`、`RandomFace=false` | 有效字段；所列值不产生额外效果 | 默认值占位 |
| `CardInfo/Card` | `ScriptDesc` | 可反序列化；最终能力描述从本地化表取得 | 兼容占位，通常为空 |
| `CardInfo/Card` | `SpecialEffect` | 可反序列化；没有运行时读取入口 | 兼容占位，通常为空 |
| `CardInfo/Card` | 空 `SkinChange`、`MapChange`、`PriorityScript` | 有效字段；空值不触发对应功能 | 默认值占位 |
| `CardInfo/Card` | `SkinChangeType=EGO`、`SkinHeight=0`、`Category=None`、`MaxCooltimeForEgo=9`、`MaxNum=150` | 有效字段；所列值为常用默认配置 | 默认值占位 |
| `CardInfo/Behaviour` | `MotionDefault=N`、`Desc=???` | 前者是有效默认值；后者是描述兼容占位 | 可按完整结构保留 |
| `Dropbook/BookUse` | `EquipProb` | 有效字段；控制核心书页类奖励的基础概率 | `-1` 使用默认值 `0.3` |
| `Dropbook/BookUse` | `DropItemState`、小写 `option`、`Exp` | 可反序列化；当前奖励流程不读取 | 兼容占位 |
| 除 `BookXmlRoot` 外的 Data 根节点 | `Version` | 没有映射字段；作为未知节点忽略 | 兼容占位；只有核心书页 XML 的 `Version` 参与解析 |

兼容占位不会因为“未生效”而导致 XML 报错；未知节点通常会被 `XmlSerializer` 忽略。枚举字段写入无效值、标签层级错误或 XML 本身不闭合，仍可能导致整个文件反序列化失败。

### 5. Data 目录中的故事相关目录

#### 5.1 `Data/StoryText`

- 作用：保存剧情的章节、分组、场景和逐句文本。
- 根节点固定为 `ScenarioRoot`。`StageInfo/Story` 填写的是文件名，加载器会到 `StoryText` 与 `StoryEffect` 中读取同名文件。

最小可用结构：

```xml
<?xml version="1.0" encoding="utf-8"?>
<ScenarioRoot>
  <Chapter ID="-1">
    <Title>标题</Title>
  </Chapter>
  <Group>
    <GroupName>分组名</GroupName>
    <Episode>
      <EpisodeName>章节名</EpisodeName>
      <Place>
        <PlaceName>地点名</PlaceName>
        <Dialog ID="0" Model="角色资源名">
          <Teller>说话者</Teller>
          <Title>称号</Title>
          <VoiceFile>语音文件名</VoiceFile>
          <Content>台词正文</Content>
        </Dialog>
      </Place>
    </Episode>
  </Group>
</ScenarioRoot>
```

- `Chapter/@ID` 对普通 MOD 剧情通常写 `-1`；`Title` 是章节标题。
- `Group`、`Episode`、`Place`、`Dialog` 都可重复；游戏实际播放 MOD 剧情时读取首个 `Group` 的首个 `Episode`。
- `Dialog/@ID` 应从 `0` 连续排列，并与 `StoryEffect/Dialogue/@ID` 对应。
- `Dialog/@Model` 是该句使用的剧情角色资源标识；`Teller`、`Title`、`VoiceFile`、`Content` 分别是说话者、称号、语音和正文。没有语音时可省略 `VoiceFile`。
- 原生加载器直接读取 `StageInfo/Story` 指定的完整文件名，不会自动按 `cn_`、`en_`、`jp_` 前缀选择语言；多语言切换需要 DLL 自行替换文件名或文本。

#### 5.2 `Data/StoryEffect`

- 作用：保存每句台词对应的背景、滤镜、BGM、立绘和切换演出。
- 根节点固定为 `SceneEffect`，文件名必须与 `StoryText` 中对应文件相同。

```xml
<?xml version="1.0" encoding="utf-8"?>
<SceneEffect>
  <Dialogue ID="0">
    <Bg Src="背景资源名" Effect="None" />
    <Filter Src="Continue" />
    <Bgm Src="None" Effect="None" PrevBgm="Continue" />
    <CharacterList>
      <Character Name="角色资源名" Face="表情名" Body="身体名"
                 Pos="C" Emotion="NONE" Telling="true">
        <Active Effect="NORMAL" Ratio="0" />
      </Character>
    </CharacterList>
    <EffectSound>音效资源名</EffectSound>
    <BgChangeState>Default</BgChangeState>
  </Dialogue>
  <CG />
  <storyBranch>None</storyBranch>
</SceneEffect>
```

- `Dialogue/@ID` 对应同 ID 的文本 `Dialog`；列表最好与台词数量一一对应。
- `Bg/@Src`、`Filter/@Src`、`Bgm/@Src` 分别指定背景、滤镜和 BGM；`None` 表示不使用，`Continue` 表示延续前一状态。
- `Character/@Name` 是立绘资源名；`Face`、`Body` 是表情和身体变体；`Pos` 是站位；`Telling` 标记当前说话者。
- `Active`、`Deactive` 控制立绘进入与退出；`Effect` 是切换方式，`Ratio` 是演出参数。
- `EffectSound` 可重复；`BgChangeState` 控制背景切换动画。
- 空剧情仍至少需要可成功反序列化的 `ScenarioRoot` 和 `SceneEffect`。`CG`、`storyBranch` 没有需求时可保留最小默认值，也可按现有可工作的社区模板生成。

### 6. Resource 目录中的常见子目录

- `CharacterSkin`
  - 角色皮肤
- `CombatPageArtwork`
  - 战斗书页插画
- `MotionSound`
  - 动作音效
- `StoryBgm`
  - 剧情 BGM
- `StoryBgSprite`
  - 剧情背景
- `StoryStanding`
  - 剧情立绘

`Resource/CharacterSkin` 的每个一级子目录代表一套皮肤，目录名应与核心书页 `<CharacterSkin>` 一致。常见结构：

```text
Resource/CharacterSkin/ExampleSkin
├─ ModInfo.Xml
├─ Default.png
├─ Guard.png
├─ Evade.png
├─ Damaged.png
├─ Slash.png
├─ Penetrate.png
├─ Hit.png
├─ Move.png
├─ Fire.png
├─ Aim.png
└─ S1.png ... S15.png
```

`ModInfo.Xml` 的动作节点只需要写实际提供的动作，不必生成全部空槽位：

```xml
<ModInfo>
  <ClothInfo>
    <Name>ExampleSkin</Name>
    <Default>
      <Direction>Front</Direction>
      <Pivot pivot_x="0" pivot_y="-250" />
      <Head head_x="0" head_y="0" rotation="0" head_enable="False" />
    </Default>
    <Slash>
      <Direction>Front</Direction>
      <Pivot pivot_x="0" pivot_y="-250" />
      <Head head_x="0" head_y="0" rotation="0" head_enable="False" />
    </Slash>
  </ClothInfo>
</ModInfo>
```

- `Direction` 常用 `Front`。
- `Pivot/@pivot_x`、`pivot_y` 控制该动作立绘相对角色轴心的位置。
- `Head` 的 `head_x`、`head_y`、`rotation` 控制可替换头部的位置与旋转。
- `head_enable="False"` 表示使用整张立绘自身的头部，不叠加游戏捏脸头部。
- 动作节点名与皮肤动作对应：`Default`、`Guard`、`Evade`、`Damaged`、`Slash`、`Penetrate`、`Hit`、`Move`、`Fire`、`Aim`、`S1`～`S15` 等。

`Resource/CombatPageArtwork` 由原生 MOD 加载器直接扫描 `.png`、`.jpg`；`Artwork` 通常填写文件名。`Resource/MotionSound` 供核心书页 `SoundInfo` 中 `WinExternal="true"` 或 `LoseExternal="true"` 的文件名使用。

社区 MOD 中的 `Resource/Stage`、`Resource/CustomAudio`、`Assemblies/AB`、`Assemblies/AssetBundle`、`Assemblies/AudioClips`、`Assemblies/CustomEffect` 等均属于各自 DLL 的约定，不存在统一 XML 格式，应阅读该 MOD 的加载代码后再复用。

### 7. Assemblies/Localize 中的本地化 XML

本节介绍一种常见的 DLL 自定义本地化目录约定。该目录不是原生加载器仅凭路径就会自动识别的固定规范，必须由 MOD 程序集实现相应的文件扫描、反序列化和字典合并逻辑。  
常见路径形式如下：

```text
Assemblies
└─ Localize
   ├─ cn
   ├─ en
   ├─ jp
   └─ kr
```

每种语言目录下通常包含：

- `EffectTexts`
- `BattleCardAbilities`
- `BattleDialogues`
- `PassiveDesc`
- `BattlesCards`
- `Books`
- `CharactersName`
- `DropBooks`
- `StageName`
- `StoryText`
- `etc`

#### 7.1 `EffectTexts`

- 作用：
  - BUFF / BattleEffectText 文本
- Root 类型：
  - `BattleEffectTextRoot`
- 列表字段：
  - `effectTextList`

最小结构：

```xml
<?xml version="1.0" encoding="utf-8"?>
<BattleEffectTextRoot>
  <effectTextList>
    <BattleEffectText ID="KeywordID">
      <Name>KeywordName</Name>
      <Desc>KeywordDesc</Desc>
      <OnlyKeyword>false</OnlyKeyword>
    </BattleEffectText>
  </effectTextList>
</BattleEffectTextRoot>
```

`effectTextList` 包装层不能省略。`ID` 通常对应 `BattleUnitBuf.keywordId`；`Desc` 可使用 `{0}` 等格式占位符，实际参数由 BUFF 的描述接口提供。

#### 7.2 `BattleCardAbilities`

- 作用：
  - 书页效果、骰子效果描述
- Root 类型：
  - `BattleCardAbilityDescRoot`
- 列表字段：
  - `cardDescList`
- 列表节点：
  - `<BattleCardAbility>`

最小结构：

```xml
<?xml version="1.0" encoding="utf-8"?>
<BattleCardAbilityDescRoot>
  <BattleCardAbility ID="Example">
    <Desc>[使用时]效果说明</Desc>
  </BattleCardAbility>
</BattleCardAbilityDescRoot>
```

`ID` 对应能力类名去掉前缀后的部分：`DiceCardSelfAbility_Example` 与 `DiceCardAbility_Example` 都使用 `Example`。同一条目可以写多个 `<Desc>`；当前社区习惯通常把整段文本放在一个节点中。

#### 7.3 `PassiveDesc`

- 作用：
  - 被动名称与描述
- Root 类型：
  - `PassiveDescRoot`
- 列表字段：
  - `descList`
- 列表节点：
  - `<PassiveDesc>`

最小结构：

```xml
<?xml version="1.0" encoding="utf-8"?>
<PassiveDescRoot>
  <PassiveDesc ID="1">
    <Name>PassiveName</Name>
    <Desc>PassiveDesc</Desc>
  </PassiveDesc>
</PassiveDescRoot>
```

#### 7.4 `BattlesCards`

- 作用：
  - 战斗书页名称
- Root 类型：
  - `BattleCardDescRoot`
- 列表字段：
  - `cardDescList`

最小结构：

```xml
<?xml version="1.0" encoding="utf-8"?>
<BattleCardDescRoot>
  <cardDescList>
    <BattleCardDesc ID="100001">
      <LocalizedName>CardName</LocalizedName>
    </BattleCardDesc>
  </cardDescList>
</BattleCardDescRoot>
```

`cardDescList` 包装层不能省略。除 `LocalizedName` 外，原版结构还支持 `Ability` 与重复的 `Behaviour` 描述；采用能力类本地化方案时，具体能力文本通常集中放在 `BattleCardAbilities` 中。

#### 7.5 `Books`

- 作用：
  - 书籍 / 核心书页名称与描述
- Root 类型：
  - `BookDescRoot`
- 列表字段：
  - `bookDescList`

最小结构：

```xml
<?xml version="1.0" encoding="utf-8"?>
<BookDescRoot>
  <bookDescList>
    <BookDesc BookID="1">
      <BookName>BookName</BookName>
      <TextList>
        <Desc>BookDesc</Desc>
      </TextList>
    </BookDesc>
  </bookDescList>
</BookDescRoot>
```

`bookDescList` 包装层不能省略。

#### 7.6 `CharactersName`

- 作用：
  - 角色名称
- Root 类型：
  - `CharactersNameRoot`
- 列表字段：
  - `nameList`
- 列表节点：
  - `<Name>`

最小结构：

```xml
<?xml version="1.0" encoding="utf-8"?>
<CharactersNameRoot>
  <Name ID="1">CharacterName</Name>
</CharactersNameRoot>
```

#### 7.7 `DropBooks`

- 作用：
  - 掉落书名称
- Root 类型：
  - `CharactersNameRoot`
- 列表字段：
  - `nameList`
- 列表节点：
  - `<Name>`

最小结构：

```xml
<?xml version="1.0" encoding="utf-8"?>
<CharactersNameRoot>
  <Name ID="1">DropBookName</Name>
</CharactersNameRoot>
```

#### 7.8 `StageName`

- 作用：
  - 舞台名称
- Root 类型：
  - `CharactersNameRoot`
- 列表字段：
  - `nameList`
- 列表节点：
  - `<Name>`

最小结构：

```xml
<?xml version="1.0" encoding="utf-8"?>
<CharactersNameRoot>
  <Name ID="1">StageName</Name>
</CharactersNameRoot>
```

#### 7.9 `StoryText`

- 作用：
  - 剧情文本
- 格式：
  - 优先参考当前项目同目录现有文件

#### 7.10 `etc`

- 作用：
  - 通用文本键值

最小结构：

```xml
<?xml version="1.0" encoding="utf-8"?>
<localize>
  <text id="示例ID">示例文本</text>
</localize>
```

#### 7.11 `BattleDialogues`

- 作用：按语言覆盖战斗台词。
- XML 结构与 `Data/Combat_Dialog.xml` 相同。
- 不同自定义加载器可能按 `GroupName`、文件名或预设字典键合并数据；应以对应程序集的初始化代码为准。

### 8. 常见枚举与 XML 语义

#### 8.1 书页 Range

- `Near`
  - 近战
- `Far`
  - 远程
- `FarArea`
  - 清算
- `FarAreaEach`
  - 交锋
- `Special`
  - 特殊
- `Instance`
  - 装备

装备型书页的写法：

```xml
<Spec Range="Instance" Cost="0" Affection="One" />
```

#### 8.2 骰子类型

- `Atk`
  - 进攻
- `Def`
  - 防御
- `Standby`
  - 反击

#### 8.3 进攻 / 防御细分

- `Slash`
  - 斩击
- `Penetrate`
  - 突刺
- `Hit`
  - 打击
- `Guard`
  - 防御
- `Evasion`
  - 闪避

#### 8.4 骰子动作 `Motion`

- `H`：打击
- `J`：斩击
- `Z`：突刺
- `G`：防御
- `E`：闪避
- `F`：远程射击
- `N`：默认动作
- `S`、`S1`～`S15`：特殊动作槽

动作值决定角色播放的姿势；骰子的伤害类型仍由 `Detail` 决定，两者可以不同。

#### 8.5 书页与核心书页的常见枚举

- 战斗书页 `Option`：`Basic`、`OnlyPage`、`EGO`、`EgoPersonal`、`Personal`、`NoInventory`、`ExhaustOnUse`、`EgoChange`。没有选项时省略；`CardOption` 中不存在 `None`。
- 核心书页 `Rarity`：`Common`、`Uncommon`、`Rare`、`Unique`、`Special`。
- 核心书页 `Option`：`None`、`Basic`、`MultiDeck`。
- 核心书页 `Category`：`None`、`Thumb`、`Smoke1`、`Smoke2`、`TheIndex`、`RhinoUnit`、`DeckFixed`。
- 核心书页 `RangeType`：`Melee`、`Range`、`Hybrid`。
- 抗性：`Weak`、`Vulnerable`、`Normal`、`Endure`、`Resist`、`Immune`，`BookModel.GetResistRate` 对应的倍率分别为 `2`、`1.5`、`1`、`0.5`、`0.25`、`0`。
- 掉落类型 `DropItem/@Type`：`Card` 或 `Equip`。

只填写枚举中真实存在的名称。社区旧文件中的 `Original`、`Default`、把动作写成 `Slash` 等值，若不在对应字段的枚举中，可能直接导致整个 XML 文件反序列化失败。

---

## 二、DLL 程序集工程、代码结构与常见定义

### 1. DLL 工程的基本形式

当前这类 MOD 的 DLL 工程通常是：

- C# 类库工程
- 目标框架：
  - `.NET Framework 4.8`
- 输出：
  - `.dll`
- 通过 `ModInitializer` 作为入口
- 通过 Harmony 与原版程序集交互

### 2. 常见程序集引用

DLL 工程通常直接引用：

- `Assembly-CSharp.dll`
- `UnityEngine.dll`
- `UnityEngine.CoreModule.dll`
- `UnityEngine.UI.dll`
- `Unity.TextMeshPro.dll`
- `spine-unity.dll`
- `0Harmony.dll`

部分工程还会额外使用：

- `Krafs.Publicizer`
- `Mono.Cecil`
- `MonoMod.RuntimeDetour`
- `MonoMod.Utils`
- `NAudio`

#### 2.1 `Krafs.Publicizer` 的用途

[`Krafs.Publicizer`](https://github.com/krafs/Publicizer) 是一个 MSBuild 编译插件，用于让工程代码直接访问所引用 .NET 程序集中的非公开类型、字段、属性、方法和构造函数。对应的 [NuGet 包](https://www.nuget.org/packages/Krafs.Publicizer/) 也包含完整配置说明。

在《废墟图书馆》MOD 开发中，它通常用于公开 `Assembly-CSharp.dll` 的内部数据。例如：

- 直接读取或修改原版类的 `private` / `internal` 字段。
- 调用原版未公开的方法、属性或构造函数。
- 编写需要访问 `StageController`、战斗管理器、UI 或其他内部状态的工具类。
- 减少为大量私有成员分别编写反射访问代码的需要。

#### 2.2 工作原理与不会发生的事情

访问非公开成员存在两个障碍：C# 编译器拒绝编译，以及运行时可能抛出 `MemberAccessException`。Publicizer 分别处理这两层：

```text
工程引用原版 Assembly-CSharp.dll
        ↓ MSBuild 执行 Publicizer
复制引用程序集并把选中的访问修饰符改为 public
        ↓
C# 编译器使用公开化副本进行类型检查和编译
        ↓
最终 MOD DLL 写入运行时访问检查策略
        ↓ 游戏启动
仍然加载游戏原始 Assembly-CSharp.dll，但允许 MOD 访问对应非公开成员
```

默认运行时策略为：

```xml
<PropertyGroup>
  <PublicizerRuntimeStrategies>Unsafe;IgnoresAccessChecksTo</PublicizerRuntimeStrategies>
</PropertyGroup>
```

- `Unsafe`：启用适用于多数 Mono 运行时的访问方式；《废墟图书馆》使用的 Unity/Mono 环境通常依赖这一侧。
- `IgnoresAccessChecksTo`：向最终程序集加入忽略指定程序集访问检查的声明，主要覆盖其他 .NET 运行时。

没有明确原因时保留默认的两种策略即可。

Publicizer **不会**：

- 覆盖或永久修改游戏目录中的 `Assembly-CSharp.dll`。
- 要求把公开化后的 `Assembly-CSharp.dll` 部署到游戏目录。
- 自动修改原版方法逻辑或替代 Harmony Patch。
- 让错误的字段名、类型或方法签名自动兼容游戏更新。

NuGet 包是编译期工具。部署 MOD 时通常仍只部署正常的 MOD DLL 和资源，不要把 Publicizer 生成的原版程序集副本覆盖进游戏。

#### 2.3 在 Visual Studio 工程中安装

在 Visual Studio 中打开“工具 → NuGet 包管理器 → 程序包管理器控制台”，确认控制台中的默认项目是目标 DLL 工程，然后执行：

```powershell
Install-Package Krafs.Publicizer -Version 2.3.1
```

示例使用 `2.3.1`。维护已有工程时应优先保持工程已经锁定的版本；需要统一升级时，再同步修改 `.csproj`、`packages.config` 和包目录引用。

对于采用 SDK 风格或 `PackageReference` 的工程，也可以使用：

```powershell
dotnet add package Krafs.Publicizer --version 2.3.1
```

或在项目文件中配置：

```xml
<ItemGroup>
  <PackageReference Include="Krafs.Publicizer" Version="2.3.1">
    <PrivateAssets>all</PrivateAssets>
    <IncludeAssets>runtime; build; native; contentfiles; analyzers</IncludeAssets>
  </PackageReference>
</ItemGroup>
```

《废墟图书馆》常见的旧式 `.NET Framework` 工程通常使用 `packages.config`。通过 NuGet 控制台成功安装后，会自动生成或更新：

- `packages.config` 中的 `Krafs.Publicizer` 条目。
- `.csproj` 顶部的 `Krafs.Publicizer.props` 导入。
- `.csproj` 底部的 `Krafs.Publicizer.targets` 导入。
- 缺包时提示执行 NuGet 还原的检查目标。

对应结构通常类似：

```xml
<!-- packages.config -->
<package id="Krafs.Publicizer"
         version="2.3.1"
         targetFramework="net48"
         developmentDependency="true" />
```

```xml
<!-- .csproj 顶部，Microsoft.Common.props 之前 -->
<Import Project="packages\Krafs.Publicizer.2.3.1\build\Krafs.Publicizer.props"
        Condition="Exists('packages\Krafs.Publicizer.2.3.1\build\Krafs.Publicizer.props')" />

<!-- .csproj 底部，</Project> 之前 -->
<Import Project="packages\Krafs.Publicizer.2.3.1\build\Krafs.Publicizer.targets"
        Condition="Exists('packages\Krafs.Publicizer.2.3.1\build\Krafs.Publicizer.targets')" />
```

不要只把 `packages` 文件夹复制进工程而遗漏 `.csproj` 中的 `.props` / `.targets` 导入；插件没有进入 MSBuild 流程时，即使包文件存在也不会执行公开化。

#### 2.4 推荐的 `Assembly-CSharp` 配置

安装后，在 `.csproj` 的 `</Project>` 结束标签之前加入 `Publicize` 配置。当前工程采用：

```xml
<ItemGroup>
  <Publicize Include="Assembly-CSharp" IncludeVirtualMembers="false" />
</ItemGroup>
```

含义如下：

- `Assembly-CSharp` 是程序集文件名，不写 `.dll` 扩展名。
- 只公开游戏主逻辑程序集，不扩大到全部引用程序集。
- `IncludeVirtualMembers="false"` 保留虚成员的原始可见性，避免重写访问级别后产生覆写签名不匹配。

这是《废墟图书馆》MOD 工程中比 `PublicizeAll` 更稳妥的默认方案。它允许直接访问大多数内部字段和非虚方法，同时降低继承 `PassiveAbilityBase`、`BattleUnitBuf`、`DiceCardSelfAbilityBase` 等原版基类时的运行时风险。

若确实需要公开所有引用程序集，可以使用：

```xml
<PropertyGroup>
  <PublicizeAll>true</PublicizeAll>
</PropertyGroup>
```

`PublicizeAll` 与针对 `Assembly-CSharp` 的选择性配置应二选一。它会处理工程的全部引用，范围通常远大于 MOD 所需，容易增加虚成员覆写冲突、编译器生成成员重名和构建时间，因此不建议作为图书馆 MOD 的常规配置。

#### 2.5 精确公开成员

如果工程只需要少量内部成员，可以把范围限制到类型或具体成员：

```xml
<ItemGroup>
  <!-- 整个类型 -->
  <Publicize Include="Assembly-CSharp:BattleUnitModel" />

  <!-- 字段或属性 -->
  <Publicize Include="Assembly-CSharp:BattleUnitModel.someField" />

  <!-- 方法；同名重载会一起公开 -->
  <Publicize Include="Assembly-CSharp:BattleUnitModel.SomeMethod" />

  <!-- 构造函数 -->
  <Publicize Include="Assembly-CSharp:SomeType..ctor" />

  <!-- 嵌套类型成员使用 + -->
  <Publicize Include="Assembly-CSharp:OuterType+NestedType.someField" />
</ItemGroup>
```

Publicizer 不支持只指定某一个方法重载；写入方法名时会公开该名称的全部重载。

还可以通过正则表达式筛选成员：

```xml
<ItemGroup>
  <Publicize Include="Assembly-CSharp"
             MemberPattern="^BattleUnitModel\..*" />
</ItemGroup>
```

精确配置维护成本较高：原版类名、成员名或命名空间改变时需要同步修改。适合依赖成员很少的工具 DLL；大型战斗 MOD 通常采用“公开 `Assembly-CSharp`，排除虚成员”的折中方案。

#### 2.6 虚成员和编译器生成成员的风险

Publicizer 编译时使用的是“访问级别已改写”的程序集副本，运行时加载的却仍是原始程序集。假设原版有一个 `protected virtual` 属性，公开化副本会让编译器把它视为 `public virtual`；MOD 再以 `public override` 覆写时，运行时原版基类成员依然是 `protected virtual`，访问级别不一致可能直接抛错。

因此建议：

```xml
<Publicize Include="Assembly-CSharp" IncludeVirtualMembers="false" />
```

如需公开整个程序集但排除少量特殊成员，也可以使用：

```xml
<ItemGroup>
  <Publicize Include="Assembly-CSharp" />
  <DoNotPublicize Include="Assembly-CSharp:SomeType.SomeVirtualMember" />
</ItemGroup>
```

自动属性、事件和匿名状态机等编译器生成成员也可能在全部公开后发生名称冲突。遇到这类编译错误时可以使用：

```xml
<ItemGroup>
  <Publicize Include="Assembly-CSharp"
             IncludeVirtualMembers="false"
             IncludeCompilerGeneratedMembers="false" />
</ItemGroup>
```

即使全局排除了虚成员或编译器生成成员，仍可再用一条精确 `Publicize` 显式开放确实需要的个别成员。

#### 2.7 Publicizer、反射与 Harmony 的区别

| 工具 | 主要用途 | 是否改变原版执行流程 | 常见代价 |
|---|---|---|---|
| Publicizer | 让自己的 C# 代码直接访问原版非公开成员 | 否 | 依赖成员名称和程序集版本；虚成员需谨慎 |
| 反射 / `AccessTools` | 在运行时按名称读取、调用非公开成员 | 否 | 字符串查找、类型转换、运行时错误与一定调用开销 |
| Harmony | Prefix、Postfix、Transpiler 等方式拦截或改写原版方法 | 是 | 与其他 Patch 的顺序、兼容性和原版 IL 结构相关 |

选择原则：

- 原版已经有合适回调，只是需要读取私有状态：优先考虑 Publicizer。
- 只偶尔读取一个私有成员，或不能修改工程构建配置：可以使用 `AccessTools` / 反射。
- 必须改变原版方法的参数、返回值、分支或调用顺序：使用 Harmony；Publicizer 无法代替 Patch。
- 即使安装了 Publicizer，也应优先使用原版公开接口。直接依赖私有字段会更容易受游戏版本或其他框架重构影响。

#### 2.8 构建验证与故障排查

安装和配置后，可用一段直接访问已知非公开成员的代码进行编译验证。若仍提示“由于保护级别而无法访问”，依次检查：

1. NuGet 控制台的默认项目是否正确。
2. `packages.config` 或 `PackageReference` 是否包含 `Krafs.Publicizer`。
3. `.csproj` 是否导入相同版本的 `.props` 与 `.targets`。
4. `<Publicize Include="Assembly-CSharp" ... />` 是否位于 `<Project>` 内部。
5. 工程是否真的引用名为 `Assembly-CSharp.dll` 的程序集。
6. 是否执行了 NuGet“还原程序包”，并重新加载或重建工程。
7. 成员是否是被 `IncludeVirtualMembers="false"` 排除的虚成员。

Publicizer 会把诊断信息写入 MSBuild 输出，也可以配置独立日志：

```xml
<PropertyGroup>
  <PublicizerLogFilePath>Publicizer.log</PublicizerLogFilePath>
</PropertyGroup>
```

若怀疑缓存仍在使用旧程序集，可让“清理解决方案”同时清除 Publicizer 缓存：

```xml
<PropertyGroup>
  <PublicizerClearCacheOnClean>true</PublicizerClearCacheOnClean>
</PropertyGroup>
```

完成排查后可以移除这两项诊断配置。不要通过把公开化后的 `Assembly-CSharp.dll` 复制到游戏目录来解决编译问题；那会改变游戏本体并带来更严重的程序集不一致。

### 3. DLL 入口

入口类常见形式：

```csharp
public class 某个Mod_ModInitializer : ModInitializer
{
    public override void OnInitializeMod()
    {
    }
}
```

入口中常见工作：

- 读取 AssetBundle 或其他自定义资源
- 注册骰子特效类型
- 加载自定义本地化
- `Harmony.PatchAll()`

### 4. 常见代码类命名

原版与当前工程常见命名约定如下：

- 书页自能力：
  - `DiceCardSelfAbility_XXX`
- 骰子能力：
  - `DiceCardAbility_XXX`
- 被动：
  - `PassiveAbility_XXX`
- 单位 BUFF：
  - `BattleUnitBuf_XXX`
- 书页 / 骰子 BUFF：
  - `BattleDiceCardBuf_XXX`
- 攻击特效：
  - `DiceAttackEffect_XXX`
- 动作组：
  - `BehaviourAction_XXX`
- 接待管理器：
  - `EnemyTeamStageManager_XXX`

### 5. 理解程序集时最重要的对象层级

原版战斗代码不是由一个“角色类”或“卡牌类”包办全部功能，而是将静态数据、运行时模型、功能明细对象和表现对象分开管理。实现效果前应先确定要修改的是哪一层。

```text
XML 静态数据
├─ StageClassInfo / StageWaveInfo       接待与波次定义
├─ BookXmlInfo / PassiveXmlInfo         核心书页与被动定义
└─ DiceCardXmlInfo / DiceBehaviour      战斗书页与骰子定义
             │
             ▼ 创建运行时对象
BattleUnitModel                         战斗单位总模型
├─ equipment / BookModel                当前核心书页
├─ passiveDetail                        被动实例管理
├─ bufListDetail                        单位 BUFF 管理
├─ allyCardDetail                       牌库、手牌、弃牌区
├─ cardSlotDetail                       光芒与已配置书页
├─ breakDetail                          混乱值与混乱状态
├─ emotionDetail                        情感硬币、情感等级、异想体书页
└─ view / BattleUnitView                角色外观与演出表现
             │
             ▼ 书页被配置并执行
BattleDiceCardModel                     牌库/手牌中的一张书页
BattlePlayingCardDataInUnitModel        本幕已配置、正在执行的书页实例
└─ BattleDiceBehavior                   其中一颗运行时骰子
   └─ DiceCardAbilityBase               该骰子的能力实例
```

几个最容易混淆的区别：

- `DiceCardXmlInfo` 是从 XML 读取的静态定义，不代表某个角色手中的具体书页。
- `BattleDiceCardModel` 是牌库、手牌或弃牌区中的具体书页，可保存当前费用、书页 BUFF、是否临时、是否待消耗等运行时状态。
- `BattlePlayingCardDataInUnitModel` 是书页配置到速度骰子后生成的“本次使用实例”，其中保存使用者、目标、目标速度骰子、书页自能力、当前骰子与骰子队列。
- `BattleDiceBehavior` 是本次使用中的单颗骰子，骰子点数、威力、伤害加成、能力列表都在这一层结算。
- `BattleUnitModel` 保存战斗逻辑；`BattleUnitView` 和 `CharacterAppearance` 负责模型、动作、朝向、皮肤和特效表现。不要用表现对象代替逻辑对象保存战斗状态。

#### 5.1 静态定义、运行时实例与结果记录

同一张书页或同一个被动在不同阶段会对应不同对象。下面按生命周期整理常见数据：

| 生命周期 | 主要对象 | 数据含义 |
|---|---|---|
| MOD 加载后长期存在 | `DiceCardXmlInfo`、`DiceBehaviour`、`BookXmlInfo`、`PassiveXmlInfo` | XML 反序列化得到的模板；不应在战斗中直接修改共享模板 |
| 单位创建至离场 | `BattleUnitModel`、`BookModel`、`PassiveAbilityBase`、`BattleUnitBuf` | 单位当前的体力、被动、BUFF、牌区和其他战斗状态 |
| 一张书页进入牌区至被移除 | `BattleDiceCardModel`、`BattleDiceCardBuf` | 某张具体书页的费用、临时状态、书页 BUFF 与所在牌区 |
| 本幕配置书页至行动结束 | `BattlePlayingCardDataInUnitModel`、`DiceCardSelfAbilityBase` | 这一次使用的使用者、目标、速度骰槽、自能力和待处理骰子队列 |
| 单颗骰子创建至被消费 | `BattleDiceBehavior`、`DiceCardAbilityBase` | 本颗骰子的投掷结果、威力、点数范围、伤害修正和能力实例 |
| 一次拼点或单方面攻击的演出结束前 | `BattleCardTotalResult`、`BattleCardBehaviourResult`、`DiceBehaviourResultData` | 已完成逻辑结算后留下的点数、胜负、伤害、BUFF 与演出事件快照 |

由 XML 生成运行时对象时，原版通常会复制骰子定义并创建相应能力实例。因而：

- 修改某个 `BattleDiceBehavior` 只影响本次使用中的该颗骰子。
- 修改某个 `BattleDiceCardModel` 可影响这一张具体书页，但不会自动改动同 ID 的其他书页。
- 修改 `DiceCardXmlInfo` 或其中的 `DiceBehaviour` 可能污染之后创建的所有实例；除非明确需要全局改表，否则不要把它当作临时状态容器。
- `PassiveAbilityBase`、`BattleUnitBuf`、`DiceCardSelfAbilityBase` 和 `DiceCardAbilityBase` 都是有持有者或上下文的实例，不要把本应属于实例的可变战斗数据写入 `static` 字段。

### 6. 舞台、波次与每幕流程控制

#### 6.1 `StageController`

`StageController : Singleton<StageController>` 是战斗舞台的总流程控制器，也是定位“某个效果究竟在哪个阶段执行”的首要入口。

常用访问方式：

```csharp
StageController stage = Singleton<StageController>.Instance;
StageController.StagePhase phase = stage.Phase;
```

主要职责：

- 初始化接待、异想体战斗与特殊舞台：`InitStageByInvitation`、`InitStageByCreature` 等。
- 开始、结束和清理战斗：`StartBattle`、`CheckEndBattle`、`EndBattle`、`ClearBattle`。
- 切换波次并创建单位：`SetCurrentWave`、`AddNewUnit`、`RemoveUnit`。
- 推进每幕的选牌、行动排序、群攻、拼点、单方面攻击和幕结束流程。
- 保存当前舞台模型、当前波次模型、当前楼层模型和双方已配置书页。
- 调用 `EnemyTeamStageManager`、单位生命周期回调、镜头与地图切换。

`StageController.StagePhase` 是判断当前操作时机最可靠的总阶段枚举。常见阶段可按用途理解为：

- 幕开始：`RoundStartPhase_UI`、`RoundStartPhase_System`
- 速度骰子与抽牌：`SortUnitPhase`、`DrawCardPhase`
- 敌方/玩家选牌：`ApplyEnemyCardPhase`、`ApplyLibrarianCardPhase`
- 整理已配置书页：`ArrangeEquippedCards`
- 战斗开始效果：`ActivateStartBattleEffect`、`WaitStartBattleEffect`
- 选取下一项行动：`SetCurrentDiceAction`
- 群体攻击：`CheckFarAreaPlay`、`ExecuteFarAreaPlay`、`EndFarAreaPlay`
- 拼点：`ExecuteParrying`、`EndParrying`
- 单方面攻击：`MoveUnits`、`WaitUnitsArrive`、`ExecuteOneSideAction`、`EndOneSideAction`
- 幕结束：`RoundEndPhase`、`RoundEndPhase_two`
- 战斗结束：`EndBattle`、`EndBattle2`

这些阶段是状态机的一部分，不应根据枚举声明顺序推断实际执行顺序；要确认精确时机时，应查看 `StageController.OnFixedUpdate`、对应阶段处理方法以及为 `_phase` / `phase` 赋值的位置。

#### 6.2 舞台数据与波次对象

- `StageModel`
  - 当前整场接待的运行时数据。
  - 可由 `StageController.GetStageModel()` 获取。
- `StageWaveModel`
  - 当前波次数据，可由 `StageController.GetCurrentWaveModel()` 获取。
- `StageLibraryFloorModel`
  - 当前出战楼层与司书数据，可由 `StageController.GetCurrentStageFloorModel()` 获取。
- `BattleTeamModel`
  - 战斗中的阵营级状态。
- `EmotionBattleTeamModel`
  - 阵营情感等级、情感硬币和异想体书页选择相关状态。
- `UnitBattleDataModel`
  - 单位跨越部分战斗流程保存的数据来源；`BattleUnitModel.UnitData` 指向它。

#### 6.3 `EnemyTeamStageManager`

`EnemyTeamStageManager` 是 XML 中 `<ManagerScript>` 对应的接待脚本基类，适合编写“整场敌方共享”的首领机制和特殊胜负条件。

常用覆写：

- `OnWaveStart()`：每个波次开始。
- `OnRoundStart()` / `OnRoundStart_After()`：每幕开始前后。
- `OnRoundEndTheLast()`：幕结束的后段。
- `OnAllEnemyEquipCard()`：敌方全部完成配牌后。
- `IsStageFinishable()`：是否允许舞台结束。
- `CanExitRoundEndPhase()`：是否允许退出幕结束阶段。
- `BlockEnemyAggroChange()`：是否禁止敌方目标改变。
- `HideEnemyTarget()` / `IsHideDiceAbilityInfo()`：隐藏目标或骰子能力信息。
- `OnStageClear()` / `OnEndBattle()`：舞台清算。

此类管理“舞台规则”，不要把只属于单个角色的状态放在这里；单体机制通常应放入被动或 BUFF。

#### 6.4 一幕战斗的正常主流程

忽略教程、特殊地图、剧情和强制转阶段等旁路后，普通一幕可按下面的主线理解：

```text
RoundStartPhase_UI
├─ 播放幕开始 UI
├─ 单位 OnRoundStartOnlyUI
└─ cardSlotDetail.OnRoundStart
        ↓
RoundStartPhase_System
├─ EnemyTeamStageManager.OnRoundStart
├─ 单位 OnRoundStart_ignoreDead
├─ 存活单位 OnRoundStart_before
├─ 存活单位 OnRoundStart_after
├─ EnemyTeamStageManager.OnRoundStart_After
└─ 单位 OnRoundStart_speedDice
        ↓
SortUnitPhase
├─ RollSpeedDice
└─ AfterRollSpeedDice
        ↓
DrawCardPhase
├─ 默认抽牌与情感等级抽牌修正
└─ 单位 OnDrawCard
        ↓
ApplyEnemyCardPhase → ApplyLibrarianCardPhase
├─ 敌方 AI 配置书页
└─ 玩家配置书页与目标
        ↓
ArrangeEquippedCards
├─ 汇总本幕所有 BattlePlayingCardDataInUnitModel
├─ 按远程优先、速度值和槽位等规则排序
└─ 检查书页要求的地图切换
        ↓
ActivateStartBattleEffect
├─ 书页 OnStartBattle
├─ 单位 OnStartBattle
├─ 将 Standby 骰子加入 keepCard
└─ 书页 OnStartBattleAfterCreateBehaviour
        ↓
行动循环
├─ 优先检查并执行 FarArea / FarAreaEach
├─ 为各单位确定 currentDiceAction
├─ 移动并选择当前最高优先级的行动者
├─ 相互指向或遇到 keepCard → 拼点
└─ 没有可对抗骰子 → 单方面攻击
        ↓
逻辑结算 → 结果记录 → 演出播放 → 返回行动循环
        ↓ 所有书页处理完毕
RoundEndPhase
├─ OnRoundEnd_before
├─ OnRoundEnd
├─ 情感等级与队伍状态更新
├─ OnRoundEnd_after
├─ 返回站位、选择异想体书页、清理本幕配置
├─ EnemyTeamStageManager.OnRoundEndTheLast
├─ OnRoundEndTheLast / OnRoundEndTheLast_ignoreDead
└─ 清理已销毁被动并进入下一幕
```

这是一条用于定位代码的主干，而不是所有接待都严格执行的唯一序列。强制结束一幕、角色死亡、混乱、特殊地图效果、装备书页、EGO、群攻和接待管理器都可能插入、等待或提前结束其中某些阶段。

#### 6.5 逻辑结算与演出播放相互分离

普通拼点和单方面攻击采用“先完成逻辑，后消费结果进行演出”的结构。以一次普通行动为例：

```text
StageController 选择交互双方
        ↓
BattleParryingManager / BattleOneSidePlayManager
├─ 创建双方 BattleCardTotalResult
├─ 绑定到 BattleUnitModel.battleCardResultLog
├─ 依次处理每颗骰子的投掷、胜负、伤害和能力回调
├─ HP、混乱值、BUFF、光芒等真实战斗状态在这里已经改变
└─ 把每颗骰子的结果写成 BattleCardBehaviourResult
        ↓
StageController.OnEndParrying / OnEndOneSideAction
├─ 移除或整理已使用书页
├─ 应用行动中追加的书页
└─ 进入 EndParrying / EndOneSideAction
        ↓
RencounterManager.StartRencounter
├─ 从双方 battleCardResultLog 取得 BehaviourResultQueue
├─ 按记录播放掷骰 UI、动作、受击、特效、声音和数值变化表现
└─ 演出结束后 StageController 才选择下一项行动
```

因此画面中角色尚未挥刀时，目标的逻辑 HP 可能已经降低，BUFF 也可能已经施加。`BattleCardTotalResult` 及其中的行为结果是本次逻辑结算留下的演出记录，不是演出阶段重新计算伤害的依据。

这项分离会直接影响 MOD 写法：

- 唯一且必须准确执行的战斗效果，应写在能力、被动、BUFF或结算管理器的逻辑回调中。
- `MovingAction` 的事件、攻击特效动画事件以及 `BattleCardTotalResult` 保存的演出委托适合播放声音、滤镜和纯表现，不适合承担唯一的伤害或永久状态修改。
- 自动战斗、跳过演出、动作提前结束或特效对象销毁，都不应改变已经完成的逻辑结果。
- `battleCardResultLog` 会在下一次相关交互开始时被新的结果对象替换；需要跨行动保存的数据应放在单位、被动、BUFF或书页实例中。

### 7. 单位实例与单位检索

#### 7.1 `BattleUnitModel`

`BattleUnitModel` 是战斗角色的核心逻辑对象。绝大多数被动、BUFF、书页和骰子能力中的 `owner`、`target` 最终都是该类型。

重要成员：

- `faction`、`index`：阵营与场上索引。
- `hp`、`breakDetail`：体力与混乱状态。
- `Book`、`equipment`：核心书页与装备数据。
- `passiveDetail`：被动实例管理器。
- `bufListDetail`：单位 BUFF 管理器。
- `allyCardDetail`：牌库、手牌、弃牌区和使用区。
- `cardSlotDetail`：光芒、速度骰子槽位和本幕已配置书页。
- `emotionDetail`：单位情感硬币、情感等级和异想体书页效果。
- `speedDiceResult`：本幕速度骰子结果。
- `currentDiceAction`：当前正在执行的书页实例。
- `view`：对应的 `BattleUnitView`。

高频方法按功能分类：

- 生命周期：`OnCreated`、`OnWaveStart`、`OnRoundStart_before`、`OnRoundStart_after`、`OnRoundEnd`、`OnRoundEndTheLast`。
- 书页：`OnUseCard`、`SpendCardAndCost`、`OnDestroyCard`。
- 骰子：`BeforeRollDice`、`OnRollDice`、`BeforeGiveDamage`、`AfterDiceAction`。
- 拼点：`OnParryingStart`、`OnWinParrying`、`OnLoseParrying`、`OnDrawParrying`、`OnEndParrying`。
- 命中：`OnSucceedAttack`、`OnSucceedAreaAttack`、`OnTakeDamageByAttack`。
- 生存：`TakeDamage`、`LoseHp`、`RecoverHP`、`Die`。
- 速度骰子：`RollSpeedDice`、`GetSpeed`、`GetSpeedDiceResult`。

`BattleUnitModel` 的这些方法经常不是最终效果的唯一实现，而是将同一事件继续分发到被动、BUFF、书页能力、情感书页等子系统。准备做 Harmony Patch 时，应先检查方法内部是否已有更窄、更稳定的回调入口。

#### 7.2 `BattleObjectManager`

`BattleObjectManager.instance` 管理当前战斗中注册的全部单位，是检索友军、敌人和随机目标的常用入口。

常用方法：

```csharp
List<BattleUnitModel> allies = BattleObjectManager.instance.GetAliveList(owner.faction);
List<BattleUnitModel> enemies = BattleObjectManager.instance.GetAliveList_opponent(owner.faction);
BattleUnitModel unit = BattleObjectManager.instance.GetUnitWithIndex(faction, index);
```

还可使用：

- `GetList()` / `GetList(Faction)`：包含已注册单位的列表。
- `GetAliveList(bool includeKnockout)`：获取存活单位，并可决定是否包含击晕单位。
- `GetAliveListWithAvailable(Faction)`：获取当前可用单位。
- `GetFriendlyAllList(Faction)`：同阵营单位。
- `GetRandomTarget(Faction)`、`GetNearRandomTarget`：目标选择。

“存活”“可行动”“可选为目标”不是同一个条件。编写群体效果时，应根据语义决定调用 `GetList`、`GetAliveList`，还是再判断 `IsTargetable` / `IsActionable`，不要一律使用同一种列表。

### 8. 核心书页、被动与动态被动实例

#### 8.1 `BookModel`

`BookModel` 是核心书页的运行时模型。角色当前核心书页通常通过 `unit.Book` 获取。核心书页负责基础属性、抗性、被动列表、专属书页和皮肤等数据来源。

#### 8.2 `PassiveAbilityBase`

所有普通被动脚本的基类。实例通过 `Init(BattleUnitModel self)` 绑定持有者，常用字段包括 `owner`、`id`、`name`、`desc`、`isActiavted`、`destroyed`。

常用回调分组：

- 创建与战斗：`OnUnitCreated`、`OnCreated`、`OnWaveStart`、`OnBattleEnd`。
- 每幕：`OnRoundStart`、`OnRoundStartAfter`、`OnRoundEnd_before`、`OnRoundEnd`、`OnRoundEndTheLast`。
- 速度骰子与属性：`SpeedDiceNumAdder`、`GetSpeedDiceAdder`、`GetMaxHpBonus`、`GetMaxBpBonus`。
- 使用书页：`OnStartBattle`、`OnUseCard`、`OnDestroyCard`。
- 骰子与拼点：`BeforeRollDice`、`OnRollDice`、`ChangeDiceResult`、`OnWinParrying`、`OnLoseParrying`、`OnDrawParrying`。
- 伤害：`BeforeGiveDamage`、`AfterGiveDamage`、`GetDamageReduction`、`GetBreakDamageReductionAll`、`ChangeDamage`。
- 生存与目标：`GetMinHp`、`IsImmortal`、`IsTargetable`、`IsActionable`。
- BUFF：`CanAddBuf`、`OnAddKeywordBufByCard`、`OnGiveKeywordBufByCard`。

被动钩子的返回值通常会由 `BattleUnitPassiveDetail` 汇总；具体是求和、相乘、取最值还是任一为真，应查看对应的汇总方法，不能仅凭方法名推断。

#### 8.3 `BattleUnitPassiveDetail`

`unit.passiveDetail` 保存并调用单位的全部被动实例。

- `PassiveList`：当前正式生效的被动列表。
- `ReadyPassiveList`：动态添加、等待并入正式列表的被动。
- `Init()`：从饰品和核心书页创建初始被动并绑定单位。
- `AddPassive(PassiveAbilityBase)` / `AddPassive(LorId)`：动态添加被动。
- `HasPassive<T>()`：检查正式列表中的类型。
- `DestroyPassive`、`RemovePassive`：标记销毁并移除被动。

需要特别注意：原版 `AddPassive` 会把新被动加入 `_readyPassiveList`，并立刻调用 `Init`；`BattleUnitPassiveDetail.OnCreated()` 才会把待处理被动并入 `_passiveList` 并调用其 `OnCreated()`。因此，临时动态被动是否立刻参与某个汇总钩子，取决于添加时机和后续是否执行了 `OnCreated`。实现“装备书页立刻激活隐藏被动”等效果时必须检查这一点。

#### 8.4 被动 XML 与运行时被动的关系

`PassiveXmlInfo` 保存 ID、名称文本、描述文本、费用、稀有度和可否转移等定义；它本身不执行战斗效果。单位初始化被动时，`BattleUnitPassiveDetail` 根据被动 ID 查找脚本类型并创建 `PassiveAbilityBase` 实例，再通过 `Init(owner)` 绑定持有者。

```text
PassiveList.xml 中的 Passive ID
        ↓ 查找 PassiveXmlInfo
核心书页自带 / 被动归属 / 代码动态添加
        ↓ 创建脚本实例
PassiveAbility_XXX : PassiveAbilityBase
        ↓ Init(BattleUnitModel)
BattleUnitPassiveDetail 管理并分发事件
```

被动的 `id` 决定其数据和本地化来源，脚本类型决定实际逻辑。隐藏被动仍然可以正常参与回调；`isHide` 只影响是否显示。`disabled`、`destroyed` 与从列表中移除也不是同一状态，读取被动时应确认调用方是否只遍历已激活实例。

### 9. BUFF 管理

#### 9.1 `BattleUnitBuf`

`BattleUnitBuf` 是挂在单位上的状态基类，常用字段和属性包括：

- `_owner` / `owner`：持有该 BUFF 的单位。
- `stack`：层数。
- `bufType`：原版关键词类型；自定义 BUFF 通常为 `KeywordBuf.None`。
- `keywordId`、`keywordIconId`：本地化和图标 ID。
- `positiveType`：正面、负面或中性分类。
- `independentBufIcon`：是否作为独立图标，不按关键词合并。
- `paramInBufDesc`、`GetAddTextData()`：描述参数与追加文本。

常用回调与被动相似，包括 `OnRoundStart`、`OnRoundEnd`、`BeforeRollDice`、`OnRollDice`、`BeforeGiveDamage`、`OnSuccessAttack`、`OnWinParrying`、`OnTakeDamageByAttack`、`OnUseCard` 等。

销毁应调用 `Destroy()`。原版管理器会在若干生命周期节点调用 `CheckDestroyedBuf()` 清理已标记对象；只把 `stack` 改为 0 并不一定会自动销毁自定义 BUFF，除非该类自身明确处理。

#### 9.2 `BattleUnitBufListDetail`

`unit.bufListDetail` 是单位 BUFF 的实际容器和事件分发器。内部主要有三套列表：

- `_bufList`：当前已经激活的 BUFF。
- `_readyBufList`：下一幕开始时并入当前列表。
- `_readyReadyBufList`：下下幕使用；下一幕开始时先移动到 `_readyBufList`。

公开检索方法：

- `GetActivatedBufList()`、`GetActivatedBuf<T>()`、`GetActivatedBuf(KeywordBuf)`。
- `GetReadyBufList()`、`GetReadyBuf<T>()`、`GetReadyBuf(KeywordBuf)`。
- `GetReadyReadyBufList()`。
- `GetKewordBufStack()` / `GetKewordBufAllStack()`：原版方法名中的 `Keword` 就是如此拼写。

公开添加方法：

- `AddBuf`：添加当前生效的 BUFF。
- `AddReadyBuf`：加入下一幕列表。
- `AddReadyReadyBuf`：加入下下幕列表。
- `AddKeywordBufThisRoundByCard`：由书页在本幕施加原版关键词。
- `AddKeywordBufByCard`：由书页向下一幕施加原版关键词。
- `AddKeywordBufThisRoundByEtc` / `AddKeywordBufByEtc`：非书页来源版本。

`OnRoundStart()` 会先把 `_readyBufList` 合并到当前列表，再把 `_readyReadyBufList` 推进为下一幕列表，最后调用当前 BUFF 的 `OnRoundStart()`。因此“下一幕施加”与“当前幕添加后在下次幕开始执行回调”并不是完全相同的概念。

通过“书页”与“其他来源”施加关键词会经过不同的修正链。若效果应受施加量增减、免疫或被动影响，应优先使用语义匹配的原版接口，不要直接操作列表或层数。

#### 9.3 `BattleDiceCardBuf`

`BattleDiceCardBuf` 是挂在 `BattleDiceCardModel` 上的书页状态，不是单位 BUFF。适合保存：

- 单张书页的费用变化。
- 临时图标或标记。
- 该书页被使用、抽到、丢弃或幕结束时触发的效果。

常用方法：`GetCost`、`OnUseCard`、`OnDiscard`、`OnDrawCard`、`OnRoundStart`、`OnRoundEnd`。通过 `card.AddBuf`、`GetBufList`、`RemoveBuf` 管理。

#### 9.4 三类常见“状态”不要混用

| 状态类型 | 挂载位置 | 合适用途 | 生命周期 |
|---|---|---|---|
| `BattleUnitBuf` | `BattleUnitModel.bufListDetail` | 角色层数、持续幕数、单位属性与跨书页触发 | 通常跨多次行动，按幕维护 |
| `BattleDiceCardBuf` | `BattleDiceCardModel` | 单张具体书页的费用、标记、抽弃与使用状态 | 随该书页模型存在 |
| 自定义字段 | `BattlePlayingCardDataInUnitModel`、书页自能力或骰子能力 | 本次使用或本颗骰子的临时计数 | 行动或骰子结束后自然丢弃 |

例如“下一幕自身获得 3 层强壮”属于单位 BUFF；“这张手牌费用降低 1”属于书页 BUFF；“本书页下一颗骰子威力 +1”通常属于本次出牌实例。先确定状态归属，可以避免跨书页串值、换幕后异常保留或使用 `static` 全局记录的问题。

### 10. 牌库、手牌、光芒与已配置书页

#### 10.1 `BattleAllyCardDetail`

`unit.allyCardDetail` 管理普通战斗书页的区域与流转：

- `GetHand()`：手牌。
- `GetDeck()`：抽牌堆。
- `GetDiscarded()`：弃牌堆。
- `GetUse()`：使用区。
- `GetAllDeck()`：合并意义上的全部书页。
- `DrawCards(int)`：抽取书页。
- `AddNewCard` / `AddTempCard`：向手牌添加永久或临时书页。
- `AddNewCardToDeck` / `AddNewCardToDiscarded`：加入指定区域。
- `DiscardACardByAbility`：由能力弃置。
- `ExhaustACardAnywhere`：从任意区域消耗。
- `ReturnCardInHandToDeck`、`ReturnAllToDeck`：返回牌库。

直接修改 `GetHand()` 返回的列表可能绕开丢弃、消耗、书页 BUFF、被动与 UI 通知。除非原版没有合适接口，否则优先调用对应行为方法。

#### 10.2 `BattlePlayingCardSlotDetail`

`unit.cardSlotDetail` 同时管理光芒和本幕配置到速度骰子上的书页：

- `PlayPoint`：当前光芒。
- `GetMaxPlayPoint()`：当前光芒上限。
- `RecoverPlayPoint` / `RecoverPlayPointByCard`：恢复光芒。
- `LosePlayPoint`：失去光芒。
- `cardAry`：按速度骰子槽位保存的已配置书页。
- `cardQueue`：本幕待执行的书页队列。
- `ClearCardAbility`：清除配置并重置相关状态。
- `AddCard`：为速度骰子配置书页；装备书页 `CardRange.Instance` 也在这里走特殊即时使用流程。

修改光芒时应优先通过 `cardSlotDetail` 的接口，以便保留上限、被动回调和 UI 刷新的原版语义。

#### 10.3 EGO 与特殊书页

原版同时存在三套彼此独立的战斗书页容器。它们最后都使用 `BattleDiceCardModel` 和普通出牌实例执行能力，但取得书页、保存区域、使用后的去向和冷却方式不同。

| 类型 | XML 判断 | 主要容器 | 归属范围 | 使用后的主要去向 |
|---|---|---|---|---|
| 普通战斗书页 | 既不是 `IsPersonal()`，也不是 `IsFloorEgo()` | `BattleAllyCardDetail` | 单个单位 | 进入弃牌堆，之后洗回抽牌堆；消耗书页则移除 |
| 个人特殊书页 / 个人 EGO | `Personal` 或 `EgoPersonal`，即 `IsPersonal()` | `BattlePersonalEgoCardDetail` | 单个单位 | 幕末返回个人特殊书页区；个人 EGO 同时进入冷却锁定 |
| 楼层 EGO | `EGO`，即 `IsFloorEgo()` | `SpecialCardListModel` | 当前楼层全队共享 | 使用后暂时离开可用列表，冷却完成后重新加入 |

这里有三个正交概念：

- **容器归属**：由 `IsPersonal()` / `IsFloorEgo()` 决定从哪个系统取牌和还牌。
- **EGO 身份**：`IsEgo()` 在选项包含 `EGO` 或 `EgoPersonal` 时为真；单独的 `Personal` 书页不是 EGO，也不会自动获得 EGO 冷却。
- **执行类型**：`CardRange.Instance` 是装备/实例书页。它无论来自哪个容器，配置时都会立即执行 `OnUseInstance`，而不进入普通拼点流程。

不要仅凭类名 `BattlePersonalEgoCardDetail` 判断书页一定是 EGO，也不要把 `CardRange.Instance` 当作 EGO 标识。

#### 10.4 从手牌到本幕出牌实例

玩家或 AI 把 `BattleDiceCardModel` 配置到速度骰子后，`BattlePlayingCardSlotDetail` 会建立 `BattlePlayingCardDataInUnitModel`，记录：

- 使用者及其速度骰槽位：`owner`、`slotOrder`、`speedDiceResultValue`。
- 主目标及目标槽位：`target`、`targetSlotOrder`。
- 团队或群攻副目标：`subTargets`。
- 本次使用的书页模型与书页自能力：`card`、`cardAbility`。
- 本次生成的运行时骰子：`cardBehaviorQueue`、`currentBehavior`。

配置书页不等于已经使用书页。费用与书页消耗通常在行动真正开始并调用 `BattleUnitModel.OnUseCard` 时处理；反击骰、装备书页和部分特殊书页存在不同分支。因而“选中书页时”“战斗开始时”“使用时”和“投掷前”是四个不同的时机。

#### 10.5 三套书页容器的区域结构

**普通战斗书页：`BattleAllyCardDetail`**

- `_cardInDeck`：抽牌堆。
- `_cardInHand`：手牌。
- `_cardInDiscarded`：弃牌堆。
- `_cardInUse` / `_cardInReserved`：已配置、正在使用或等待确认消耗的书页。
- `DrawCards`、`DiscardACardByAbility`、`ReturnAllToDeck`、`ExhaustACardAnywhere` 等接口实现完整的抽弃循环。
- 幕结束时 `DiscardCardsInUse()` 把正常使用完的书页送入弃牌堆，并清除标记为 `exhaust` 的书页。

**个人特殊书页：`BattlePersonalEgoCardDetail`**

- `_cardsAll`：该单位拥有的全部个人特殊书页。
- `_cardInHand`：当前可在个人/EGO栏查看的书页。
- `_cardInUse` / `_cardInReserved`：已经配置及等待实际支付的书页。
- 没有普通牌库的抽牌堆和弃牌堆；通过 `AddCard(LorId)` 与 `RemoveCard(LorId)` 直接维护。
- `AddCard` 只接受 `IsPersonal()` 的书页，并阻止同 ID 重复加入。
- 幕结束时 `ReturnCardsInUse()` 会把书页重新放回个人手牌。若是 `EgoPersonal`，实际使用时会重置冷却，UI 在冷却完成前仍会将其锁定。

**楼层 EGO：`SpecialCardListModel`**

- 是全局单例，但内部通过 `SephirahType` 分别保存每个楼层已选择和当前可用的 EGO。
- `_cardSelectedDataByFloor`：该楼层已经获得的全部楼层 EGO。
- `_cardHandedDataByFloor` / `_cardInHand`：当前楼层当前可用的 EGO。
- `_cardInUse` / `_cardInReserved`：已经配置或等待确认使用的楼层 EGO。
- `SetFloorCardData` 在切换当前楼层数据时恢复相应列表。
- 正常使用后书页不会立即回到可用列表；`CheckAddedEgoCard()` 在冷却满足 `CanAddedEgoCard()` 后重新加入。

`GetHand()` 返回的通常是新列表副本。对副本直接 `Add` 或 `Remove` 不会改变实际容器，应调用对应管理器提供的接口。

#### 10.6 EGO 冷却与情感硬币

EGO 书页的 `BattleDiceCardModel` 保存：

- `MaxCooltimeValue`：冷却上限，来源于书页 XML 的 `<MaxCooltimeForEgo>`，原版默认值为 9。
- `CurrentCooltimeValue`：当前已经积累的冷却进度。
- `ResetCoolTime()`：实际使用 EGO 后归零。
- `AddCoolTime(float)`：增加进度并限制在上限内。
- `CanAddedEgoCard()`：当前进度是否达到上限。

原版不是按“经过若干幕”恢复 EGO，而是主要由正、负情感硬币推进：

- 单位获得情感硬币时，会向自身 `personalEgoDetail.AddEgoCoolTime(count)` 传递进度。原版个人 EGO 每枚硬币增加 `0.5` 进度，且正在使用的书页不会在同次行动中充能。
- 当队伍已经满足使用楼层 EGO 的条件时，同一批硬币也会传给 `SpecialCardListModel.AddEgoCoolTime(count)`。楼层 EGO 的单次贡献按当前存活玩家人数平均，避免多人队伍因同一轮总硬币数量而过快恢复。
- 楼层 EGO 达到上限后由 `CheckAddedEgoCard()` 重新加入可用列表；个人 EGO 则留在个人列表中，由 UI 根据冷却值解除锁定。

`CreateEmotionCoin` 在检查单位是否已经达到最大情感等级之前先推进 EGO 冷却。因此满情感等级单位虽然不会再把硬币加入自身升级计数，符合条件的情感硬币调用仍可为 EGO 充能。

如果代码直接把 EGO 模型塞进普通手牌，虽然书页可能显示或执行，但会绕过冷却、楼层共享、取消配置还牌和幕末维护。添加书页时必须先确认它应进入哪套容器。

#### 10.7 配置、取消与实际支付时的统一分流

`BattlePlayingCardSlotDetail.AddCard` 在配置书页时按同一判断进行分流：

```text
card.XmlData.IsFloorEgo()
├─ true  → SpecialCardListModel.UseCard / ReturnCardToHand
└─ false → card.XmlData.IsPersonal()
           ├─ true  → personalEgoDetail.UseCard / ReturnCardToHand
           └─ false → allyCardDetail.UseCard / ReturnCardToHand
```

书页实际开始行动并支付时，`BattleUnitModel.SpendCardAndCost` 再通过同样的分类调用：

- 楼层 EGO：`SpecialCardListModel.SpendCard`。
- 个人书页：`personalEgoDetail.SpendCard`。
- 普通书页：`allyCardDetail.SpendCard`。

这套 `UseCard → SpendCard` 的两段式设计用于区分“已在配牌 UI 中占用”与“已经真正使用”。取消配置时应走对应的 `ReturnCardToHand`，不要直接从 `cardAry` 清空，否则容易造成书页卡在 `_cardInUse` / `_cardInReserved`、费用预留错误或 EGO 提前进入冷却。

### 11. 书页自能力、骰子能力与运行时骰子

#### 11.1 `DiceCardSelfAbilityBase`

对应 `<Card><Script>`，每次创建出牌实例时生成书页自能力。可通过基类字段取得 `owner`、`card` 等上下文。

高频回调：

- 选牌和手牌：`OnAddToHand`、`OnChooseCard`、`OnApplyCard`、`OnReleaseCard`。
- 使用：`OnUseCard`、`OnStartBattle`、`OnStartBattleAfterCreateBehaviour`、`OnEndBattle`。
- 行动：`OnStartParrying`、`OnStartOneSideAction`、`BeforeRollDice`、`BeforeGiveDamage`。
- 结果：`OnWinParryingAtk`、`OnWinParryingDef`、`OnLoseParrying`、`OnDrawParrying`、`OnSucceedAttack`。
- 群攻：`OnRollAreaAttack`、`OnSucceedAreaAttack`、`OnEndAreaAttack`。
- 费用：`IsFixedCost`、`GetCostLast`、`GetCostAdder`。
- 装备书页：`OnUseInstance`。

书页自能力适合管理整张书页共享的数据、所有骰子统一加成、使用时效果和跨骰子状态。

#### 11.2 `DiceCardAbilityBase`

对应 `<Behaviour Script="...">`，每颗运行时骰子各有自己的能力实例。

高频回调：

- `BeforeRollDice`：投掷前；适合应用本骰子的 `DiceStatBonus`。
- `OnRollDice`：完成投掷阶段。
- `BeforeGiveDamage`：伤害计算前。
- `OnSucceedAttack`：命中后。
- `OnWinParrying` / `OnLoseParrying` / `OnDrawParrying`：拼点结果。
- `AfterAction`：本颗骰子行动完成。
- `OnSucceedAreaAttack` / `OnAfterAreaAtk`：群体攻击。

骰子能力类名、本地化 ID 与 XML `Script` 必须一致。通常 XML 写 `XXX`，运行时由 `AssemblyManager` 查找 `DiceCardAbility_XXX`。

#### 11.3 `BattlePlayingCardDataInUnitModel`

代表本幕一次实际的书页使用。重要成员：

- `owner`、`target`、`slotOrder`、`targetSlotOrder`。
- `card`：来源 `BattleDiceCardModel`。
- `cardAbility`：本次使用的书页自能力。
- `cardBehaviorQueue`：尚未执行的骰子。
- `currentBehavior`：当前骰子。
- `subTargets`：群体攻击或多目标书页的副目标。
- `ignorePower`：该次书页是否威力增减无效。

常用操作：

- `ApplyDiceStatBonus(predicate, bonus)`：按条件修改本书页骰子。
- `DestroyDice`：按条件摧毁骰子。
- `AddDice` / `AddDiceFront`：追加骰子。
- `RemoveAllDice`：移除剩余骰子。
- `GetDiceBehaviorList` / `GetOriginalDiceBehaviorList`：读取运行时或原始骰子列表。

若效果写着“当前书页的下一颗骰子”，通常应操作这个对象的队列，而不是修改静态 XML 或手牌中的 `BattleDiceCardModel`。

#### 11.4 `BattleDiceBehavior`

单颗骰子的核心结算对象。重要数据：

- `behaviourInCard`：骰子的原始定义。
- `abilityList`：骰子能力实例。
- `card`：所属出牌实例。
- `DiceVanillaValue`：原始投掷结果。
- `DiceResultValue`：最终点数。
- `PowerAdder`、`DiceFaceAdder`、`DamageAdder`、`BreakAdder`：当前统计加成。
- `TargetDice`：拼点对手骰子。

常用方法：

- `ApplyDiceStatBonus(DiceStatBonus)`：加入威力、点数范围、伤害和混乱伤害等修改。
- `RollDice()`：投掷并推进原版回调链。
- `UpdateDiceFinalValue()`：重算最终点数；属于大量逻辑汇合处，Patch 风险较高。
- `DestroyDice()`：摧毁骰子。
- `GiveDamage()`：命中后的伤害与混乱伤害入口。

`DiceStatBonus.power` 是威力，`min` / `max` 是点数范围，`dmg` / `breakDmg` 是固定伤害加成，相关倍率字段则是比例修正。威力无效、威力减半等处理应结合 `card.ignorePower`、`owner.IsNullifyPower()`、`owner.IsHalfPower()` 及 `BattleDiceBehavior.ApplyDiceStatBonus` / `UpdateDiceFinalValue` 的原版调用顺序分析。

#### 11.5 战斗事件如何分发到能力、被动和 BUFF

许多看似由 `BattleUnitModel` 执行的事件，实际上只是统一入口，随后再转发给出牌实例、被动、情感能力和 BUFF。几个典型顺序如下：

```text
使用书页 BattleUnitModel.OnUseCard(card)
├─ 支付费用并把书页移入使用区
├─ BattlePlayingCardDataInUnitModel.OnUseCard
│  └─ DiceCardSelfAbilityBase.OnUseCard
├─ BattleDiceCardModel.OnUseCard（书页 BUFF 等）
├─ BattleUnitPassiveDetail.OnUseCard
├─ BattleUnitEmotionDetail.OnUseCard
├─ BattleUnitBufListDetail.OnUseCard
└─ BattleAllyCardDetail.OnUseCard
```

```text
投掷前 BattleDiceBehavior.OnEventDiceAbility(BeforeRollDice)
├─ 本骰子全部 DiceCardAbilityBase.BeforeRollDice
└─ BattleUnitModel.BeforeRollDice
   ├─ DiceCardSelfAbilityBase.BeforeRollDice
   ├─ BattleUnitPassiveDetail.BeforeRollDice
   ├─ 情感能力 BeforeRollDice
   └─ BattleUnitBufListDetail.BeforeRollDice
```

```text
命中后
├─ 本骰子 DiceCardAbilityBase.OnSucceedAttack
├─ BattleUnitModel.OnSucceedAttack
│  ├─ 被动 OnSucceedAttack
│  ├─ 情感能力 OnSucceedAttack
│  └─ 单位 BUFF OnSuccessAttack
└─ 出牌实例继续通知 DiceCardSelfAbilityBase.OnSucceedAttack
```

以上顺序用于说明原版常见分发关系；不同事件的具体先后并不完全一致。例如 `BeforeGiveDamage` 中书页自能力、情感能力、被动和 BUFF 的排列与 `BeforeRollDice` 不同。效果依赖先后顺序时，必须打开相应的 `BattleUnitModel`、`BattlePlayingCardDataInUnitModel` 或 `BattleDiceBehavior` 方法确认，不要假定所有事件都遵循一套统一顺序。

选择承载位置时可遵循：

- 整个角色始终生效：被动或单位 BUFF。
- 只在当前书页使用中生效：书页自能力。
- 只属于某颗骰子的条件与结果：骰子能力。
- 影响一张手牌本身且需要跨越抽弃区域：书页 BUFF。
- 整个接待或阵营共享规则：`EnemyTeamStageManager` 或专门的舞台级管理对象。

#### 11.6 各类效果脚本的上下文速查

| 脚本基类 | 自身/持有者 | 当前书页 | 当前骰子 | 当前目标 |
|---|---|---|---|---|
| `PassiveAbilityBase` | `owner` / `Owner` | 由回调参数取得 | 由回调参数取得 | 通常由 `behavior.card.target` 或回调参数取得 |
| `BattleUnitBuf` | `_owner` | 由回调参数取得 | 由回调参数取得 | 通常由运行时骰子或出牌实例取得 |
| `BattleDiceCardBuf` | `_card.owner` | `_card` 是牌区中的 `BattleDiceCardModel` | 无固定当前骰子 | 无固定目标 |
| `DiceCardSelfAbilityBase` | `owner == card.owner` | `card` 是本次 `BattlePlayingCardDataInUnitModel` | 由回调参数或 `card.currentBehavior` 取得 | `card.target` |
| `DiceCardAbilityBase` | `owner == behavior.card.owner` | `card == behavior.card` | `behavior` | `card.target`，命中回调也可能直接提供目标参数 |

最小脚本骨架如下；只覆写真正需要的回调即可：

```csharp
public class PassiveAbility_Example : PassiveAbilityBase
{
    public override void OnRoundStart()
    {
        // owner 是持有该被动的战斗单位。
    }
}

public class DiceCardSelfAbility_Example : DiceCardSelfAbilityBase
{
    public static string Desc = "NULL";

    public override void OnUseCard()
    {
        // card 是本次使用实例，owner 等于 card.owner。
    }
}

public class DiceCardAbility_Example : DiceCardAbilityBase
{
    public static string Desc = "NULL";

    public override void BeforeRollDice()
    {
        behavior.ApplyDiceStatBonus(new DiceStatBonus { power = 1 });
    }
}

public class BattleUnitBuf_Example : BattleUnitBuf
{
    protected override string keywordId => "Example";

    public override void OnRoundEnd()
    {
        // _owner 是 BUFF 持有者；按设计更新 stack 或调用 Destroy()。
    }
}
```

`Desc = "NULL"` 是常见的 MOD 本地化占位方式，前提是相应加载器会从 `BattleCardAbilities` 等本地化 XML 覆盖能力描述；它不是原版 C# 类型系统的强制要求。自定义 BUFF 的 `keywordId` 则通常对应 `EffectTexts` 或工程自行加载的 ETC 文本键。

### 12. 异想体书页、情感等级与楼层 EGO

#### 12.1 异想体书页不是战斗书页

游戏 UI 中虽然同样称为“书页”，异想体书页并不是 `BattleDiceCardModel`，不会进入手牌、速度骰子或拼点队列。它采用另一套数据和脚本结构：

```text
EmotionCardXmlInfo                    异想体书页静态定义
        ↓ 玩家或敌方选择
BattleEmotionCardModel               某单位实际持有的异想体书页实例
        ↓ 根据每个 <Script> 创建
EmotionCardAbilityBase               一项具体异想体书页能力
        ↓ 保存于
BattleUnitEmotionDetail.PassiveList  随单位事件持续触发
```

它的运行方式更接近一种独立于普通被动和 BUFF 的“情感被动”。不要用 `allyCardDetail.AddNewCard` 添加异想体书页，也不要把 `EmotionCardAbilityBase` 写成 `DiceCardSelfAbilityBase`。

#### 12.2 `EmotionCardXmlInfo` 的主要字段

- `id`：异想体书页 ID；与 `Sephirah` 共同定位条目。
- `Name`：名称/本地化检索键，原版也用它取得异想体书页显示文本。
- `Artwork`：卡图资源名；为空时回退到 `Name`。
- `State`：`Positive` 或 `Negative`，即觉醒/崩溃倾向分类。部分候选检索、敌方随机选择和 UI 会使用。
- `TargetType`：作用目标类型。
  - `SelectOne`：选择一名角色持有。
  - `All`：己方所有存活角色各获得一个运行时实例。
  - `AllIncludingEnemy`：玩家方与敌方均施加；玩家选择 UI 会额外通知当前 `StageWaveModel`。
- `Level`：解锁该书页所需的楼层开放等级条件。
- `EmotionLevel`：异想体书页阶级。原版玩家方选择进度 1～2 对应 I 阶，3～4 对应 II 阶，5 对应 III 阶。
- `EmotionRate`：候选倾向值。玩家方根据本场正、负情感硬币比例计算一个中心值，优先抽取与该值接近的书页。
- `Locked`：是否从正常候选列表中排除。
- `Sephirah`：所属楼层。
- `Script`：可重复出现；每一项对应一个 `EmotionCardAbility_XXX` 能力实例。

常用静态查询由 `EmotionCardXmlList` 提供：

- `GetData(id, sephirah)`：按 ID 与楼层取单条定义。
- `GetDataList(sephirah, floorLevel, emotionLevel)`：按楼层开放等级和异想体书页阶级取正常候选。
- `GetDataList(sephirah, level, state)`：按楼层与正/负面分类检索。
- `GetDataList_enemy` / `GetEnemyEmotionCardList`：敌方情感书页候选。
- `GetRandomPassive`：取得随机情感书页。

原版 `BattleEmotionCardModel` 直接按 `EmotionCardAbility_` + `Script` 名称创建能力。自定义异想体书页能力是否能跨 DLL 被找到，取决于当前 MOD 加载器是否补充了程序集类型查找；不能想当然地认为它与 `DiceCardAbility_XXX` 使用完全相同的加载路径。

#### 12.3 单位情感与队伍情感是两层数据

`BattleUnitEmotionDetail` 属于单个单位，负责：

- 当前单位情感等级、正负情感硬币和累计硬币。
- `CreateEmotionCoin`、`CheckLevelUp` 与强制提升情感等级。
- 情感等级带来的光芒上限、速度骰子和抽牌等原版成长。
- 当前单位持有的异想体书页 `PassiveList`。
- 将战斗事件分发给所有 `BattleEmotionCardModel`。

单位提升情感等级时，原版会恢复当前光芒、更新下一等级所需硬币、增加可选择点、添加相应情感等级的核心书页专属书页，并通知被动 `OnLevelUpEmotion`。情感等级还通过 `MaxPlayPointAdderByLevel()` 按等级增加光芒上限；达到 4 级时原版额外增加 1 颗速度骰子，达到 5 级且上一幕至少使用 2 张书页时额外抽取 1 张书页。

`EmotionBattleTeamModel` 属于一个阵营/楼层队伍，负责：

- 汇总队伍成员累计获得的情感硬币。
- 计算队伍情感等级与下一等级所需总硬币。
- 记录当前已经处理到第几次异想体书页选择。
- 在条件满足时产生楼层 EGO 选择次数并管理 EGO 冷却阶段。

两者不能互相替代。只修改某个单位的 `EmotionLevel` 不等于队伍已经获得新的异想体书页选择；只修改队伍情感等级也不会自动执行单个单位升级时的恢复光芒和被动回调。

#### 12.4 正负情感硬币、升级与选择流程

普通流程可以简化为：

```text
拼点胜负、平局、最大/最小点等战斗事件
        ↓
BattleUnitEmotionDetail.CreateEmotionCoin
├─ 应用被动与 BUFF 的情感硬币数量修正
├─ 记录到单位当前等级硬币和累计硬币
└─ 同时推进个人 EGO / 楼层 EGO 冷却
        ↓ 幕结束
各存活单位 CheckLevelUp（可能连续提升）
        ↓
EmotionBattleTeamModel.UpdateCoin 汇总全队累计值
        ↓ 队伍出现新的选择次数
StageLibraryFloorModel.StartPickEmotionCard
├─ 生成三个异想体书页候选，或
└─ 在可选阶段生成三个楼层 EGO 候选
        ↓
LevelUpUI 选择书页及目标
        ↓
StageLibraryFloorModel.OnPickPassiveCard / OnPickEgoCard
```

玩家方异想体书页候选的核心规则是：

1. 根据当前选择进度决定 I、II、III 阶候选池。
2. 按当前楼层与楼层开放等级取得未锁定条目。
3. 移除本场已经选择过的异想体书页。
4. 根据全队累计正、负硬币比例计算 `EmotionRate` 中心。
5. 优先从离中心最近的条目中组成三个候选；同距离条目过多时随机抽取。

所以“觉醒/崩溃候选概率”不只是检查 `State`，玩家正常选择还会受到 `EmotionRate`、当前选择序号和全队正负硬币构成影响。

敌方的流程不同：`StageWaveModel` 会从中立候选和 `StageInfo/Wave/emotionCardList` 指定的原版 ID 中建立池，在敌方队伍情感升级时随机选择，并依据 `TargetType` 施加给随机单体或敌方全体。

#### 12.5 `BattleEmotionCardModel` 与能力实例

`BattleUnitEmotionDetail.ApplyEmotionCard` 会创建 `BattleEmotionCardModel`，放入单位的 `emotionDetail.PassiveList`，再创建 XML 中声明的全部 `EmotionCardAbilityBase`。关键行为包括：

- `OnSelectEmotion()`：每个实际获得该书页的单位都会调用。
- `OnSelectEmotionOnce()`：只应执行一次的全局选择效果。群体书页通常只让第一个接收者执行，避免同一效果重复触发。
- `GetStatBonus()`：汇总书页提供的 `StatBonus`。刚获得书页时，原版会按 HP/混乱值比例修正同步当前值，再重算单位全部异想体书页的总属性加成。
- `SetOwner()`：单位模型重建或重新绑定时更新持有者。
- `stack`：运行时自定义计数，但原版不会自动替能力维护层数含义。

`BattleUnitEmotionDetail` 会把大量战斗事件继续转发给这些能力，因此其覆盖面与普通被动接近，包括：

- 幕与波次：`OnWaveStart`、`OnRoundStart`、`OnRoundStart_after`、`OnRoundEnd`、`OnRoundEndTheLast`。
- 书页：`OnUseCard`、`OnDestroyCard`、`OnStartCardAction`、单方面攻击开始/结束。
- 骰子：`BeforeRollDice`、`OnRollDice`、`ChangeDiceResult`、`BeforeGiveDamage`、`AfterDiceAction`。
- 对抗：`OnWinParrying`、`OnLoseParrying`、`OnDrawParrying`、`OnGiveDeflect`。
- 命中与生存：`OnSucceedAttack`、`OnTakeDamageByAttack`、`OnKill`、`OnDie`、进入或解除混乱。
- 属性汇总：伤害减免、骰子加成、速度骰子、光芒上限、费用、抗性、免疫等。
- 表现：`MakeEffect`、`ApplyCreatureEffect`、`SetFilter`、`OnPrintEffect`、`OnRollDiceInRencounter`。

`StageController` 对 `OnRoundStartOnce()` 有额外去重：同一回调阶段会按能力的运行时类型去重，只让场上同类型异想体书页能力执行一次。这适合真正的全队唯一逻辑，但也意味着两个角色持有同类能力时不能依靠该回调各自执行。

#### 12.6 常用异想体书页接口

最小能力脚本骨架：

```csharp
public class EmotionCardAbility_Example : EmotionCardAbilityBase
{
    public override void OnSelectEmotion()
    {
        // 每个实际获得该书页的单位都会执行；_owner 是当前持有者。
    }

    public override void BeforeRollDice(BattleDiceBehavior behavior)
    {
        behavior.ApplyDiceStatBonus(new DiceStatBonus { power = 1 });
    }

    public override void OnRoundEnd()
    {
        // _emotionCard 可保存该异想体书页实例自己的 stack 等运行时数据。
    }
}
```

若同一异想体书页 XML 配置多个 `<Script>`，这些能力各自拥有独立的 `EmotionCardAbilityBase` 实例，但共享同一个 `_emotionCard` 与持有者。

```csharp
BattleUnitEmotionDetail detail = unit.emotionDetail;

// 取得当前单位已持有的异想体书页。
List<BattleEmotionCardModel> selected = detail.GetSelectedCardList();

// 检查同一静态定义是否已经挂在该单位上。
bool duplicated = detail.CheckPassiveDuplicate(xmlInfo);

// 直接施加；true 表示额外调用一次 OnSelectEmotionOnce。
detail.ApplyEmotionCard(xmlInfo, callOnceEvent: true);

// 通过楼层标准选择流程应用，保留候选记录、目标类型和 UI/成就语义。
Singleton<StageController>.Instance
    .GetCurrentStageFloorModel()
    .OnPickPassiveCard(xmlInfo, target);
```

使用建议：

- 仅想给某个角色临时附加异想体能力时，可以直接 `ApplyEmotionCard`，但要自行处理重复、目标类型和选择次数。
- 想模拟玩家正常取得异想体书页时，应尽量复用 `LevelUpUI` 与 `StageLibraryFloorModel.OnPickPassiveCard` 的标准链，以维护 `_selectedList`、选择进度、群体目标和相关 UI/历史。
- `AllIncludingEnemy` 的敌方施加由正常 `LevelUpUI.OnSelectPassive` 额外调用 `StageWaveModel.ApplyEmotionCard` 完成；单独调用 `StageLibraryFloorModel.OnPickPassiveCard` 只会处理玩家方，代码直接模拟选择时需要补上这一段。
- `ApplyEmotionCard` 本身不会阻止重复；`CheckPassiveDuplicate` 比较的是同一个 `EmotionCardXmlInfo` 对象引用。若代码自行复制了静态定义，应改为按 `id` 与 `Sephirah` 检查。
- `GetSelectedCardList()` 返回内部实际列表而不是只读副本。一般只用于遍历，不要直接 `Clear`、`Add` 或 `Remove` 绕开选择和属性重算流程。
- `RemoveAllEmotionCard()` 只是清空运行时列表。若某个能力在选择时创建了 BUFF、皮肤、地图或场景对象，应由能力自行提供成对清理逻辑。
- `PassiveList` 中保存的是 `BattleEmotionCardModel`，不是 `PassiveAbilityBase`；使用 `unit.passiveDetail.HasPassive<T>()` 无法找到异想体书页能力。

#### 12.7 异想体书页与楼层 EGO 的关系

楼层 EGO 虽然也由情感系统解锁和选择，但选择之后不作为异想体被动挂到角色身上：

```text
EmotionEgoXmlInfo
├─ Sephirah     所属楼层
├─ Card         对应战斗书页 ID
└─ LockInBattle 是否从候选中锁定
        ↓ 选择 OnPickEgoCard
SpecialCardListModel.AddCard
        ↓
创建带 CardOption.EGO 的 BattleDiceCardModel
        ↓
作为楼层共享 EGO 进入配牌 UI 与正常书页执行流程
```

原版在队伍情感等级达到 3 以上且楼层开放等级满足条件时允许使用/选择楼层 EGO。`EmotionEgoXmlInfo` 负责“哪张战斗书页属于哪个楼层 EGO 候选”，真正的费用、骰子、自能力、动作与特效仍来自对应的 `CardInfo` 战斗书页定义。

因此制作一张完整楼层 EGO，至少需要同时确认：

- `EmotionEgo` 映射是否存在且属于正确楼层。
- 对应 `CardInfo` 条目是否带 `Option=EGO`。
- `SpecialCardListModel` 能否按当前 MOD 的 `LorId` 规则找到该书页。
- 书页本身的自能力、骰子能力、动作、EGO 皮肤或地图资源是否完整。

异想体书页和楼层 EGO 可以来自同一异想体主题，但运行时是两套独立系统：前者是持续挂载的情感能力，后者是带冷却的楼层共享战斗书页。

### 13. 伤害、混乱、抗性与死亡

常见结算链可简化理解为：

```text
BattleDiceBehavior.RollDice
        ↓ 拼点或单方面攻击
BattleDiceBehavior.GiveDamage
        ↓ 计算骰子伤害、抗性与各种修正
BattleUnitModel.TakeDamage
BattleUnitBreakDetail.TakeBreakDamage
        ↓
BattleUnitModel.OnTakeDamageByAttack / 各子系统回调
        ↓ HP 或混乱值归零
BattleUnitModel.Die / 混乱状态流程
```

关键类：

- `BattleUnitModel.TakeDamage`
  - 通用体力伤害入口，处理 `DamageType`、攻击者、关键词、免疫、减伤、锁血与死亡。
- `BattleUnitModel.LoseHp`
  - 直接失去体力，与标准攻击伤害语义不同。
- `BattleUnitBreakDetail.TakeBreakDamage`
  - 混乱伤害、混乱抗性、混乱值归零与混乱状态入口。
- `BookModel` / `BattleUnitModel.GetResistHP`、`GetResistBP`
  - 斩击、突刺、打击的体力与混乱抗性。
- `AtkResist`
  - 抗性等级枚举。需要“视为抗性降低一级”时，优先修改抗性等级或返回值，不要用硬编码伤害倍率模拟。

`DamageType.Attack`、`DamageType.Buf`、`DamageType.ETC` 会走不同判断。要实现“受到攻击伤害时”“失去体力时”或“不因伤害死亡”，必须选择语义匹配的入口。

### 14. 拼点、单方面攻击与群体攻击管理器

#### 14.1 行动如何被判定为拼点或单方面攻击

`StageController` 在 `MoveUnits` / `WaitUnitsArrive` 阶段从当前仍有骰子的书页中选择高优先级行动者。普通情况下，只有目标速度骰槽上的书页反过来指向行动者的对应槽位，才形成正式拼点；否则会继续检查目标是否保存了可用于迎击的 `keepCard` 防御骰。两者都不存在时，进入单方面攻击。

```text
行动者 currentDiceAction
        ↓ 检查目标及目标槽位
目标书页存在、仍有骰子、未被摧毁，并与行动者互相指向？
├─ 是 → BattleParryingManager
└─ 否 → 目标 keepCard 中有保留防御骰？
         ├─ 是 → BattleParryingManager
         └─ 否 → BattleOneSidePlayManager
```

目标改变、团队目标、远程书页、反击骰以及不可行动状态会给这项判断增加分支。要修改“是否形成拼点”时，应处理 `StageController` 的行动选择与目标关系，而不是只修改最终骰子胜负。

#### 14.2 `BattleParryingManager` 的完整逻辑链

`BattleParryingManager` 负责两个出牌实例之间的逻辑拼点。一轮拼点不是一次 Unity 动画，而是可以在同一管理器调用中连续处理双方的多颗骰子。

开始时 `StartParrying` 会：

1. 暂停常规 UI 日志写入，并为双方各创建一个 `BattleCardTotalResult`。
2. 把结果对象赋给双方的 `BattleUnitModel.battleCardResultLog`。
3. 初始化双方 `ParryingTeam`，登记书页历史。
4. 调用书页 `OnUseCard_before`、单位 `OnUseCard` 和 `OnStartCardAction`。
5. 调用书页自能力 `OnStartParrying`，再向双方单位的被动、情感能力和 BUFF 分发 `OnParryingStart`。
6. 保存本次使用的骰子列表并取出双方第一颗骰子。

每一对骰子的主循环可概括为：

```text
NextDice 取得双方当前骰子
        ↓
记录投掷前可见的 BUFF、异想体书页和饰品能力
        ↓
BattleDiceBehavior.BeforeRollDice(对方骰子)
        ↓
RollDice
        ↓
UpdateDiceFinalValue
        ↓
记录投掷后新增或触发的能力信息
        ↓
比较双方 DiceResultValue
        ↓
生成情感硬币并确定胜者、败者、攻击方与防御方
        ↓
按骰子组合执行 ActionPhase
        ↓
AfterAction、保存 HP/混乱/BUFF 快照和本颗骰子结果
        ↓
处理闪避复用、反击骰或重复投掷，否则消费骰子并 NextDice
```

`RollDice()` 负责产生基础随机值并触发投掷相关修正，`UpdateDiceFinalValue()` 在已有修正上得到最终点数；胜负比较使用的是 `DiceResultValue`。因此在二者之后强改点数会改变 UI 或结果的风险很高，在二者之前添加 `DiceStatBonus` 通常更符合原版链路。

#### 14.3 拼点结果的主要规则

`ActionPhase` 会根据“进攻/防御”组合和胜负分别处理，而不是统一执行“胜者造成伤害”：

- 进攻对进攻：胜者的进攻骰通常对败者造成伤害；平局时双方均不命中。
- 进攻对防御：
  - 防御骰失败时，格挡点数可减少来袭伤害，闪避失败则通常直接受击。
  - 格挡骰获胜时，可对近战攻击骰造成反震混乱伤害。
  - 闪避骰获胜时，恢复相应混乱值，并可能作为 `isBonusEvasion` 保留以继续对抗后续骰子。
- 防御对防御：根据格挡或闪避组合处理拼点回调、反震或保留规则，通常不会像进攻命中一样造成普通伤害。
- `Standby` 反击骰和近战战胜远程攻击等情况还可能设置 `isBonusAttack`、复制骰子或保留骰子，使当前骰子再次参与流程。

胜负确定后，书页、骰子、被动、BUFF会收到 `OnWinParrying`、`OnLoseParrying`、`OnDrawParrying` 等回调；实际命中时再走 `GiveDamage` 与 `OnSucceedAttack`。所以“拼点胜利”和“命中”不是同一个事件，防御骰获胜也可以触发前者而不会触发后者。

#### 14.4 拼点结果如何变成演出记录

每处理完一对骰子，管理器会把双方结果写入各自 `BattleCardTotalResult` 中的一项 `BattleCardBehaviourResult`。常见记录包括：

- 原始骰子定义、骰子索引和实际运行时骰子。
- 原始点数范围、最终点数范围、原始投掷值和最终点数。
- `Result.Win` / `Lose` / `Draw`、攻击或防御、动作、方向与书页射程。
- 造成和受到的体力/混乱伤害、恢复值、死亡或混乱状态。
- 投掷前后显示的 BUFF、被动、情感能力与骰子能力文本。
- 需要在使用书页、命中、受伤、行动后或演出结束时执行的表现事件。

`DiceBehaviourResultData` 是其中偏向演出的精简结果，保存胜负、动作类型、骰子细分、角色动作、方向、射程、是否跳过、闪避穿行与混乱状态等信息。`BattleCardBehaviourResult` 则还保存数值与 UI/特效数据。演出管理器依赖这些快照还原已经发生的交互，不会重新调用 `GiveDamage`。

名称上也应区分：`BattleUnitModel.battleCardResultLog` 是供本次对抗演出使用的完整结果记录；`StageController.dontUseUILog` 与其他 `RencounterLog` 名称更多涉及对抗 UI 日志是否允许写入。前者不是调试日志，也不能因“关闭 UI 日志”而省略。拼点和单方面攻击开始时短暂设置 `dontUseUILog = true`，是为了在初始化书页与回调期间避免过早写入 UI；随后仍会正常收集每颗骰子的结果。

双方骰子均耗尽、单位死亡/消失、角色进入不可继续行动状态，或书页流程结束后，`EndParrying` 通知 `StageController`。剩余可保留的防御骰会进入 `keepCard`，随后舞台才进入演出阶段。

#### 14.5 `BattleOneSidePlayManager`

单方面攻击与拼点共享大部分掷骰和伤害入口，但没有对方骰子的胜负比较：

```text
StartOneSidePlay
├─ 为攻击者和受击者创建 BattleCardTotalResult
├─ 支付并使用攻击者书页
├─ 通知攻击者 OnStartOneSideAction
└─ 通知目标 OnStartTargetedOneSide
        ↓ 每颗骰子
进攻骰：BeforeRollDice(null) → RollDice → UpdateDiceFinalValue → GiveDamage
防御骰：不对目标投掷，转入攻击者 keepCard
        ↓
记录双方结果、HP、混乱值与 BUFF 快照
        ↓
EndCardAction → StageController → RencounterManager
```

单方面攻击没有“拼点胜利/失败/平局”，但正常进攻骰仍会触发投掷前、投掷、伤害前、命中和行动后等能力。某些只 Patch `BattleParryingManager` 的效果不会覆盖单方面攻击；实现通用骰子效果时，应优先使用 `BattleDiceBehavior`、能力基类或单位事件分发器的公共入口。

#### 14.6 `BattleFarAreaPlayManager`

负责 `FarArea`（清算）和 `FarAreaEach`（交锋）群体攻击的目标、掷骰、受击者防御骰、特效阶段与结算时机。

- `StartFarAreaPlay(card)`：开始群攻流程。
- `VictimInfo`：保存受影响单位、其应对书页、原动作及被摧毁骰子等信息。
- `SetActionDelay`、`SetUIDelay`、`SetRollDiceDelay`：控制群攻逻辑与 UI 时间。
- `FixedUpdate`：推进群攻内部状态机。

普通书页改为 AOE 时不能只换特效；XML `Range`、骰子类型、动作脚本、群攻特效类以及 `DiceCardSelfAbilityBase` / `DiceCardAbilityBase` 的群攻回调都需要与 `BattleFarAreaPlayManager` 的流程对应。

群体攻击并不完全复用普通拼点后的 `RencounterManager` 双人演出链。`BattleFarAreaPlayManager` 自身同时推进受击者应对骰、群攻逻辑和 `FarAreaEffect` 时间轴，因此为普通拼点编写的 Patch 或演出事件也不一定覆盖群攻。需要同时兼容三类攻击时，应分别确认 `BattleParryingManager`、`BattleOneSidePlayManager` 和 `BattleFarAreaPlayManager` 的调用路径。

### 15. 动作组、攻击特效与群攻特效

#### 15.1 `RencounterManager`

`RencounterManager : SingletonBehavior<RencounterManager>` 负责把已经完成的逻辑结果表现成通常的 1 对 1 角色演出。`StartRencounter` 会从双方 `battleCardResultLog.BehaviourResultQueue` 复制结果队列，根据 `usedCard` 临时切换书页皮肤，把交战双方切到演出图层，并接管镜头、骰子 UI 和动作状态。

核心结构：

- `ActionAfterBehaviour`
  - 包含 `BattleUnitView`、胜负结果、骰子结果、动作列表和事件。
- `MovingAction`
  - 描述一个动作节点：`ActionDetail`、移动状态、距离、速度、延迟、攻击/受击特效时机和自定义事件。
- `StartRencounter` / `EndRencounter`
  - 开始与结束一次演出。
- `GetMovingAction`
  - 取得默认或自定义动作组。

一次演出大致消费以下内容：

```text
BattleCardTotalResult
├─ usedCard / usedDiceList              书页皮肤、骰子 UI 与书页信息
├─ BehaviourResultQueue
│  └─ BattleCardBehaviourResult
│     ├─ diceBehaviourResult            胜负与角色动作
│     ├─ 点数范围和投掷结果             对抗 UI
│     ├─ 伤害、恢复、BUFF 快照          数值与状态表现
│     └─ 声音、特效和表现委托           对应演出节点触发
├─ useCardEvent                         使用书页演出时触发
└─ endCardActionEvent                   整次角色演出结束时触发
```

`BattleCardTotalResult` 中的委托虽然在演出阶段执行，但其设计用途主要是播放声音、滤镜、粒子或其他需要与动作同步的表现。例如 `SetSucceedAtkEvent` 会把事件登记到命中演出节点，而不是立即执行。若在此类委托中修改核心战斗状态，可能出现逻辑结算已经结束、死亡判断已经完成或自动演出被跳过后才生效的问题。

该管理器的原生结构围绕双方 `_enemy` 与 `_librarian` 设计，本质上是 1 对 1 演出。若需要三人以上同时动作，可复用 `MovingAction` 作为动作数据，但通常需要自行编写并行轨道或协程，不应假设向 `ActionAfterBehaviour` 多传一个单位就能扩展成多人演出。

#### 15.2 `BehaviourActionBase`

对应 `<Behaviour ActionScript="...">` 的动作脚本基类。

- `GetMovingAction(ref self, ref opponent)`：返回本次交互的动作序列。
- `SetFarAreaAtkEffect(self)`：为群攻创建 `FarAreaEffect`。
- `GetAreaAtkRolldiceDelay` / `GetAreaAtkWaitActionDelay`：群攻时序。
- `IsMovable` / `IsOpponentMovable`：控制双方是否移动。

动作脚本只负责表现层，不应在可能重放或跳过的动作事件中承担唯一的伤害逻辑。实际效果应放在书页、骰子、被动或 BUFF 的逻辑回调中。

#### 15.3 普通攻击与受击特效

- `DiceEffectManager`
  - 创建原版攻击、受击、异想体和 BUFF 特效。
  - 常用方法包括 `CreateBehaviourEffect`、`CreateDamagedEffectByBehaviour`、`CreateAbnormalityEffect`、`CreateBufEffect`。
- `DiceAttackEffect`
  - 普通骰子攻击特效基类，XML 的 `EffectRes` 最终会参与此类特效的创建。
- `AttackEffectManager`
  - 伤害数字、恢复数字、抗性文字等战斗反馈。
- `DamagedEffectManager`
  - 角色受击表现。

#### 15.4 `FarAreaEffect`

群攻特效基类，由 `BehaviourActionBase.SetFarAreaAtkEffect` 创建并交给群攻管理器推进。

常用覆写：

- `Init`：绑定攻击者并初始化对象。
- `OnEffectStart`：特效开始。
- `ActionPhase`：自定义逐帧时间轴；返回值表示该阶段是否完成。
- `OnGiveDamage`：群攻管理器要求结算伤害的时机。
- `OnEffectEnd`：特效结束。
- `OnAnimEvent` / `OnAnimSoundEvent`：动画事件。

群攻视觉时间轴与实际伤害结算是两套相互配合的状态。若要求“在爆炸帧结算”，应保证 `ActionPhase` 在正确时机触发原版结算，而不是仅在画面上播放爆炸。

### 16. 角色外观、地图与摄像机

#### 16.1 `BattleUnitView` 与 `CharacterAppearance`

- `BattleUnitView`
  - 逻辑单位的场景表现对象，管理位置、方向、角色外观、动作、皮肤切换与受击反馈。
- `CharacterAppearance`
  - 当前角色小人的实际外观，管理各动作部件、贴图、动画和角色高度。
- `SdCharacterUtil`
  - 创建原版与工坊皮肤外观的工具类。
- `WorkshopSkinDataSetter`
  - 工坊皮肤贴图与动作数据的设置组件。

判断当前实际使用的工坊皮肤时，`CharacterAppearance.resourceName` 并不总能代表皮肤名称：标准工坊皮肤可能使用通用预制体且以空字符串初始化。若需要确认当前外观，检查 `WorkshopSkinDataSetter` 当前动作部件实际使用的 `spritePath` 通常更可靠。

#### 16.2 `BattleSceneRoot` 与 `MapManager`

- `BattleSceneRoot`
  - 管理当前战斗地图对象、楼层地图、特殊地图、EGO 地图及战斗开始/结束场景动画。
- `MapManager`
  - 单张地图的基类，可覆写 `OnWaveStart`、`OnRoundStart`、`OnRoundEnd`、`OnStartRollSpeedDice`、`OnStartUnitMoving`、`ReviseTransform` 等。

不同地图可能通过 `MapManager.ReviseTransform` 或自身缩放修改场景对象的坐标与比例。制作依赖世界距离的特效时，应检查当前地图的缩放，而不要只按标准接待地图的绝对数值设计。

#### 16.3 `BattleCamManager`

`BattleCamManager : SingletonBehavior<BattleCamManager>` 管理战斗背景、角色、特效与 UI 等相机及其聚焦、投影、缩放和后处理。

常用方法：

- `FollowUnits`、`FollowOneUnit`：聚焦单位。
- `ChangeCamProjection`：透视/正交切换。
- `ZoomAction`、`TiltCam`、`ShakeCam`：缩放、倾斜与震屏。
- `AddCameraFilter<T>`、`RemoveCameraFilter<T>`：在特效相机上挂载或移除滤镜。
- `SetFilter`、`VignetteCharacterCam`、`BlurCharacterCam`：原版后处理。
- `GetAllCamera`、`mainCam`：取得相机。

游戏同时使用多个相机和图层。特效放入不同 Layer 后可能由不同相机渲染，并受到不同后处理、裁剪和排序规则影响；“Unity 编辑器里正常、游戏内过曝或色差”往往与相机栈、颜色空间、Bloom 和材质叠加共同有关。

### 17. UI、提示条目与本地化数据

#### 17.1 战斗 UI

- `BattleManagerUI`
  - 战斗 UI 总入口，常通过 `SingletonBehavior<BattleManagerUI>.Instance` 获取。
- `BattleUnitInformationUI`
  - 单位信息面板。
- `BattleUnitCostUI`
  - 光芒槽位显示。
- `BattleDiceCardUI`
  - 战斗书页 UI。
- `BattleCardTotalResult`
  - 记录骰子结算与用于战斗结果显示的数据。
- `BattleUnitModel.ShowPassiveTypo`
  - 在战斗对抗 UI 中显示某个被动触发条目。
- `BattleUnitModel.ShowTypoTemporary`
  - 显示临时效果条目，可传递显示参数。

若需要“效果生效时在对抗 UI 下方显示条目”，优先查找原版相似被动调用 `ShowPassiveTypo` / `ShowTypoTemporary` 的位置，并确认调用时仍处于一次骰子结算上下文。

#### 17.2 脚本实例创建

`AssemblyManager : Singleton<AssemblyManager>` 负责按 XML 中的脚本字符串查找并创建 MOD 与原版脚本实例：

- `CreateInstance_DiceCardSelfAbility`
- `CreateInstance_DiceCardAbility`
- `CreateInstance_BehaviourAction`
- `CreateInstance_PassiveAbility`
- `CreateInstance_EnemyTeamStageManager`

当 XML 引用没有报编译错误但游戏内效果完全不触发时，应优先检查：

1. XML 中的 `Script` / `ActionScript` / `ManagerScript` 是否与类名后缀一致。
2. 类是否继承正确的基类。
3. DLL 是否成功加载并部署到目标 MOD。
4. `AssemblyManager` 是否能在已加载程序集里找到该类型。

#### 17.3 静态 XML 与本地化单例

常用数据单例：

- `ItemXmlDataList`：战斗书页 XML 数据。
- `BookXmlList`：核心书页 XML 数据。
- `PassiveXmlList`：被动 XML 数据。
- `DeckXmlList`、`StageClassInfoList` 等：卡组与舞台数据。
- `BattleCardAbilityDescXmlList`：书页自能力与骰子能力描述。
- `BattleEffectTextsXmlList`：BUFF / 关键词文本。
- `PassiveDescXmlList`：被动名称与描述。
- `BattleCardDescXmlList`：战斗书页名称及固定描述。
- `EmotionCardXmlList`：异想体书页静态定义与候选查询。
- `EmotionEgoXmlList`：楼层 EGO 候选到战斗书页的映射。

原版大量管理类使用 `Singleton<T>.Instance`，场景中的 `MonoBehaviour` 管理器多使用 `SingletonBehavior<T>.Instance`。两者不是同一套基类，访问时应按实际继承关系选择。

### 18. 音频管理

- `SoundEffectManager`
  - 播放一般音效：`PlayClip(string/AudioClip, bool loop, float volume, Transform parent)`。
  - 指定 `parent` 时播放对象会随父对象销毁；若特效对象结束早于音频，应使用独立播放对象或不挂载到短生命周期特效节点。
- `BattleSoundManager`
  - 战斗 BGM、原版枚举音效及战斗音量管理。
  - 常用 `PlaySound`、`ChangeEnemyTheme`、`SetFxVolumeRatio`。

自定义 WAV 还取决于 MOD 自己的音频加载器是否支持其编码格式。能成功读取文件不等于 Unity 一定能正确解析所有 WAV 编码，出现无声时应同时检查格式、采样率、声道、响度和播放对象生命周期。

### 19. 常用战斗生命周期速查

不同系统的同名回调通常由 `BattleUnitModel` 在同一事件中依次分发，但精确先后顺序必须查看原方法。下面只用于快速选入口：

| 需求 | 优先检查的回调 / 类 |
|---|---|
| 单位创建 | `PassiveAbilityBase.OnUnitCreated`、`OnCreated`、`BattleUnitModel.OnCreated` |
| 每波次开始 | `PassiveAbilityBase.OnWaveStart`、`EnemyTeamStageManager.OnWaveStart`、`MapManager.OnWaveStart` |
| 每幕开始 | `OnRoundStart`、`OnRoundStartAfter`、`StageController.RoundStartPhase_*` |
| 情感硬币与单位情感升级 | `BattleUnitEmotionDetail.CreateEmotionCoin`、`CheckLevelUp` |
| 队伍情感等级与异想体书页选择 | `EmotionBattleTeamModel`、`StageLibraryFloorModel.StartPickEmotionCard` |
| 异想体书页持续能力 | `BattleEmotionCardModel`、`EmotionCardAbilityBase` |
| 个人特殊书页 / 个人 EGO | `BattlePersonalEgoCardDetail` |
| 楼层 EGO | `EmotionEgoXmlList`、`SpecialCardListModel` |
| 速度骰子数量 | `SpeedDiceNumAdder` |
| 速度骰子点数 | `GetSpeedDiceAdder`、`BattleUnitModel.RollSpeedDice` |
| 抽牌 / 手牌 | `BattleAllyCardDetail`、`OnDrawCard` |
| 选择并配置书页 | `BattlePlayingCardSlotDetail.AddCard`、`DiceCardSelfAbilityBase.OnApplyCard` |
| 战斗开始 | `OnStartBattle`、`OnStartBattleAfterCreateBehaviour` |
| 投掷前加成 | `BeforeRollDice`、`BattleDiceBehavior.ApplyDiceStatBonus` |
| 修改最终骰子结果 | `ChangeDiceResult`、`BattleDiceBehavior.UpdateDiceFinalValue` |
| 拼点胜负 | `OnWinParrying`、`OnLoseParrying`、`OnDrawParrying` |
| 命中 | `OnSucceedAttack` / `OnSuccessAttack`（不同基类拼写不同） |
| 造成伤害前后 | `BeforeGiveDamage`、`AfterGiveDamage`、`BattleDiceBehavior.GiveDamage` |
| 受到伤害 | `BattleUnitModel.TakeDamage`、`OnTakeDamageByAttack` |
| 混乱伤害 | `BattleUnitBreakDetail.TakeBreakDamage` |
| 击杀 / 死亡 | `OnKill`、`OnDie`、`BattleUnitModel.Die` |
| 幕结束 | `OnRoundEnd_before`、`OnRoundEnd`、`OnRoundEndTheLast` |
| 群体攻击 | `BattleFarAreaPlayManager`、`FarAreaEffect`、群攻专用能力回调 |
| 动作演出 | `BehaviourActionBase`、`RencounterManager` |

### 20. 按需求快速定位原版实现

面对一个新效果时，建议按以下顺序定位：

1. 在 BaseMod XML 中找语义最接近的原版书页、骰子、被动或舞台脚本名称。
2. 根据 XML 的 `Script`、`ActionScript`、`ManagerScript` 在反编译目录中搜索对应类。
3. 阅读该类继承的基类回调，确认事件时机。
4. 反查调用该回调的 Detail 或 Manager，确认汇总规则与先后顺序。
5. 只有基类没有合适入口时，再考虑 Harmony Patch 更上层的结算方法。

常用搜索示例：

```powershell
# 查找某个脚本类
rg -n "class DiceCardAbility_脚本名" decomp_all

# 查找某个回调由谁调用
rg -n "\.BeforeRollDice\(" decomp_all

# 查找某个字段的读取与写入位置
rg -n "ignorePower" decomp_all

# 查找原版所有群攻动作脚本
rg -n "SetFarAreaAtkEffect" decomp_all
```

常见需求与起点：

- 改变一颗骰子的威力、点数范围或伤害：`BattleDiceBehavior`、`DiceStatBonus`。
- 改变整张已配置书页：`BattlePlayingCardDataInUnitModel`。
- 操作手牌、抽牌、弃牌、消耗：`BattleAllyCardDetail`。
- 添加或维护个人特殊书页与个人 EGO：`BattlePersonalEgoCardDetail`。
- 添加或维护楼层共享 EGO：`SpecialCardListModel`、`EmotionEgoXmlList`。
- 修改异想体书页选择或能力：`StageLibraryFloorModel`、`BattleUnitEmotionDetail`、`EmotionCardAbilityBase`。
- 操作光芒：`BattlePlayingCardSlotDetail`。
- 添加或继承状态：`BattleUnitBufListDetail`、`BattleUnitBuf`。
- 动态添加被动：`BattleUnitPassiveDetail`。
- 改写首领阶段和特殊胜负：`EnemyTeamStageManager`、`StageController`。
- 改写普通拼点逻辑：`BattleParryingManager`。
- 改写单方面攻击：`BattleOneSidePlayManager`。
- 改写群攻：`BattleFarAreaPlayManager`、`FarAreaEffect`。
- 改动作、位移与受击姿势：`BehaviourActionBase`、`RencounterManager`。
- 改皮肤与动作贴图：`BattleUnitView`、`CharacterAppearance`、`WorkshopSkinDataSetter`。
- 改地图与镜头：`BattleSceneRoot`、`MapManager`、`BattleCamManager`。
- 改战斗 UI：`BattleManagerUI` 及对应子 UI 类。

### 21. Harmony Patch 的选择原则

Harmony 适合处理原版基类没有暴露回调、需要修正全局读取结果或必须改变私有流程的情况。

选择 Patch 点时：

- 优先 Patch 语义最窄、参数最完整、调用次数明确的方法。
- Prefix 适合改参数、阻止原方法或临时准备状态。
- Postfix 适合读取原结果并作补充或修正。
- Transpiler 可替换字段读取或局部 IL，但更依赖原版指令结构，维护风险最高。
- 高频汇合点如 `BattleDiceBehavior.UpdateDiceFinalValue` 容易与其他 MOD 冲突；若能在 `ApplyDiceStatBonus`、被动或能力回调解决，应优先使用更窄入口。
- Patch 私有字段时可使用 `AccessTools.Field`，但应核对字段类型、空对象和对象生命周期。

当前这类入口通常在初始化器中执行：

```csharp
Harmony harmony = new Harmony("唯一的补丁ID");
harmony.PatchAll();
```

### 22. 反编译源码的用途与限制

反编译缓存主要用于确认：

- 原版类、方法、字段、枚举是否存在。
- 某个功能是由 XML 直接读取，还是由代码动态处理。
- 某个 UI 或战斗流程入口在原版的哪一层。
- 回调的真实调用顺序、返回值汇总方式和异常处理。
- 当前项目的补丁是否贴在合适的位置。

反编译 C# 不是原始源码。局部变量名、部分语法结构和编译器生成代码可能与开发时源码不同；遇到可疑逻辑时应结合调用方、IL 或运行日志交叉确认。`decomp_all` 中还可能包含不同命名空间下的同名 XML 类型，例如 `LOR_DiceSystem.DiceCardXmlInfo` 与 `CustomInvitation.DiceCardXmlInfo`，引用时要确认命名空间。

### 23. 常见代码实现层级

通常分为以下几层：

- 纯 XML 配置
  - 书页、核心书页、敌人、接待、卡组、掉落。
- 书页 / 骰子逻辑类
  - `DiceCardSelfAbility_前缀`。
  - `DiceCardAbility_前缀`。
- 被动类
  - `PassiveAbility_前缀`。
- BUFF 类
  - `BattleUnitBuf_前缀`。
  - `BattleDiceCardBuf_前缀`。
- 特效类
  - `DiceAttackEffect_前缀`。
  - `BehaviourAction_前缀`。
  - `FarAreaEffect_前缀`。
- 舞台规则
  - `EnemyTeamStageManager_前缀`。
- 流程补丁
  - Harmony Patch。

尽量把逻辑放在能够准确表达语义的最低层：单颗骰子效果放骰子能力，整张书页效果放书页自能力，角色持续状态放 BUFF，角色固有效果放被动，整场规则放舞台管理器。这样比将所有逻辑集中在 Harmony Patch 中更容易维护。

### 24. 常见的自定义本地化读取内容

DLL 初始化器常见会读取：

- `EffectTexts`
- `BattleCardAbilities`
- `BattleDialogues`
- `etc`
- `BattlesCards`
- `CharactersName`
- `Books`
- `DropBooks`
- `StageName`
- `PassiveDesc`

其中部分语言分支会覆盖：

- 书页名
- 角色名
- 书籍名
- 掉落书名
- 舞台名
- 被动描述
- BUFF 文本
- 书页效果描述

### 25. 常见文本标准化写法

效果描述常见标准写法：

- `[使用时]`
- `[命中时]`
- `[投掷前]`
- `[拼点胜利时]`
- `[拼点失败时]`
- `[每一幕开始时]`
- `[每一幕结束时]`

---

## 三、BaseMod 原版 XML 参考数据

### 1. 路径

BaseMod 提供游戏原版 XML 数据的导出备份。其目录由前文定位出的 `$managedRoot` 派生：

```powershell
$baseModRoot = Join-Path $managedRoot 'BaseMod'
```

等价的相对位置为 `<游戏根目录>\LibraryOfRuina_Data\Managed\BaseMod`。使用文件搜索、反编译辅助脚本或 XML 对照脚本时，应传入 `$baseModRoot`，不要写死盘符。

### 2. 目录结构

```
BaseMod
├─ StaticInfo            ← 原版游戏静态数据（XML）
│  ├─ Card               ← 战斗书页（DiceCardXmlRoot）
│  ├─ CardDropTable      ← 书页掉落表
│  ├─ Deck               ← 卡组定义
│  ├─ DropBook           ← 掉落书定义
│  ├─ EmotionCard        ← 异想体书页（情感卡）
│  ├─ EmotionEgo         ← EGO 书页
│  ├─ EnemyUnitInfo      ← 敌方单位信息
│  ├─ EquipPage          ← 核心书页（含司书/敌方）
│  ├─ FormationInfo      ← 编队信息
│  ├─ GiftInfo           ← 异想体饰品
│  ├─ PassiveList        ← 被动定义
│  ├─ StageInfo          ← 舞台/接待信息
│  └─ ...
├─ Localize              ← 原版本地化文本（cn / en / jp / kr）
│  ├─ BattleCardAbilities ← 书页/骰子效果描述
│  ├─ BattlesCards       ← 书页名称
│  ├─ Books              ← 核心书页名称
│  ├─ CharactersName     ← 角色名称
│  ├─ EffectTexts        ← BUFF/关键词描述
│  ├─ PassiveDesc        ← 被动名称与描述
│  ├─ StageName          ← 舞台名称
│  └─ ...
└─ Documents             ← BaseMod 开发文档与示例
```

### 3. 常见复用场景

- **复用游戏原版的骰子效果脚本**：原版 `<Behaviour>` 中使用的 `Script` 值（如 `burn2atk`、`powerUpNext1pw`、`repeat3` 等）在 StaticInfo/Card 中可以找到大量参考
- **参考原版被动的 Script 参数格式**：StaticInfo/PassiveList 中有完整的原版被动定义
- **复用原版异想体书页**：StaticInfo/EmotionCard 中有所有异想体书页的 XML 定义，可直接引用其 ID
- **参考原版敌人的卡组配置**：StaticInfo/Deck 中有各敌人的卡组
- **参考原版的本地化文本格式**：Localize 目录中完整覆盖了四语言文本，可参考其 ID 对应关系和组织方式
- **参考原版核心书页的属性格式**：StaticInfo/EquipPage 中有司书页和敌方页的完整属性定义
