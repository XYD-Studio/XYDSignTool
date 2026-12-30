# CDR 导入验证

### V2.3.1 整页读取与打印

- 将铁路标准模板 20261225 的副本放到 `artifacts/cdr-import/railway.cdr`，运行 `pwsh -NoProfile -File Tests/CdrImport/Run.ps1 -Large`。检查 438 个原生文字和 59 个虚线边框、框选结果及整页写入。输出 railway-output.dwg。
- 使用 .NET Framework Roslyn csc 编译 `CdrImport/Model.cs`、`Geometry.cs`、`CorelReader.cs`、`Vector*.cs`、`Preview.cs` 和 `Tests/CdrImport/LargePage.cs`，在样本目录运行，查看首次预览、缓存重绘和文字数量。
- `pwsh -NoProfile -File Tests/CdrImport/Plot.ps1 -Drawing railway-output -Name railway231` 从已保存的 DWG 打印 PDF。将参数换为 `-Drawing color -Name parking231` 可检查中文、圆环与矩形，不能仅凭面积判定正确。输出名应选未使用的名称。

从仓库根目录运行，使用本机 CorelDRAW 和 AutoCAD 2024。测试样本、DWG 输出及测试日志都放在 `artifacts/cdr-import`，不包含在发布包中。先复制《测试用.cdr》为 `parking.cdr`，SHA-256 为 `62FD7C7FF31FFF9186D02184B0478D6EF370DA1595CD4156E7BD3FF92EEC8F00`。常规导出的对照图可放在 `original/baseline.dwg`，同目录保留旁挂 JPG。桌面基准测试另用工作副本 `baseline.dwg`。

- `pwsh -NoProfile -File Packaging/Build-AutoCADPackage.ps1 -SkipSdkDownload` 在已备齐 SDK 时生成全部四组插件。
- `pwsh -NoProfile -File Tests/CdrImport/RunDialog.ps1` 编译实际读取器和 WinForms 窗体，测试真实双向框选、倍率及字体替换。另生成多页 CDR，测试保存后又修改的文档和取消路径。
- `pwsh -NoProfile -File Tests/CdrImport/Run.ps1` 在独立的 CAD Core Console 中加载打包的 2021–2024 程序集，生成六份 DWG，复核实体、视图、回滚及一次 U。记录见 results.txt。
- `pwsh -NoProfile -File Tests/CdrImport/Desktop.ps1 -Name edges` 使用单独的桌面 AutoCAD 实例测边界搜索和 PointMonitor。可改名为 baseline 或 color。仅使用对照图副本，宿主可能弹出外来 DWG 提示及关闭时的保存对话框。将进程环境变量 `XYD_CDR_SKIP_TRACE` 设为 `1` 时不重复执行 8 次边界追踪。窗口缩放及消息合并影响有效点数量，检查 desktop.log 的 raw 坐标、timed 及 snaps 数再比较。实际轨迹固定在停车圆环、底部装饰和说明文字三个区域。
- 功能区及原曲线回归分别见 `Tests/Run-RibbonTests.ps1`、`Tests/Run-CurveTests.ps1`，使用相同的 `-PluginPath artifacts/cad-package/AutoCAD2021-2024/XYDSignTool.dll`。
