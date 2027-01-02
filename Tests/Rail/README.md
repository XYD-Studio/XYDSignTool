# 铁路标识增补步骤

先读[开发交接](../../Docs/铁路标识AI交接.md)。本页供开发时按需查阅。下列路径相对于仓库根目录。只编译现有插件时可直接跳到第 4 节。

## RailStudio 自建图库与自由编辑

操作说明见[图库与自由编辑](../../Docs/铁路标识图库与自由编辑.md)。新增用户模板和状态只需操作窗口。后文的 Python 生成步骤用于开发内置目录。四个空白框架随两个 C# 项目嵌入。若需改动动态框的夹点，在本目录运行 `python studio_seed.py` 后重新构建。普通安装无需 Python。

在独立输出目录用下文的 MSBuild 命令生成 RailTest.dll，另将本次构建的 XYDRail.dll 放在旁边。测试命令仅供测试程序集调用，均在公制空图或样图副本上运行。

- `XYDSTUDIOCDR` 使用环境变量 `XYD_TEST_CDR` 指向 work-20261230-02 的 inc.cdr。读取完整原稿，用第 1 页的出站口和站台作为固定测试数据，输出独立示例库、临时组件数据与三份 DWG。
- `XYDSTUDIOTEST` 测排版、交互、版本、DWG、动态转曲与普通块恢复，并输出 1 和 100 个引用的图纸。另设 `XYD_STUDIO_FIXTURES` 时，从其 studio-cdr、native-smoke 子目录读取已生成的样例和夹点测试结果，增加图稿更新和离线刷新检查。
- `XYDSTUDIOBASE` 逐项试插允许追加状态的内置标识。核对 studio.txt 含 COMPLETE 且无 FAIL，同时执行 AUDIT。
- `StudioNativeCheck.cs` 必须单独编译，只引用 acdbmgd、acmgd、accoremgd。在未加载插件的 2024 核心控制台中打开 studio-live.dwg 副本，加载检查 DLL，运行 `XYDNATIVEONLY`。保存 native-grips.dwg，并复核 native.txt。
- `XYDSTUDIOVIEWS` 在单独目录处理 studio、cdr 两套 live、curves、final 文件，调整副本初始视图并复开检查元数据和算量。保持原始输入可重复使用。

## 2027-01-02 增量与回归

本轮内置目录为 64 种、243 个原生状态、279 个摆放示例。发光 36 种、88 态、122 例。不发光 28 种、155 态、157 例。原 0–61 编号不变。使用最新保存副本对应的 1877 个顶层对象与 5219 条 PDF 路径，在工作目录运行 `python Tests/Rail/extract_0102.py <工作目录>`，核对输出的 jan02.json 后放到本目录。保留之前的输入文件。在本目录执行 `python -B studio_seed.py` 和 `python -B templates.py`，然后重新编译 XYDRail.dll 和两个托管项目。框架图形支持分别设置四角。

用公制空图副本运行 `XYDALLFREE` 和 `XYDFREESELECT`。另用空图依次运行 `XYDFRAMEVIEWS`、`XYDATTRTEST`、`XYDREGIONTEST`、`XYDREGIONUI`、`XYDFRAMETEST`、`XYDCOACHEDIT`，核对 revision.txt。用单独编译的 `XYDNATIVEONLY` 在未加载 XYD 的进程中验证 edited.dwg。用 `XYDINKTEST` 生成全套 DWG 并验证 279 个示例。旧版 275 例仍用于历史交付回归。

## 接手时只读核对

在仓库根目录用以下命令核对当前目录及打印窗口。它不导出 CDR，也不重写模板。Rail1230A 应输出发光 34 种 84 状态、不发光 28 种 155 状态、总计 62 种 239 状态、275 个示例。若对比时工作树已有增量，先确认变更来源，保留已有修改。

```powershell
@'
import sys
sys.path.insert(0, "Tests/Rail")
from library import library, unlit
from windows import windows
for dark, name in [(False, "发光"), (True, "不发光")]:
    group = [d for k, d in enumerate(library) if (k in unlit) == dark]
    print(name, len(group), sum(len(d.states) for d in group))
rows = list(windows())
assert len(rows) == 279 and sum(len(d.states) for d in library) == 243
print("总计", len(library), sum(len(d.states) for d in library), len(rows))
'@ | python -B -
```

图册编号从 1 开始，类型和打印窗口从 0 开始。图册第 59 种对应 `kind=58`。兼容模板 `legacy_guide` 由生成器追加在目录之外，不能计入全套。本轮新增的类型为 `kind=62,63`，后续从 64 起。检查 `unlit` 的实际成员，追加不发光类型时显式登记，避免把 58 改成不发光。

