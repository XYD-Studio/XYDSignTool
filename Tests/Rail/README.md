# 铁路标识增补步骤

先读[一页交接](../../Docs/铁路标识AI交接.md)。本页供开发时按需查阅。下列路径相对于仓库根目录。只编译现有插件时可直接跳到第 4 节。

## 1. 留存同一份原稿的两种数据

新版 CDR 保存后，在仓库外建独立目录，只处理原稿副本。旧稿是 CorelDRAW 25 第 1 页，纸面约 1189 × 841 mm。基线导出了 439 个顶层对象、1,332 条 PDF 绘图记录。新稿数量可以不同。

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
- `Rail/RailSign.cs` 的 `XYD_RAIL_V2` 扩展数据保存类型下标、槽位内容、转曲掩码等。旧类型若增加文字槽位，必须让 `Sign.Read` 在按新槽位遍历前迁移旧数组和掩码。若只改旧模板几何，注意 `Signature` 未包含模板版本，`Drawing.Prepare` 会复用同签名的定义。此时需设计版本迁移或重建，不能只靠“刷新标识”。
- 插入、替换和批处理查 `RailDrawing.cs`，联动与属性回写查 `Monitor.cs` 和 `Reconcile`，界面查 `RailDialog.cs`、`Core/RibbonBuilder.cs`。导出查 `Commands.cs → Delivery.cs → FinalState.cs`。临时图副本中完成转曲和固化，天正调用 `TSaveAs`。

## 4. 编译和回归

按[打包说明](../../Packaging/README.md)准备 x64、VS 2022 v143、.NET、ObjectARX 和 Inno Setup。已有 SDK 缓存时可执行下列命令。普通安装包不包含测试命令。

```powershell
pwsh -NoProfile -File Packaging/Build-AutoCADPackage.ps1 -SkipSdkDownload
```

四组产物在 `Installer/Build/XYDSignTool.bundle/Contents`，每组需有 `XYDSignTool.dll`、`XYDRail.dll`、`XYDImageEmbed.dll`。安装包在 `Installer/Output`。

测试前按实际增量更新 `Library.cs`、`Proof.cs` 中 74 的预期值，保留明确的数量断言。用 VS 开发者 PowerShell 编译测试版，输出目录每次新建。

```powershell
$out = Join-Path $PWD ("artifacts/rail/test-" + [guid]::NewGuid().ToString("N"))
$ref = "C:\Program Files\Autodesk\AutoCAD 2024"  # 换成本机有 acdbmgd.dll 的目录
MSBuild.exe XYDSignTool.csproj /t:Rebuild /p:Configuration=Release /p:Platform=x64 /p:AssemblyName=RailTest "/p:AcadRefDir=$ref" "/p:CustomAfterMicrosoftCommonTargets=$PWD\Tests\Rail\Run.targets" "/p:OutDir=$out\\" "/p:IntermediateOutputPath=$out\obj\\"
if ($LASTEXITCODE -ne 0) { throw '测试版编译失败' }
Copy-Item Installer/Build/XYDSignTool.bundle/Contents/AutoCAD2021-2024/XYD*.dll -Exclude XYDSignTool.dll -Destination $out
```

1. 独立 AutoCAD 2024 或 accoreconsole，用新建的空白公制图 `NETLOAD` 加载 `RailTest.dll`。先跑 `XYDALLTEST`，核对 `all.txt` 的插入数量、全部状态及配色检查，执行 `AUDIT`。任何异常都需检查日志，不能只看进程返回码。
2. 另开空图执行 `XYDRAILPROOFALL`。核对 `compare.txt`、`dialog.png` 和遮罩对照图。该命令会跳过缺失的图纸，必须确认 lib、color、curves、final 各有检查记录。天正样图另行通过真实 `TSaveAs` 生成，按 `Proof.cs` 约定放入测试目录复核。
3. 三样块回归 `XYDRAILTEST` 在另一输出目录跑，避免同名 color.dwg 覆盖全套。性能用 `XYDRAILPERF`。正式 DLL 在独立进程用 `XYD_RAIL_LIBRARY` 插入全套，再测试去遮罩、加底、加遮罩、重复加遮罩、去底。每项全图操作覆盖模型和布局，复测旧图属性、长文、状态联动和缩放。
4. 扩容后同步调整 `Drawing.PlaceLibrary` 四列间距、`Library.cs` 的打开视图及 `preview.py` 的总数、页数、目录和裁切坐标。图册使用 CAD 实打的 `newcolor-view.pdf`、`newline.pdf`、`newnoLineMask.pdf`。运行 `python Tests/Rail/preview.py <打印目录>` 后逐页检查边缘和文字。
5. 更新交接基线和[使用说明](../../Docs/铁路标识全套说明.md)。只有本次获准发布时才按项目惯例更新版本、推送 main、打新标签，并把安装包作为对应 GitHub Release 附件，下载回验。
