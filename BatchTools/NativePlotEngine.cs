using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Microsoft.Win32;
using System.Text.RegularExpressions;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.EditorInput;
using Autodesk.AutoCAD.Geometry;
using Autodesk.AutoCAD.PlottingServices;
using Application = Autodesk.AutoCAD.ApplicationServices.Core.Application;
using RXObject = Autodesk.AutoCAD.Runtime.RXObject;

namespace XYDSignTool
{
    public static class NativePlotEngine
    {
        private class PlotContextState
        {
            public string CurrentLayout { get; set; }
            public object TileMode { get; set; }
            public object CvPort { get; set; }
            public Editor Editor { get; set; }
            public ViewTableRecord OriginalView { get; set; }
            public ViewTableRecord PlotViewportView { get; set; }
        }

        internal sealed class BatchSettings
        {
            private readonly List<MediaInfo> _media;
            private readonly Dictionary<string, string> _resolvedMedia =
                new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

            internal string Printer { get; }
            internal string StyleSheet { get; }

            internal BatchSettings(string printer, string styleSheet)
            {
                if (ResolveColorPlotStyle(styleSheet) == null)
                    throw new InvalidOperationException("找不到选定的 CTB：" + styleSheet);
                Printer = printer;
                StyleSheet = Path.GetFileName(styleSheet);
                _media = LoadMediaInfoList(printer);
            }

            internal string ResolveMedia(string name)
            {
                if (string.IsNullOrWhiteSpace(name)) return null;
                if (!_resolvedMedia.TryGetValue(name, out string resolved))
                {
                    var match = _media.FirstOrDefault(media => EqualsIgnoreCase(media.CanonicalName, name))
                        ?? _media.FirstOrDefault(media => EqualsIgnoreCase(media.LocalName, name))
                        ?? _media.FirstOrDefault(media => ContainsIgnoreCase(media.CanonicalName, name) || ContainsIgnoreCase(media.LocalName, name));
                    resolved = match?.CanonicalName;
                    _resolvedMedia.Add(name, resolved);
                }
                return resolved;
            }
        }

        public static List<string> GetAvailablePrinters()
        {
            List<string> printers = new List<string>();
            PlotSettingsValidator psv = PlotSettingsValidator.Current;
            foreach (string device in psv.GetPlotDeviceList()) printers.Add(device);
            return printers;
        }