## 1. 留存同一份原稿的两种数据

新版 CDR 保存后，在仓库外建独立目录，只处理原稿副本。Rail1228 是 CorelDRAW 25 第 1 页，纸面 2000 × 2000 mm，1,619 个顶层对象、4,675 条 PDF 绘图记录。上版 V2.2.0 为 1189 × 841 mm，439 个顶层对象、1,332 条绘图记录。新稿数量可以不同。

- **cdr.json**　按 `Pages(1).Shapes` 顺序记录 `i`（从 1 开始的层级编号）、`t`（类型）、`box`（LeftX、BottomY、SizeWidth、SizeHeight，纸面毫米）。组 `t=7` 把子项递归放在 `grp`，文字 `t=6` 记录 Story 的 `text/font/pt`。旧脚本只接受 `Unit == 1` 的英寸文档，坐标乘 25.4。其他单位先换算。
- **source.pdf**　以同一副本导出，保持页面原尺寸、矢量图形及可编辑文字。上一版用 `PDFSettings.TextAsCurves=False` 和 `PublishToPDF`。检查页码、裁切、色彩、文字是否已转曲。不要复用已有的临时 CDR 副本。
- 对照虚线框、块名、说明和预览图，记录“块名 → 状态 → 左/屏/右等面板 → 每个面板背景路径序号”。PyMuPDF 的 `get_drawings()` 从 0 编号，和 CDR 对象编号是两套数据。PDF 原点在左上，CDR 基线坐标自左下量起。旧版 `extract.py::panel` 写有页高 841 和小幅对位补偿，换页或换导出方式时用已知牌框复核。

## 2. 增量提取，不覆盖旧图库

已实测 Python 3.12、PyMuPDF 1.26.7、Shapely 2.1.2、fonttools 4.53.1、ezdxf 1.3.5。用 Corel COM 时另需 pywin32。本机字库路径在 `extract.py` 的 `fonts`。商业字体文件和整份 CDR 不进仓库。

**重要**　`extract.py` 底部直接执行旧版面板清单、落地牌路径范围及覆盖写入。仅重放旧稿才可在副本目录直接运行 `python extract.py <含两个文件的目录>`。新稿应先复制提取脚本和 `paths.py` 到工作目录，保留 `panel` 等函数，把旧清单、旧编号特例和落地牌处理换成新映射。先输出独立增量文件，审查后再合并。

- `catalog.json` 保留每个面板的实物宽高、RGB 底色、文字框与字体度量、图标轮廓。`paths.py` 负责曲线采样和圆弧拟合。PDF 点数换算成实物毫米用 `100 × 25.4 / 72`，已提取的坐标不要再乘 100。
- **面板键和每个图标的 art[0] 都要避免与旧内容冲突**。通用模板用图标编号命名 `XYD_RAIL_CDR_<编号>`，撞号可能在旧图里复用错误图标。新面板和不同图形采用新编号，保留可追溯的源序号映射。旧稿客运值班室、商务候车、LED 的特殊过滤仅适用于原序号。
- 在 `library.py` 最后追加 `add(...)`。例如 `add('示例','plain',1500,600,[90001,90002],['横排','上下排'])` 中两个编号要换成已合入的面板键。函数自动补 `XYD-` 和“标识”。每一状态对应一个面板项，默认尺寸按毫米。
- `plain` 为普通牌，`gate` 为中间主组加侧组，`screen` 用 `(左,屏,右)` 和屏宽高，缺侧用 0。`split` 用左右面板对，`floor` 按结构件组装。新增相近类型时复核 `templates.py` 的 `kind` 特例、左右分区阈值、文字色和 `RailSign.cs` 的 `DefaultDimensions/Validate`。旧版 0、1、2 使用 `paths.json` 和 C++ 专用计算。

### Rail1228 的数据边界

