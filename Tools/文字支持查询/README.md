# Library of Ruina 文字支持查询

离线查询《废墟图书馆》原版核心TMP字体的字符覆盖，帮助MOD本地化与自动翻译选择可显示的文字和符号。覆盖简中、繁中、英文、日文、韩文、其他语言默认分支，以及额外的数字/特殊UI字体。

## 打开页面

用现代浏览器打开 `index.html`。不需要启动游戏、安装软件或联网。必须保留 `assets` 目录的相对位置。

1. 选择语言与显示位置，再粘贴文本。
2. 查看缺字、默认字体候选及其实际图集字形。
3. 使用筛选、分页、标点浏览及多语言对照表选取符号。
4. 可导出JSON报告和缺字清单；页面只提出替代候选，不自动改动文字。
5. “全部原版核心TMP字体”中可手动选择其他字体；此时语言/位置不再决定上方检查的主字体。

## 查询状态

| 状态 | 含义 |
| --- | --- |
| primary | 主字体直接收录 |
| local_fallback | 主字体明确绑定的本地备用字体收录 |
| global_fallback | TMP配置的全局备用字体收录（本次提取中列表为空） |
| default_only | 仅TMP默认字体候选收录，不保证该UI一定回退到它 |
| missing | 本次查询范围中未收录 |

`--strict` 或取消“显示默认字体候选”会排除 `default_only`，便于翻译时采取较保守的符号选择。它仍保留本地与全局备用字体。

资产覆盖不等于所有界面最终显示的保证。字体替换MOD、特定控件、字重、富文本字体标签、材质与运行时设置可能改变显示结果。本工具按Unicode码点检查，不自动进行NFC/NFKC规范化，不执行TMP完整排版，也不检验富文本标签语法或翻译语义。默认字体候选和字符覆盖必须分开判断。

## 语言与位置路由

路由依据原版 `LocalizedFontSetter` 代码及 `level2` 场景的实际序列化引用：

| 语言 | FONT_HEAD | FONT_BODY |
| --- | --- | --- |
| cn / trcn | NotoSansCJKsc-Regular 的7个静态分片 | NotoSerifCJKsc-Regular 的7个静态分片 |
| en / kr | Arita-buriM Fast SDF及本地备用 | SeoulNamsanLong_B Fast SDF及本地备用 |
| jp | 07LogoTypeGothic7_TTF 的3个静态分片 | ShipporiMincho-TTF-Regular 的6个静态分片 |
| 其他语言默认分支 | NotoSerifCJKkr-Medium SDF | NotoSansCJKkr-Bold SDF |

原版UI调用依据：

- `BattleDiceCardUI.Start/OnEnable`：简中/繁中卡名用HEAD，其他语言卡名用BODY；书页效果用BODY。
- `BattleDiceCard_BehaviourDescUI.OnEnable`：骰子效果用BODY。
- `KeywordUI`：关键词名称/说明用BODY。
- `UIBattleOverlayManager`：战斗BUFF悬浮名称/说明用HEAD。
- `UIBattleOverlayManager_Card`：卡片悬浮说明用HEAD；可手动选择FONT_HEAD查询。
- `UITextDataLoader`：按控件的原始字体分类切换，并非所有UI描述都固定用BODY。

英文与韩文共用默认语言字库，简中与繁中共用默认语言字库。其他语言默认分支是代码的fallback分支，不表示每个其他语言的独立本地化包都经过验证。未逐个验证每个UI组件；游戏/MOD可能使用自定义字体。

## 批量查询

`query.py` 只需要Python 3.9或更高版本的标准库。

```powershell
python query.py --lang cn --role page_desc --text '震颤×3、保存÷2'
python query.py --lang jp --role card_name --file translation.txt --strict
python query.py --lang trcn --xml 'C:\你的MOD\Localize\trcn' --json --out report.json
python query.py --lang en --role page_desc --file translation.txt --json --fail-on-missing
```

- 语言：`cn`、`trcn`、`en`、`jp`、`kr`、`default`。
- 位置：`card_name`、`page_desc`、`dice_desc`、`keyword`、`buff_tooltip`、`head`、`body`。
- 输入：`--text`、UTF-8文本 `--file`、`--stdin`，或 `--xml` 文件/目录。
- 默认剔除识别到的TMP富文本标签；`--literal` 可以保留标签文字进行检查。
- XML模式读取Desc、Name、LocalizedName、BookName、非纯数字Text；不检查脚本ID、资源路径和XML标签。
- XML可包含多个UI类型。若需要严格检查卡名和正文，请分别按相应role检查，或在翻译流程中逐字段调用。
- `--out` 保存UTF-8报告；使用 `--fail-on-missing` 时，发现缺字会返回退出码1。
- 默认字体候选不算missing；结合 `--strict --fail-on-missing` 可让此类字符也触发失败。
- 换行、回车、制表符忽略；空格及其他Unicode空白仍按字符表检查。

Python中可直接调用：

```python
from query import FontIndex

index = FontIndex()
report = index.query('翻译后的描述', lang='cn', role='page_desc', allow_default=False)
missing = [item for item in report['characters'] if item['status'] == 'missing']
```

也可读取 `coverage.json` 接入其他语言的翻译工具，其中包含所有字体的codepoints、本地备用链、语言配置与UI路由。`标点支持对照.csv` 可供人工或脚本快速查询。

## 实际字形与导出数据

- 页面顶部字符标签由浏览器字体显示；画布中的字形来自游戏原始SDF图集。
- 图集使用简化阈值预览，不能代替游戏内描边、阴影和最终材质效果。浏览器限制本地canvas读像素时，使用无需读像素的浅色距离场预览。
- 全部39个TMP资产均保留字符表与图集。本次扫描所有核心 `*.assets` 和数字命名的 `level` 场景，没有在其中发现其他TMP字体；不包括创意工坊MOD、运行时新建字体或第三方字体替换。
- 本次提取的字体均为静态字库。原始OTF/TTF拥有的字形不等于TMP静态图集拥有的字形，因此分享包不需要附带原始OTF。
- 来源为本机Windows版游戏，Unity 2019.3.15f1；资产路径和PathID均保存在索引中，游戏更新后建议重新提取。

## 重新提取

仅重建数据时需要UnityPy、Pillow及UnityPy的TypeTreeGenerator依赖；普通网页和命令行查询不需要这些库。

```powershell
python extract.py --game '你的Library Of Ruina游戏根目录'
```

提取程序只读取游戏文件，输出字体图集与索引，不修改游戏。重新提取后若字库发生变化，需重新生成或重新核对静态CSV；页面与query.py读取的是新索引。

## 字库覆盖数量（主字体与本地备用的并集）

| 语言 | 标题 | 正文 | 卡面名称 |
| --- | ---: | ---: | ---: |
| 简中 / 繁中 | 27,598 | 27,598 | 27,598 |
| 英文 / 韩文 | 11,512 | 11,512 | 11,512 |
| 日文 | 8,401 | 14,276 | 14,276 |
| 其他语言默认分支 | 21,475 | 32,774 | 32,774 |

数量是不同Unicode字符映射数，不等同于可见字形数；控制字符、空格可能有映射但无可见墨迹。默认字体候选未计入上述数量。