        public static List<string> GetAvailablePlotStyles()
        {
            List<string> styles = new List<string>();
            PlotSettingsValidator psv = PlotSettingsValidator.Current;
            foreach (string style in psv.GetPlotStyleSheetList()) styles.Add(style);
            return styles;
        }
        public static List<string> GetPlotStyleDirectories()
        {
            // Read the active AutoCAD profile without instantiating its COM
            // application. AcadApplication is unavailable in accoreconsole.
            try
            {
                string root = HostApplicationServices.Current.UserRegistryProductRootKey;
                string profile = Convert.ToString(Application.GetSystemVariable("CPROFILE"));
                using (var key = Registry.CurrentUser.OpenSubKey(root + "\\Profiles\\" + profile + "\\General"))
                {
                    string paths = Convert.ToString(key?.GetValue("PrinterStyleSheetDir") ?? key?.GetValue("PrinterStyleSheetPath"));
                    if (!string.IsNullOrWhiteSpace(paths)) return paths.Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries).Select(p => Environment.ExpandEnvironmentVariables(p.Trim().Trim('"'))).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
                }
            }
            catch { }
            return new List<string>();
        }
        public static string ResolveColorPlotStyle(string name)
        {
            if (string.IsNullOrWhiteSpace(name) || !Path.GetExtension(name).Equals(".ctb", StringComparison.OrdinalIgnoreCase)) return null;
            if (Path.IsPathRooted(name)) return File.Exists(name) ? name : null;
            foreach (string folder in GetPlotStyleDirectories())
            {
                string file = Path.Combine(folder, name); if (File.Exists(file)) return file;
            }
            try { string file = HostApplicationServices.Current.FindFile(name, HostApplicationServices.WorkingDatabase, FindFileHint.Default); return File.Exists(file) ? file : null; }
            catch { return null; }
        }
        public static List<string> GetAvailableColorPlotStyles()
        {
            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string folder in GetPlotStyleDirectories())
                try { foreach (string file in Directory.GetFiles(folder, "*.ctb")) names.Add(Path.GetFileName(file)); } catch { }
            foreach (string style in GetAvailablePlotStyles()) if (ResolveColorPlotStyle(style) != null) names.Add(Path.GetFileName(style));
            return names.OrderBy(s => s, StringComparer.OrdinalIgnoreCase).ToList();
        }

        public static void RefreshPlotConfigurationList()
        {
            try
            {
                PlotConfigManager.RefreshList(RefreshCode.All);
            }
            catch { }
        }

        public static List<MediaInfo> GetMediaInfoList(string printerName)
        {
            RefreshPlotConfigurationList();
            try { return LoadMediaInfoList(printerName); }
            catch { return new List<MediaInfo>(); }
        }

        private static List<MediaInfo> LoadMediaInfoList(string printerName)
        {
            var list = new List<MediaInfo>();
            using (PlotSettings ps = new PlotSettings(true))
            {
                PlotSettingsValidator psv = PlotSettingsValidator.Current;
                psv.SetPlotConfigurationName(ps, printerName, null);
                psv.RefreshLists(ps);
                foreach (string canonName in psv.GetCanonicalMediaNameList(ps))
                {
                    string localName = psv.GetLocaleMediaName(ps, canonName);
                    list.Add(new MediaInfo { CanonicalName = canonName, LocalName = localName });
                }
            }
            return list;
        }

        public static string TryMatchMedia(string requestedSize, List<MediaInfo> mediaList)
        {
            if (string.IsNullOrWhiteSpace(requestedSize) || mediaList == null || mediaList.Count == 0) return null;

            string requested = requestedSize.Trim();
            foreach (MediaInfo media in mediaList)
            {
                if (EqualsIgnoreCase(media.LocalName, requested) || EqualsIgnoreCase(media.CanonicalName, requested))
                    return media.CanonicalName;
            }

            if (requested.Equals("A4", StringComparison.OrdinalIgnoreCase))
            {
                MediaInfo match = FindA4Media(mediaList, true, true) ??
                                  FindA4Media(mediaList, true, false) ??
                                  FindA4Media(mediaList, false, true);
                if (match != null) return match.CanonicalName;
                return null;
            }

            foreach (MediaInfo media in mediaList)
            {
                if (ContainsPaperToken(media.LocalName, requested) || ContainsPaperToken(media.CanonicalName, requested))
                    return media.CanonicalName;
            }

            // Never select a longer sheet merely because its name contains A0/A3.
            if (Regex.IsMatch(requested, @"(?i)^A[0-4](?:\+[0-9]+(?:\.[0-9]+)?)?$")) return null;

            foreach (MediaInfo media in mediaList)
            {
                if (ContainsIgnoreCase(media.LocalName, requested) || ContainsIgnoreCase(media.CanonicalName, requested))
                    return media.CanonicalName;
            }
            return null;
        }

        private static MediaInfo FindA4Media(List<MediaInfo> mediaList, bool requireA4Token, bool requireDimensions)
        {
            foreach (MediaInfo media in mediaList)
            {
                string combined = (media.LocalName ?? "") + " " + (media.CanonicalName ?? "");
                if (requireA4Token && !ContainsPaperToken(combined, "A4")) continue;
                if (requireDimensions && !ContainsA4Dimensions(combined)) continue;
                return media;
            }
            return null;
        }

        private static bool ContainsA4Dimensions(string value)
        {
            if (string.IsNullOrWhiteSpace(value)) return false;
            return Regex.IsMatch(value, @"(?i)(?<!\d)210(?:[\.,]0+)?\D{0,12}297(?:[\.,]0+)?(?!\d)") ||
                   Regex.IsMatch(value, @"(?i)(?<!\d)297(?:[\.,]0+)?\D{0,12}210(?:[\.,]0+)?(?!\d)");
        }

        private static bool ContainsPaperToken(string value, string requested)
        {
            if (string.IsNullOrWhiteSpace(value) || string.IsNullOrWhiteSpace(requested)) return false;
            string pattern = @"(?i)(?<![A-Z0-9])" + Regex.Escape(requested.Trim()) + @"(?![A-Z0-9+\.])";
            return Regex.IsMatch(value, pattern);
        }

        private static bool EqualsIgnoreCase(string value, string expected)
        {
            return !string.IsNullOrEmpty(value) && value.Equals(expected, StringComparison.OrdinalIgnoreCase);
        }

        private static bool ContainsIgnoreCase(string value, string expected)
        {
            return !string.IsNullOrEmpty(value) && value.IndexOf(expected, StringComparison.OrdinalIgnoreCase) >= 0;
        }

        public static bool PlotToPdf(Database db, TitleBlockModel block, string outputPath, string printerName, string canonicalMediaName, string styleSheet)
        {
            try
            {
                if (!db.PlotStyleMode) throw new InvalidOperationException("需要颜色相关 CTB 模式。");
                return PlotToPdf(db, block, outputPath, new BatchSettings(printerName, styleSheet), canonicalMediaName);
            }
            catch (System.Exception ex)
            {
                WriteMessage("\n[打印拦截] " + ex.Message);
                return false;
            }
        }

        internal static bool PlotToPdf(Database db, TitleBlockModel block, string outputPath, BatchSettings settings, string requestedMedia)
        {
            string printerName = settings.Printer;
            string styleSheet = settings.StyleSheet;
            string canonicalMediaName = settings.ResolveMedia(requestedMedia);
            if (string.IsNullOrEmpty(canonicalMediaName))
            {
                WriteMessage($"\n[打印拦截] 当前打印设备找不到纸张[{requestedMedia}]。");
                return false;
            }
            bool success = false;
            var plotContextState = new PlotContextState();
            Dictionary<string, object> oldSystemVariables = CaptureSystemVariables("BACKGROUNDPLOT", "OLEHIDE", "OLEQUALITY", "OLESTARTUP", "IMAGEQUALITY");
            try
            {
                ApplyOlePlotSystemVariables();
                if (!TryPreparePlotView(db, block, plotContextState, out var plotWindow, out var windowError))
                {
                    WriteMessage($"\n[打印拦截] {windowError}");
                    return false;
                }

                using (Transaction tr = db.TransactionManager.StartTransaction())
                {
                    DBDictionary layoutDict = tr.GetObject(db.LayoutDictionaryId, OpenMode.ForRead) as DBDictionary;
                    if (layoutDict == null || !layoutDict.Contains(block.LayoutName))
                    {
                        WriteMessage($"\n[打印拦截] 找不到图框所属布局: {block.LayoutName}");
                        return false;
                    }

                    ObjectId layoutId = layoutDict.GetAt(block.LayoutName);
                    Layout layout = tr.GetObject(layoutId, OpenMode.ForRead) as Layout;
                    if (layout == null)
                    {
                        WriteMessage($"\n[打印拦截] 布局对象无效: {block.LayoutName}");
                        return false;
                    }

                    using (var ps = new PlotSettings(layout.ModelType))
                    using (var pi = new PlotInfo())
                    using (var piv = new PlotInfoValidator())
                    {
                        pi.Layout = layoutId;
                        PlotSettingsValidator psv = PlotSettingsValidator.Current;

                        string configError;
                        if (!TryConfigurePlotSettings(psv, ps, layout, plotWindow, printerName, canonicalMediaName, styleSheet, out configError))
                        {
                            WriteMessage($"\n[底层异常] 打印核心配置失败: {configError}");
                            WriteMessage($"\n[打印调试] 布局={block.LayoutName}, 空间={(block.IsModelSpace ? "Model" : "Paper")}, 窗口={FormatWindow(plotWindow)}, 设备={printerName}, 纸张={canonicalMediaName}, 样式={styleSheet}");
                            return false;
                        }

                        pi.OverrideSettings = ps;
                        piv.MediaMatchingPolicy = MatchingPolicy.MatchEnabled;

                        try
                        {
                            piv.Validate(pi);
                            var validated = pi.ValidatedSettings;
                            if (!validated.PlotPlotStyles || !EqualsIgnoreCase(Path.GetFileName(validated.CurrentStyleSheet), Path.GetFileName(styleSheet)))
                                throw new InvalidOperationException("选定的 CTB 未在最终打印设置中生效。");
                        }
                        catch (System.Exception ex)
                        {
                            WriteMessage($"\n[底层异常] 打印参数验证失败: {ex.Message}");
                            return false;
                        }

                        if (PlotFactory.ProcessPlotState != ProcessPlotState.NotPlotting)
                        {
                            WriteMessage("\n[打印拦截] AutoCAD 当前已有打印任务正在运行，请稍后重试。");
                            return false;
                        }

                        try
                        {
                            using (var ppi = new PlotPageInfo())
                            using (PlotEngine pe = PlotFactory.CreatePublishEngine())
                            {
                                pe.BeginPlot(null, null);
                                pe.BeginDocument(pi, block.DrawTitle, null, 1, true, outputPath);
                                pe.BeginPage(ppi, pi, true, null);
                                pe.BeginGenerateGraphics(null);
                                pe.EndGenerateGraphics(null);
                                pe.EndPage(null);
                                pe.EndDocument(null);
                                pe.EndPlot(null);
                            }
                            success = true;
                        }
                        catch (System.Exception ex) { WriteMessage($"\n[出图异常] 驱动打印失败: {ex.Message}"); }
                    }

                    tr.Commit();
                }
            }
            finally
            {
                RestorePlotContext(plotContextState);
                RestoreSystemVariables(oldSystemVariables);
            }

            return success;
        }

        private static bool TryConfigurePlotSettings(PlotSettingsValidator psv, PlotSettings ps, Layout layout, Extents2d plotWindow, string printerName, string canonicalMediaName, string styleSheet, out string error)
        {
            error = null;

            string stepError;
            if (!TryPlotStep("复制布局打印上下文", () => ps.CopyFrom(layout), out stepError))
            {
                WriteMessage($"\n[打印警告] {stepError}，改用干净 PlotSettings 继续。");
            }

            if (!TryPlotStep($"绑定打印设备[{printerName}]", () => psv.SetPlotConfigurationName(ps, printerName, null), out error)) return false;
            if (!TryPlotStep("设置纸张单位为毫米", () => psv.SetPlotPaperUnits(ps, PlotPaperUnit.Millimeters), out error)) return false;
            if (!TryPlotStep($"设置纸张[{canonicalMediaName}]", () => psv.SetCanonicalMediaName(ps, canonicalMediaName), out error)) return false;
            if (!TryPlotStep("应用窗口打印范围", () => SetWindowPlotArea(psv, ps, plotWindow), out error)) return false;
            if (!TryPlotStep("设置自动旋转方向", () => psv.SetPlotRotation(ps, ChooseRotation(plotWindow, ps.PlotPaperSize)), out error)) return false;
            if (!TryPlotStep("设置布满图纸并居中", () => ApplyFitToPaperAndCenter(psv, ps), out error)) return false;

            ps.ShowPlotStyles = true;
            ps.PlotPlotStyles = true;
            ps.PrintLineweights = true;
            ps.ScaleLineweights = false;
            ApplyOleFriendlyPlotSettings(ps);
            if (!TryPlotStep($"设置打印样式表[{styleSheet}]", () => psv.SetCurrentStyleSheet(ps, Path.GetFileName(styleSheet)), out error)) return false;
            if (!ps.PlotPlotStyles || !EqualsIgnoreCase(Path.GetFileName(ps.CurrentStyleSheet), Path.GetFileName(styleSheet)))
            { error = "打印样式校验失败，未使用选定 CTB。"; return false; }

            if (!TryPlotStep("复核布满图纸并居中", () => ApplyFitToPaperAndCenter(psv, ps), out error)) return false;
            WriteMessage($"\n[打印调试] 最终设置: 布满={ps.UseStandardScale && ps.StdScaleType == StdScaleType.ScaleToFit}, 居中={ps.PlotCentered}, 原点=({ps.PlotOrigin.X:0.###},{ps.PlotOrigin.Y:0.###}), 旋转={ps.PlotRotation}, 纸张=({ps.PlotPaperSize.X:0.###},{ps.PlotPaperSize.Y:0.###}), 窗口={FormatWindow(plotWindow)}");
            return true;
        }

        internal static void PrepareSnapshotImages(Database db)
        {
            var saved = CaptureSystemVariables("OLEHIDE", "OLEQUALITY", "OLESTARTUP", "IMAGEQUALITY");
            try
            {
                SetImagePlotSystemVariables();
                using (var tr = db.TransactionManager.StartTransaction())
                {
                    PrepareImagesForPlot(tr, db, out int oleCount, out int rasterCount);
                    if (oleCount > 0 || rasterCount > 0)
                        WriteMessage($"\n[打印调试] 已准备 OLE 对象 {oleCount} 个，栅格图片 {rasterCount} 个。");
                    tr.Commit();
                }
            }
            finally { RestoreSystemVariables(saved); }
        }

        private static void ApplyOleFriendlyPlotSettings(PlotSettings ps)
        {
            try { ps.PlotHidden = false; } catch { }
            try { ps.PlotTransparency = true; } catch { }
            try { ps.ShadePlot = PlotSettingsShadePlotType.AsDisplayed; } catch { }
            try { ps.ShadePlotResLevel = ShadePlotResLevel.Maximum; } catch { }
            try { ps.ShadePlotCustomDpi = 600; } catch { }
        }

        private static void PrepareImagesForPlot(Transaction tr, Database db, out int oleCount, out int rasterCount)
        {
            oleCount = 0;
            rasterCount = 0;
            if (db.BlockTableId.IsNull) return;

            BlockTable blockTable = tr.GetObject(db.BlockTableId, OpenMode.ForRead, false) as BlockTable;
            if (blockTable == null) return;

            var oleClass = RXObject.GetClass(typeof(Ole2Frame));
            var rasterClass = RXObject.GetClass(typeof(RasterImage));
            foreach (ObjectId btrId in blockTable)
            {
                BlockTableRecord btr = tr.GetObject(btrId, OpenMode.ForRead, false) as BlockTableRecord;
                if (btr == null) continue;

                foreach (ObjectId id in btr)
                {
                    try
                    {
                        var objectClass = id.ObjectClass;
                        if (oleClass != null && objectClass.IsDerivedFrom(oleClass))
                        {
                            var ole = (Ole2Frame)tr.GetObject(id, OpenMode.ForWrite, false);
                            try { ole.Visible = true; } catch { }
                            try { ole.OutputQuality = 2; } catch { }
                            try { ole.AutoOutputQuality = 2; } catch { }
                            try { ole.RecordGraphicsModified(true); } catch { }
                            try { ole.Draw(); } catch { }
                            oleCount++;
                        }
                        else if (rasterClass != null && objectClass.IsDerivedFrom(rasterClass))
                        {
                            var rasterImage = (RasterImage)tr.GetObject(id, OpenMode.ForWrite, false);
                            rasterImage.ShowImage = true;
                            if (!rasterImage.ImageDefId.IsNull &&
                                tr.GetObject(rasterImage.ImageDefId, OpenMode.ForRead, false) is RasterImageDef imageDef &&
                                !imageDef.IsLoaded)
                            {
                                try
                                {
                                    imageDef.UpgradeOpen();
                                    imageDef.Load();
                                }
                                catch { }
                            }
                            try { rasterImage.RecordGraphicsModified(true); } catch { }
                            try { rasterImage.Draw(); } catch { }
                            rasterCount++;
                        }
                    }
                    catch { }
                }
            }
        }

        private static Dictionary<string, object> CaptureSystemVariables(params string[] names)
        {
            Dictionary<string, object> values = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
            foreach (string name in names)
            {
                try { values[name] = Application.GetSystemVariable(name); }
                catch { }
            }
            return values;
        }

        private static void ApplyOlePlotSystemVariables()
        {
            TrySetSystemVariable("BACKGROUNDPLOT", 0);
            SetImagePlotSystemVariables();
        }

        private static void SetImagePlotSystemVariables()
        {
            TrySetSystemVariable("OLEHIDE", 0);
            TrySetSystemVariable("OLEQUALITY", 2);
            TrySetSystemVariable("OLESTARTUP", 1);
            TrySetSystemVariable("IMAGEQUALITY", 1);
        }

        private static void RestoreSystemVariables(Dictionary<string, object> values)
        {
            if (values == null) return;
            foreach (KeyValuePair<string, object> item in values)
            {
                TrySetSystemVariable(item.Key, item.Value);
            }
        }

        private static void TrySetSystemVariable(string name, object value)
        {
            try
            {
                var currentValue = Application.GetSystemVariable(name);
                if (!Equals(currentValue, value) && Convert.ToInt32(currentValue) != Convert.ToInt32(value))
                    Application.SetSystemVariable(name, value);
            }
            catch { }
        }

        private static bool TryGetSystemVariable(string name, out object value)
        {
            value = null;
            try
            {
                value = Application.GetSystemVariable(name);
                return true;
            }
            catch
            {
                return false;
            }
        }

        private static void RestorePlotContext(PlotContextState state)
        {
            try
            {
                if (state.PlotViewportView != null) state.Editor.SetCurrentView(state.PlotViewportView);
            }
            catch (System.Exception ex) { WriteMessage("\n[打印警告] 恢复出图视口失败：" + ex.Message); }
            finally { state.PlotViewportView?.Dispose(); }

            try
            {
                if (state.TileMode != null) TrySetSystemVariable("TILEMODE", state.TileMode);
                if (!string.IsNullOrWhiteSpace(state.CurrentLayout) &&
                    !EqualsIgnoreCase(LayoutManager.Current.CurrentLayout, state.CurrentLayout))
                    LayoutManager.Current.CurrentLayout = state.CurrentLayout;
                if (state.TileMode != null && Convert.ToInt32(state.TileMode) == 0 && state.CvPort != null &&
                    Convert.ToInt32(state.CvPort) > 1 && Convert.ToInt32(Application.GetSystemVariable("CVPORT")) == 1)
                    state.Editor.SwitchToModelSpace();
                if (state.CvPort != null) TrySetSystemVariable("CVPORT", state.CvPort);
            }
            catch (System.Exception ex) { WriteMessage("\n[打印警告] 恢复布局失败：" + ex.Message); }

            try
            {
                if (state.OriginalView != null) state.Editor.SetCurrentView(state.OriginalView);
            }
            catch (System.Exception ex) { WriteMessage("\n[打印警告] 恢复原视图失败：" + ex.Message); }
            finally { state.OriginalView?.Dispose(); }
        }

        private static void ApplyFitToPaperAndCenter(PlotSettingsValidator psv, PlotSettings ps)
        {
            psv.SetUseStandardScale(ps, true);
            psv.SetStdScaleType(ps, StdScaleType.ScaleToFit);
            psv.SetPlotOrigin(ps, new Point2d(0, 0));
            psv.SetPlotCentered(ps, true);
        }

        private static void SetWindowPlotArea(PlotSettingsValidator psv, PlotSettings ps, Extents2d plotWindow)
        {
            string firstAreaError = null;
            string firstTypeError = null;

            bool firstAreaOk = TryPlotStep($"设置窗口坐标{FormatWindow(plotWindow)}", () => psv.SetPlotWindowArea(ps, plotWindow), out firstAreaError);
            bool firstTypeOk = firstAreaOk && TryPlotStep("切换打印区域为窗口", () => psv.SetPlotType(ps, Autodesk.AutoCAD.DatabaseServices.PlotType.Window), out firstTypeError);
            if (firstAreaOk && firstTypeOk) return;

            string secondTypeError = null;
            string secondAreaError = null;
            bool secondTypeOk = TryPlotStep("切换打印区域为窗口", () => psv.SetPlotType(ps, Autodesk.AutoCAD.DatabaseServices.PlotType.Window), out secondTypeError);
            bool secondAreaOk = secondTypeOk && TryPlotStep($"设置窗口坐标{FormatWindow(plotWindow)}", () => psv.SetPlotWindowArea(ps, plotWindow), out secondAreaError);
            if (secondTypeOk && secondAreaOk) return;

            throw new Autodesk.AutoCAD.Runtime.Exception(
                Autodesk.AutoCAD.Runtime.ErrorStatus.InvalidInput,
                $"窗口范围不被当前布局接受。先设窗口再设类型: {firstAreaError ?? firstTypeError}; 先设类型再设窗口: {secondTypeError ?? secondAreaError}");
        }

        private static bool TryPlotStep(string stepName, Action action, out string error)
        {
            try
            {
                action();
                error = null;
                return true;
            }
            catch (System.Exception ex)
            {
                error = $"{stepName}失败: {ex.Message}";
                return false;
            }
        }

        private static bool TryPreparePlotView(Database db, TitleBlockModel block, PlotContextState state,
            out Extents2d window, out string error)
        {
            window = new Extents2d();
            if (block == null || string.IsNullOrWhiteSpace(block.LayoutName))
            {
                error = "图框或其所属布局为空。";
                return false;
            }

            error = null;
            try
            {
                var doc = Application.DocumentManager.MdiActiveDocument;
                if (doc == null || doc.Database != db)
                    throw new InvalidOperationException("打印图纸必须是当前活动文档。");
                state.Editor = doc.Editor;
                state.CurrentLayout = LayoutManager.Current.CurrentLayout;
                TryGetSystemVariable("TILEMODE", out object tileMode);
                TryGetSystemVariable("CVPORT", out object cvPort);
                state.TileMode = tileMode;
                state.CvPort = cvPort;
                state.OriginalView = doc.Editor.GetCurrentView();

                bool changedLayout = !EqualsIgnoreCase(state.CurrentLayout, block.LayoutName);
                if (changedLayout)
                    LayoutManager.Current.CurrentLayout = block.LayoutName;
                bool switchedToPaperSpace = !block.IsModelSpace && Convert.ToInt32(Application.GetSystemVariable("CVPORT")) != 1;
                if (switchedToPaperSpace)
                    doc.Editor.SwitchToPaperSpace();
                if (changedLayout || switchedToPaperSpace)
                    state.PlotViewportView = doc.Editor.GetCurrentView();

                Point3d[] corners = block.PlotCorners;
                bool hasFrame = corners != null;
                if (!hasFrame)
                {
                    var min = block.MinPt;
                    var max = block.MaxPt;
                    corners = new[]
                    {
                        min, new Point3d(max.X, min.Y, min.Z),
                        new Point3d(max.X, max.Y, min.Z), new Point3d(min.X, max.Y, min.Z)
                    };
                }

                // AutoCAD keeps the overall paper viewport in a plan view. Its floating
                // viewports already have their own orientations in the layout.
                if (!block.IsModelSpace)
                {
                    using (var paperView = doc.Editor.GetCurrentView())
                        window = ProjectFrame(corners, paperView);
                    return true;
                }

                using (var view = doc.Editor.GetCurrentView())
                {
                    view.ViewDirection = hasFrame ? block.FrameNormal : Vector3d.ZAxis;
                    view.ViewTwist = hasFrame ? -block.FrameRotation : 0.0;
                    view.PerspectiveEnabled = false;
                    view.Target = corners[0] + (corners[2] - corners[0]) * 0.5;

                    var bounds = ProjectFrame(corners, view);
                    double width = bounds.MaxPoint.X - bounds.MinPoint.X;
                    double height = bounds.MaxPoint.Y - bounds.MinPoint.Y;
                    double aspect = view.Height > 0 && view.Width > 0 ? view.Width / view.Height : 1.0;
                    view.CenterPoint = bounds.MinPoint + (bounds.MaxPoint - bounds.MinPoint) * 0.5;
                    view.Height = Math.Max(height, width / aspect) * 1.05;
                    view.Width = view.Height * aspect;
                    doc.Editor.SetCurrentView(view);
                }

                using (var actualView = doc.Editor.GetCurrentView())
                    window = ProjectFrame(corners, actualView);
                return true;
            }
            catch (System.Exception ex)
            {
                error = $"{block.DrawNum} {block.DrawTitle} 的图框打印视图设置失败：{ex.Message}";
                return false;
            }
        }

        private static Extents2d ProjectFrame(Point3d[] corners, ViewTableRecord view)
        {
            var dcsToWcs = Matrix3d.Rotation(-view.ViewTwist, view.ViewDirection, view.Target)
                * Matrix3d.Displacement(view.Target - Point3d.Origin) * Matrix3d.PlaneToWorld(view.ViewDirection);
            Matrix3d wcsToDcs = dcsToWcs.Inverse();
            var first = corners[0].TransformBy(wcsToDcs);
            double minX = first.X, minY = first.Y, maxX = first.X, maxY = first.Y;
            foreach (Point3d corner in corners)
            {
                Point3d point = corner.TransformBy(wcsToDcs);
                minX = Math.Min(minX, point.X);
                minY = Math.Min(minY, point.Y);
                maxX = Math.Max(maxX, point.X);
                maxY = Math.Max(maxY, point.Y);
            }
            if (!IsFinite(minX) || !IsFinite(minY) || !IsFinite(maxX) || !IsFinite(maxY) ||
                maxX - minX < 1.0 || maxY - minY < 1.0)
                throw new InvalidOperationException("图框打印范围无效或过小。");

            return new Extents2d(minX, minY, maxX, maxY);
        }

        private static PlotRotation ChooseRotation(Extents2d window, Point2d paperSize)
        {
            double windowWidth = Math.Abs(window.MaxPoint.X - window.MinPoint.X);
            double windowHeight = Math.Abs(window.MaxPoint.Y - window.MinPoint.Y);

            if (!IsFinite(paperSize.X) || !IsFinite(paperSize.Y) || paperSize.X <= 0.0 || paperSize.Y <= 0.0)
            {
                return windowHeight > windowWidth ? PlotRotation.Degrees090 : PlotRotation.Degrees000;
            }

            bool windowLandscape = windowWidth >= windowHeight;
            bool paperLandscape = paperSize.X >= paperSize.Y;
            return windowLandscape == paperLandscape ? PlotRotation.Degrees000 : PlotRotation.Degrees090;
        }

        private static string FormatWindow(Extents2d window)
        {
            return $"[{window.MinPoint.X:0.###},{window.MinPoint.Y:0.###}] - [{window.MaxPoint.X:0.###},{window.MaxPoint.Y:0.###}]";
        }

        private static bool IsFinite(double value)
        {
            return !double.IsNaN(value) && !double.IsInfinity(value);
        }

        private static void WriteMessage(string message)
        {
            try
            {
                var doc = Application.DocumentManager.MdiActiveDocument;
                if (doc != null && doc.Editor != null) doc.Editor.WriteMessage(message);
            }
            catch { }
        }
    }
}