- `python Tests/Rail/extract_1228.py <工作目录>` 只适用于 2026-12-28 这次导出。目录中须有同源的 cdr.json、source.pdf，输出 increment.json，检查后再复制回 Tests/Rail。图面文字的 PDF 偏移约 0.0826 mm，发光乘 100、不发光乘 10、挡墙乘 100。172 份面板数据包含动静组合的左右牌和屏幕。字体测量依赖本机 f017.ttf 和 Arial。常规模板重编译不用再读取字体。
- 旧版 0–25 从原来的 paths.json、catalog.json 取图。26 复用 screen 动作，27–57 使用增量版面和独立的 `XYD_RAIL_ART2_` 图形命名。图标绘制次序、无底色的局部镂空、圆角填充见 `templates.py::artblock/rounded`。保留 PDF 原始序号，后续版本另取图形前缀。图形编号和图块类型下标互相独立。
- `library.py` 的 unlit_start 当前为 30。追加类型时检查 `templates.py` 的分类编码、位置分支和 `preview.py` 的目录分页，同时更新下方测试。车厢位置标 82 个状态均为固定图形，不用文字独立掩码。多行可编辑文案按行分槽，竖排和等间距字用隐藏属性驱动轮廓。
- `Sign.Read` 支持三段旧记录与追加状态、圆角、底色的六段记录。Rail1229 的排版定义使用 flow2 签名，刷新时只升级签名过期或需纠正原始拼写的定义。请保留 `Sign.RevisedLayout` 的例外和旧版数据读取路径。按字族绑定独立样式，保留已转曲槽的历史字体。当前 DWG 全图统一后的插入字体存于命名对象字典 `XYD_RAIL_INSERT_FONTS`，取消操作回滚同一事务。

### Rail1230A 版式、方向与可逆转曲

- 在仓库外的制作副本目录准备 cdr.json、source.pdf。仅重放这批源序号时运行 `python Tests/Rail/extract_1230.py <目录>`。核对 50 个面板后使用 dec30.json。保留 catalog、increment、guides 和历次兼容模板。
- library.py 的 revised 与 previous 保留旧模板，routes 设置各组方向默认值，views 列出 275 个示例。每组编码按箭头、图标、箭头侧、图文顺序保存。方向从 1 向上开始顺时针到 8，0 隐藏箭头，9 表示无此组件。末两位的 1、2 表示前后。改动时同步检查 C# Sign.Samples、RailDialog、Flow.inl、windows.py 和打印范围。
- 动态标识的 XYD_RAIL_V2 新增 R3 和方向字段，兼容模板索引只在生成时使用。每个有可变文字的块参照保存 XYD_RAIL_TEXT XRecord，版本 1。禁止使用全图表或 ObjectId 作为恢复依据。03 保存各状态信息，04、05 只恢复当前版式。导出时复开核对记录、保护和数量。
- 空图运行 XYDREVTEST、XYDROUTEUI。测试 DLL 旁放置 curves-view.dwg、final-view.dwg、AllFinal275_t3.dwg 三个独立副本，依次运行 XYDREVFILES 和 XYDREVOUT。另开空图运行 XYDREVALL，确认三份图纸各恢复 187 个实例并复开。检查 reverse、ui、rev*、export 的 txt 日志，无 FAIL，三版各含 187 份恢复记录。XYDBASE243 分别测试 Rail1229B 01 和 03。另运行 `python Tests/Rail/check_directions.py <XYDRail.dll绝对路径>` 测独立方向，第二个可选参数是同批打印构建的原生 DLL。
- EXPLODE 回归使用独立副本，后接 AUDIT。跨图已有同名块时核对目标定义，不能以能读取元数据替代画面复核。

### Rail1229B 站台指引修订（历史）

- `python Tests/Rail/extract_guides.py <工作目录>` 绑定 2026-12-29 09:31 原稿，校验 1,629 个对象及 4,693 条 PDF 绘图记录。使用相同副本导出的 cdr.json 和 source.pdf，复核后将生成的 guides.json 放到 Tests/Rail。以 90000 加该页路径号作为发光面板及图形编号。继续保留 catalog.json、increment.json。
- `library.py` 中 0–29 与 58 是发光，30–57 是不发光。添加类别时显式维护 unlit。58 虽然追加在末尾，但使用普通牌布局。今后以版式而非编号判断模板分支。第 5 种独立指引牌的文字列按原稿靠右。
- 19 保留原 14 个槽并追加 2 个。22 新版为 3 状态、21 槽，旧版 4 状态、32 槽使用目录之外的兼容模板。生成器在可插入目录之后编译 legacy_guide。Sign.TemplateIndex 根据目录长度定位，DWG 中仍写入 22。对已读出的单个标识请用 s.Pages，以兼容旧图。旧版保持 flow2，四类改版使用 guide1。
- 对 Rail1229 旧版 01 和 03 副本分别执行 XYDGUIDEOLD 和 XYDGUIDECURVES。核对 guides.txt 和 guidecurves.txt。对 Rail1228 的 01 执行 XYDREFRESH1228。旧图专项数量 74 和 238 都保留。该批图册和交付复核按 243，天正样图名 AllFinal243_t3.dwg。
- 当前图册还会生成 changes.pdf，新增或重排后同步更新该单页和样本索引。XYDBGTEST 继续使用固定 238 实例对照图。

## 3. 生成模板并保证旧图可读

```powershell
$env:PYTHONUTF8 = '1'
Push-Location Tests/Rail
try {
    python -c "from library import library as a; print(len(a), sum(len(x.states) for x in a))"
    python templates.py
    if ($LASTEXITCODE -ne 0) { throw '模板生成失败' }
} finally { Pop-Location }
```

- `templates.py` 和 `dyn.py` 写出 `Native/Rail/RailData.bin`。`Rail.rc` 把它嵌入 C++ DLL。每类型生成无底、配色、遮罩、两者并用共 4 套模板，另存槽位及排版数据。提交源数据、脚本变更和新资源。不要手改二进制。重复生成可能有不同的 DXF 标识符，优先比较解析后的目录、槽位、排版和打印效果。
- 原生动作、侧别夹点和可见性查 `templates.py::screenaxes/finish`、`dyn.py`。自适应查 `XYDRail.cpp::fit` 和 `Flow.inl`。字体与字形查 `Outline.h` 和 `Rail/TextOutline.cs`。文字槽位由组、属性标签、同步角色、初始值组成，角色尾数 0 中文、1 英文。模板限制每类型最多 62 个文字槽，独立状态使用 32 位掩码。
- `Rail/RailSign.cs` 的 `XYD_RAIL_V2` 扩展数据保存类型下标、槽位内容、转曲掩码等。旧类型若增加文字槽位，必须让 `Sign.Read` 在按新槽位遍历前迁移旧数组和掩码。若只改旧模板几何，注意除专门迁移的定义外，`Signature` 未包含模板版本，`Drawing.Prepare` 会复用同签名的定义。此时需设计版本迁移或重建，不能只靠“刷新标识”。
- 插入、替换和批处理查 `RailDrawing.cs`，联动与属性回写查 `Monitor.cs` 和 `Reconcile`，界面查 `RailDialog.cs`、`Core/RibbonBuilder.cs`。导出查 `Commands.cs → Delivery.cs → FinalState.cs`。临时图副本中完成转曲和固化，天正调用 `TSaveAs`。

## 4. 编译和回归

按[打包说明](../../Packaging/README.md)准备 x64、VS 2022 v143、.NET、ObjectARX 和 Inno Setup。已有 SDK 缓存时可执行下列命令。本地增补使用独立的安装包文件名，避免覆盖同版本的正式包。普通安装包不包含测试命令。

```powershell
$label = "RailLocal-" + (Get-Date -Format "yyyyMMdd-HHmmss")
pwsh -NoProfile -File Packaging/Build-AutoCADPackage.ps1 -SkipSdkDownload -InstallerVersionLabel $label
```

四组产物在 `Installer/Build/XYDSignTool.bundle/Contents`，每组需有 `XYDSignTool.dll`、`XYDRail.dll`、`XYDImageEmbed.dll`。安装包在 `Installer/Output`。

### Rail1229 的排版与编组回归

- `python Tests/Rail/check_layout.py <XYDRail.dll绝对路径>` 构建实际轮廓，检查横排双语的可见左边界差小于 0.05 mm。14 类图文牌分别加长中文和英文，核对图标与另一行的缩放比。竖排、上下居中和独立屏幕另按原稿检查。
- 在空图运行下文测试版的 `XYDLONGTEST`，用 DWG To PDF.pc3 按范围居中横向打印 long.dwg，并将 long.pdf 放入打印目录以生成长文字对照页。`XYDROWTEST` 检查外层块、复制隔离、选中及全图切换、动态和最终态导出。旧 Rail1228 的 01 副本运行 `XYDREFRESH1228` 检查纠错、手改文案和重复刷新。
- `XYDBGTEST` 对同一份原始 238 状态的 01 副本依次执行加、去、加、重复加、去，读取 timing.txt。每步含提交和重生成，另验状态与遮罩。用相同的测试方法分别编入对照版与新版，在独立进程中依次执行。
- 修改车厢图形、顺序或签名时，先构建新的原生 DLL 和测试版。在空白公制图中执行 `XYDTRAINCACHE`，不加载用户图纸。将测试 DLL 同目录生成的 Coaches.dwg 原样复制为 `Rail/CoachStates.bin`。这是 82 状态 × 配色开关 × 遮罩开关的 DWG 2018 资源，两个 csproj 均嵌入为 `XYDSignTool.Rail.CoachStates`。重新构建正式与测试 DLL，复测两种遮罩下的配色命令和复制过的车厢编组。当前缓存适用于一批至少 6 块默认字体、300 × 200、图文比例 100 的车厢牌。

### 测试版构建与执行

测试前按实际增量更新 `Library.cs`、`Proof.cs`、`windows.py` 中 275 的预期值和天正样图名。同步核对 `Fonts.cs` 的分类数量及类型集合、`preview.py` 的目录行数与单页对照、`windows.py` 的面板数据来源和范围、`check_layout.py` 的版式覆盖。旧图专项中的 74、238 和混合图 240 保持不变。继续取 Rail1229B 的 01 和 03 副本测升级，保留其 243 个原实例。用 VS 开发者 PowerShell 编译测试版，输出目录每次新建。

```powershell
$out = Join-Path $PWD ("artifacts/rail/test-" + [guid]::NewGuid().ToString("N"))
$ref = "C:\Program Files\Autodesk\AutoCAD 2024"  # 换成本机有 acdbmgd.dll 的目录
MSBuild.exe XYDSignTool.csproj /t:Rebuild /p:Configuration=Release /p:Platform=x64 /p:AssemblyName=RailTest "/p:AcadRefDir=$ref" "/p:CustomAfterMicrosoftCommonTargets=$PWD\Tests\Rail\Run.targets" "/p:OutDir=$out\\" "/p:IntermediateOutputPath=$out\obj\\"
if ($LASTEXITCODE -ne 0) { throw '测试版编译失败' }
Copy-Item Installer/Build/XYDSignTool.bundle/Contents/AutoCAD2021-2024/XYD*.dll -Exclude XYDSignTool.dll -Destination $out
```

1. 独立 AutoCAD 2024 或 accoreconsole，用新建的空白公制图 `NETLOAD` 加载 `RailTest.dll`。先跑 `XYDALLTEST`，核对 `all.txt` 的插入数量、全部状态及配色检查，执行 `AUDIT`。任何异常都需检查日志，不能只看进程返回码。
2. 用天正对 final-view.dwg 的副本实际执行 `TSaveAs`，将天正 3 文件按 `Proof.cs` 约定命名并放在测试 DLL 旁。另开空图执行 `XYDRAILPROOFALL`。核对 `compare.txt`、`dialog.png` 和遮罩对照图。该命令要求五份文件齐全，须确认 lib、color、curves、final 和天正 3 **五份**均有记录且无异常。缺少天正环境时注明未验证项。
3. 三样块回归 `XYDRAILTEST` 在另一输出目录跑，避免同名 color.dwg 覆盖全套。性能用 `XYDRAILPERF`。正式 DLL 在独立进程用 `XYD_RAIL_LIBRARY` 插入全套，再测试去遮罩、加底、加遮罩、重复加遮罩、去底。每项全图操作覆盖模型和布局，复测旧图属性、长文、状态联动和缩放。
4. 空图执行 `XYDFONTS`，然后对 V2.2.0 的 01 样图副本执行 `XYDOLD`。同目录 fonts.txt 应记录分类、单块隔离、选区、全图、重开、取消、旧图连续刷新等结果。`XYDINKTEST` 可单独重建并测试无底色 01。
5. 图库采用八列，列距 11000、行距 3100。打开视图由 Library.cs 设置，交付用 *-view.dwg。以 0,0 为首块中心，分别对配色版和动态转曲版的副本在 accoreconsole 运行 `windows.script(0,275,"prints")` 和 `windows.script(0,275,"curved")` 生成的脚本。先在打印工作目录建好两个空子目录，使用 DWG To PDF.pc3、ANSI A 横向，关闭对象捕捉。对 line.dwg 和 noLineMask.dwg 按范围居中打印为 newline.pdf、newnoLineMask.pdf。
6. 用 `python Tests/Rail/compare_plots.py <打印目录>` 对比转曲前后各窗口的 RGB 平均绝对差（另需 Pillow）。用 `python Tests/Rail/preview.py <打印目录>` 生成 preview.pdf，检查页数、目录、裁切、文字和无底色警示图标。另对 01 运行 `windows.script(82,166,"plain")`，打印工作目录中存在该子目录时 preview.py 将同时生成 contrast.pdf。
7. 更新交接基线和[使用说明](../../Docs/铁路标识全套说明.md)。只有本次获准发布时才按项目惯例更新版本、推送 main、打新标签，并把安装包作为对应 GitHub Release 附件，下载回验。
