using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.Runtime;
using Application = Autodesk.AutoCAD.ApplicationServices.Application;

namespace XYDSignTool
{
    public sealed class BatchPlotResult
    {
        public int Printed { get; set; }
        public bool Cancelled { get; set; }
        public List<string> Failures { get; } = new List<string>();
        public List<string> Warnings { get; } = new List<string>();
    }
    // One active foreground queue. Native conversion is executed by AutoCAD's
    // command loop, followed by a Session command; no timer or SendKeys races.
    public sealed class BatchPlotSession
    {
        private sealed class Job
        {
            public string Source;
            public Document OpenDocument;
            public bool RequiresOpenDocument;
            public bool ClonedFromOpenDocument;
            public readonly List<TitleBlockModel> Sheets = new List<TitleBlockModel>();
        }
        private static BatchPlotSession current;
        public static bool IsRunning { get { return current != null; } }
        private readonly Queue<Job> jobs = new Queue<Job>();
        private readonly Document original;
        private readonly string output, root;
        private readonly Dictionary<string, string> papers;
        private readonly NativePlotEngine.BatchSettings plotSettings;
        private readonly Action<BatchPlotResult> completed;
        private readonly BatchPlotResult result = new BatchPlotResult();
        private Document scratch;
        private PlotWarningHandler warningHandler;
        private Document renderDocument;
        private Job active;
        private bool cancelled;
        private bool renderFinished;
        private bool renderDocumentClosing;
        private bool idleRegistered;

        private BatchPlotSession(List<TitleBlockModel> sheets, string printerName, string style, string folder, Dictionary<string, string> mapping, Action<BatchPlotResult> callback)
        {
            original = Application.DocumentManager.MdiActiveDocument;
            output = folder; papers = new Dictionary<string, string>(mapping); completed = callback;
            plotSettings = new NativePlotEngine.BatchSettings(printerName, style);
            root = Path.Combine(Path.GetTempPath(), "XYDPlot_" + Guid.NewGuid().ToString("N"));
            var grouped = new Dictionary<string, Job>(StringComparer.OrdinalIgnoreCase);
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var sheet in sheets)
            {
                if (sheet.IsImportedSource) throw new InvalidOperationException("JSON 行没有有效的打印来源。");
                string source = sheet.SourceFilePath ?? sheet.DocumentName;
                Document openDocument = null;
                if (!sheet.ObjId.IsNull && sheet.ObjId.IsValid)
                    foreach (Document doc in Application.DocumentManager)
                        if (doc.Database == sheet.ObjId.Database) { openDocument = doc; source = doc.Name; break; }
                source = SourceKey(source);
                openDocument = openDocument ?? FindDocument(source);
                if (!seen.Add(source + "|" + sheet.LayoutName + "|" + (sheet.SourceHandle ?? sheet.ObjId.ToString()))) continue;
                if (!grouped.TryGetValue(source, out Job job))
                {
                    job = new Job { Source = source, OpenDocument = openDocument };
                    grouped.Add(source, job);
                    jobs.Enqueue(job);
                }
                job.RequiresOpenDocument |= openDocument != null || (!sheet.IsExternalSource && !sheet.ObjId.IsNull);
                job.Sheets.Add(CopySheet(sheet));
            }
        }
        public static void Start(List<TitleBlockModel> sheets, string printer, string ctb, string outputDirectory, Dictionary<string, string> papers, Action<BatchPlotResult> completed = null)
        {
            if (current != null) throw new InvalidOperationException("已有批量打印任务正在运行。");
            var task = new BatchPlotSession(sheets, printer, ctb, outputDirectory, papers, completed); current = task;
            Application.DocumentManager.DocumentToBeDestroyed += task.DocumentClosing;
            try { task.Advance(); }
            catch { task.Finish(); throw; }
        }
        public static string SourceKey(string source)
        {
            if (string.IsNullOrWhiteSpace(source)) throw new InvalidOperationException("图纸来源为空。");
            return Path.IsPathRooted(source) ? Path.GetFullPath(source) : source;
        }
        public static TitleBlockModel CopySheet(TitleBlockModel b)
        {
            return new TitleBlockModel { DocumentName = b.DocumentName, SourceFilePath = b.SourceFilePath, SourceHandle = b.SourceHandle,
                LayoutName = b.LayoutName, IsModelSpace = b.IsModelSpace, DrawNum = b.DrawNum, DrawTitle = b.DrawTitle, PageSize = b.PageSize,
                PdfFileName = b.PdfFileName, PageSizeFromDynamicBlock = b.PageSizeFromDynamicBlock,
                MinPt = b.MinPt, MaxPt = b.MaxPt, PlotCorners = b.PlotCorners, FrameRotation = b.FrameRotation,
                FrameNormal = b.FrameNormal, DrawScale = b.DrawScale, Version = b.Version, Date = b.Date, Remarks = b.Remarks };
        }
        private static Document FindDocument(string path)
        {
            foreach (Document doc in Application.DocumentManager) if (SourceKey(doc.Name).Equals(path, StringComparison.OrdinalIgnoreCase)) return doc;
            return null;
        }

        private static bool IsOpen(Document document) =>
            document != null && Application.DocumentManager.Cast<Document>().Any(doc => doc == document);

        public static void SaveSnapshot(Database source, string sourceDirectory, string target)
        {
            using (var snapshot = source.Wblock())
            {
                ResolveReferences(snapshot, source, sourceDirectory);
                snapshot.SaveAs(target, DwgVersion.Current);
            }
        }

        // Wblock rebases model entities onto the current UCS and assigns new handles.
        // For closed files keep the original WCS, handles and proxy data intact.
        internal static void CopyExternalDrawing(string path, string target)
        {
            File.Copy(path, target);
            var attributes = File.GetAttributes(target);
            if ((attributes & FileAttributes.ReadOnly) != 0)
                File.SetAttributes(target, attributes & ~FileAttributes.ReadOnly);
            using (var copy = new Database(false, true))
            {
                copy.ReadDwgFile(target, FileShare.Read, true, "");
                copy.CloseInput(true);
                if (ResolveReferences(copy, copy, Path.GetDirectoryName(Path.GetFullPath(path))))
                    copy.SaveAs(target, DwgVersion.Current);
            }
        }
        private static bool IsRelativeReference(string name) =>
            !string.IsNullOrWhiteSpace(name) && !Path.IsPathRooted(name);

        private static string ResolveReference(string name, Database source, string folder)
        {
            string file = Path.GetFullPath(Path.Combine(folder, name)); if (File.Exists(file)) return file;
            try { return HostApplicationServices.Current.FindFile(name, source, FindFileHint.Default); }
            catch { throw new FileNotFoundException("无法解析相对引用：" + name); }
        }
        internal static bool ResolveReferences(Database copy, Database source, string folder)
        {
            bool changed = false;
            using (var tr = copy.TransactionManager.StartTransaction())
            {
                foreach (ObjectId id in (BlockTable)tr.GetObject(copy.BlockTableId, OpenMode.ForRead))
                {
                    var block = (BlockTableRecord)tr.GetObject(id, OpenMode.ForRead);
                    if (!block.IsFromExternalReference || !IsRelativeReference(block.PathName)) continue;
                    string path = ResolveReference(block.PathName, source, folder);
                    block.UpgradeOpen();
                    block.PathName = path;
                    changed = true;
                }
                var nod = (DBDictionary)tr.GetObject(copy.NamedObjectsDictionaryId, OpenMode.ForRead);
                foreach (string key in new[] { "ACAD_IMAGE_DICT", "ACAD_PDFDEFINITIONS", "ACAD_DGNDEFINITIONS", "ACAD_DWFDEFINITIONS" })
                {
                    if (!nod.Contains(key)) continue;
                    var dictionary = tr.GetObject(nod.GetAt(key), OpenMode.ForRead) as DBDictionary; if (dictionary == null) continue;
                    foreach (DBDictionaryEntry entry in dictionary)
                    {
                        var obj = tr.GetObject(entry.Value, OpenMode.ForRead);
                        var image = obj as RasterImageDef;
                        var underlay = obj as UnderlayDefinition;
                        string name = image?.SourceFileName ?? underlay?.SourceFileName;
                        if (!IsRelativeReference(name)) continue;
                        string path = ResolveReference(name, source, folder);
                        obj.UpgradeOpen();
                        if (image != null) image.SourceFileName = path;
                        else underlay.SourceFileName = path;
                        changed = true;
                    }
                }
                tr.Commit();
            }
            return changed;
        }
        private void Advance()
        {
            while (jobs.Count > 0 && !cancelled)
            {
                active = jobs.Dequeue();
                try
                {
                    var timer = Stopwatch.StartNew();
                    var sourceDoc = active.OpenDocument ?? FindDocument(active.Source);
                    if (active.RequiresOpenDocument && !IsOpen(active.OpenDocument))
                        throw new InvalidOperationException("原先打开的图纸已关闭，已跳过本图纸。");

                    if (sourceDoc != null && sourceDoc.Database.PlotStyleMode)
                    {
                        renderDocument = sourceDoc;
                        Log("直接打印已打开的图纸：" + active.Source);
                    }
                    else
                    {
                        scratch = OpenSnapshot(sourceDoc);
                        renderDocument = scratch;
                    }

                    if (Application.DocumentManager.MdiActiveDocument != renderDocument)
                        Application.DocumentManager.MdiActiveDocument = renderDocument;
                    renderDocument.CommandCancelled += CommandCancelled;
                    var convert = scratch != null && !scratch.Database.PlotStyleMode;
                    string commands = convert ? "(command \"_.CONVERTPSTYLES\")\n" : "";
                    renderDocument.SendStringToExecute(commands + "XYD_BATCHPLOT_RENDER\n", true, false, false);
                    Log($"已排队：{(convert ? "STB 转换后出图" : "CTB 出图")}，准备耗时 {timer.Elapsed.TotalSeconds:0.000} 秒。");
                    return;
                }
                catch (System.Exception ex) { result.Failures.Add(active.Source + "：" + ex.Message); ReleaseDocument(); }
            }
            Finish();
        }

        private Document OpenSnapshot(Document sourceDoc)
        {
            Log("准备打印副本：" + active.Source);
            string scratchFolder = Path.Combine(root, Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(scratchFolder);
            string file = Path.Combine(scratchFolder, Path.GetFileName(active.Source));
            string folder = Path.GetDirectoryName(Path.GetFullPath(active.Source));
            if (sourceDoc != null)
            {
                active.ClonedFromOpenDocument = true;
                using (sourceDoc.LockDocument()) SaveSnapshot(sourceDoc.Database, folder, file);
            }
            else CopyExternalDrawing(active.Source, file);
            Log("打开打印副本：" + file);
            warningHandler = new PlotWarningHandler(file);
            return Application.DocumentManager.Open(file, false);
        }
        private void CommandCancelled(object sender, CommandEventArgs e) { Cancel(); }

        private void DocumentClosing(object sender, DocumentCollectionEventArgs e)
        {
            if (e.Document != renderDocument) return;
            StopWarningHandler();
            renderDocumentClosing = true;
            ScheduleIdle();
        }

        private void Cancel()
        {
            cancelled = true;
            StopWarningHandler();
            // Esc can discard the queued continuation itself. Clean up after
            // AutoCAD returns to idle even when that command never executes.
            ScheduleIdle();
        }

        private void ScheduleIdle()
        {
            if (idleRegistered) return;
            Application.Idle += ResumeOnIdle;
            idleRegistered = true;
        }

        private void ResumeOnIdle(object sender, EventArgs e)
        {
            if (Application.DocumentManager.MdiActiveDocument != null &&
                Convert.ToInt32(Application.GetSystemVariable("CMDACTIVE")) != 0) return;
            Application.Idle -= ResumeOnIdle;
            idleRegistered = false;
            if (!ReferenceEquals(current, this)) return;
            if (cancelled) Finish();
            else if (renderFinished)
            {
                ReleaseDocument();
                Advance();
            }
            else if (renderDocumentClosing)
            {
                result.Failures.Add(active.Source + "：待打印文档已关闭，已跳过本图纸。");
                ReleaseDocument();
                Advance();
            }
        }
        public static void RequestCancel() { if (current != null) current.Cancel(); }
        [CommandMethod("XYD_BATCHPRINT_CANCEL", CommandFlags.Session)]
        public static void CancelCurrent() { RequestCancel(); }
        [CommandMethod("XYD_BATCHPLOT_RENDER", CommandFlags.Session)]
        public static void RenderCurrent()
        {
            var task = current; if (task == null || task.renderFinished) return;
            try
            {
                if (task.cancelled) return;
                Document document = task.renderDocument;
                if (!IsOpen(document) || Application.DocumentManager.MdiActiveDocument != document)
                    throw new InvalidOperationException("待打印文档已关闭或当前活动文档不匹配。");
                if (!document.Database.PlotStyleMode)
                    throw new InvalidOperationException("STB→CTB 转换未完成，已阻止该文件输出。");
                using (document.LockDocument())
                {
                    List<TitleBlockModel> frames = null;
                    if (task.scratch != null)
                    {
                        NativePlotEngine.PrepareSnapshotImages(document.Database);
                        frames = TitleBlockExtractor.ScanDatabase(document.Database, document.Name, true, out _);
                    }
                    foreach (var sheet in task.active.Sheets)
                    {
                        if (task.cancelled) break;
                        try
                        {
                            if (frames != null) RefreshFrame(sheet, frames, task.active.ClonedFromOpenDocument);
                            task.RenderSheet(document.Database, sheet);
                        }
                        catch (System.Exception ex)
                        { task.result.Failures.Add(task.active.Source + " / " + sheet.DrawNum + "：" + ex.Message); }
                    }
                }
            }
            catch (System.Exception ex) { task.result.Failures.Add((task.active == null ? "" : task.active.Source) + "：" + ex.Message); }
            finally
            {
                task.renderFinished = true;
                // A temporary document can still be busy until this command returns.
                task.ScheduleIdle();
            }
        }

        internal static void RefreshFrame(TitleBlockModel sheet, List<TitleBlockModel> frames, bool cloned)
        {
            // Callers can also supply explicit windows without a source block.
            if (sheet.PlotCorners == null && !long.TryParse(sheet.SourceHandle,
                System.Globalization.NumberStyles.HexNumber, System.Globalization.CultureInfo.InvariantCulture, out _)) return;

            var matches = frames.Where(f => f.IsModelSpace == sheet.IsModelSpace &&
                string.Equals(f.LayoutName, sheet.LayoutName, StringComparison.OrdinalIgnoreCase) &&
                (cloned || string.Equals(f.SourceHandle, sheet.SourceHandle, StringComparison.OrdinalIgnoreCase)) &&
                f.DrawNum == sheet.DrawNum && f.DrawTitle == sheet.DrawTitle).Take(2).ToList();
            if (matches.Count != 1)
                throw new InvalidOperationException("无法在打印副本中唯一定位图框，已跳过：" + sheet.LayoutName + " / " + sheet.DrawTitle);

            var frame = matches[0];
            sheet.MinPt = frame.MinPt;
            sheet.MaxPt = frame.MaxPt;
            sheet.PlotCorners = frame.PlotCorners;
            sheet.FrameRotation = frame.FrameRotation;
            sheet.FrameNormal = frame.FrameNormal;
        }

        private void RenderSheet(Database database, TitleBlockModel sheet)
        {
            string size = TitleBlockRecognitionSettings.ExtractPageSizeFromBlockName(sheet.PageSize);
            if (string.IsNullOrWhiteSpace(size)) size = sheet.PageSize;
            if (!papers.TryGetValue(size, out string paper)) throw new InvalidOperationException("缺少纸张映射：" + size);

            string file = Path.Combine(output, sheet.PdfFileName ?? BuildPdfFileName(sheet.DrawNum, sheet.DrawTitle));
            string part = Path.Combine(output, ".xyd_" + Guid.NewGuid().ToString("N") + ".pdf");
            try
            {
                bool plotted = NativePlotEngine.PlotToPdf(database, sheet, part, plotSettings, paper);
                if (cancelled) return;
                if (!plotted) throw new InvalidOperationException("打印失败，详见命令行。");
                PlotPdfGuard.Validate(part);

                // Keep an existing PDF intact if replacement fails.
                if (File.Exists(file)) File.Replace(part, file, null);
                else File.Move(part, file);
                result.Printed++;
            }
            finally
            {
                if (File.Exists(part)) File.Delete(part);
            }
        }

        internal static string BuildPdfFileName(string number, string title) =>
            SafeName(number) + "_" + SafeName(title) + ".pdf";

        private static string SafeName(string text) { foreach (char c in Path.GetInvalidFileNameChars()) text = (text ?? "").Replace(c, '_'); return text ?? ""; }
        private static void Log(string message) { Application.DocumentManager.MdiActiveDocument?.Editor.WriteMessage("\n[XYD 打印] " + message); }
        private void StopWarningHandler()
        {
            var handler = warningHandler;
            if (handler == null) return;
            warningHandler = null;
            handler.Dispose();
            if (handler.ConfirmedCount > 0)
                result.Warnings.Add(active.Source + "：已自动确认关联网络评估错误 " + handler.ConfirmedCount + " 次，请核对关联对象。");
        }

        private void ReleaseDocument()
        {
            StopWarningHandler();
            if (IsOpen(renderDocument)) renderDocument.CommandCancelled -= CommandCancelled;
            renderDocument = null;
            renderFinished = false;
            renderDocumentClosing = false;
            if (scratch != null)
            {
                var doc = scratch; scratch = null;
                try { if (IsOpen(original)) Application.DocumentManager.MdiActiveDocument = original; if (IsOpen(doc)) doc.CloseAndDiscard(); }
                catch (System.Exception ex) { result.Failures.Add("关闭打印副本失败：" + ex.Message); }
            }
        }
        private void Finish()
        {
            if (!ReferenceEquals(current, this)) return;
            if (idleRegistered) { Application.Idle -= ResumeOnIdle; idleRegistered = false; }
            Application.DocumentManager.DocumentToBeDestroyed -= DocumentClosing;
            ReleaseDocument(); result.Cancelled = cancelled;
            try { if (IsOpen(original) && Application.DocumentManager.MdiActiveDocument != original) Application.DocumentManager.MdiActiveDocument = original; }
            catch { }
            try { if (Directory.Exists(root)) Directory.Delete(root, true); }
            catch (System.Exception ex) { result.Failures.Add("临时打印目录清理失败：" + ex.Message); }
            current = null;
            string message = "批量打印" + (cancelled ? "已取消" : "结束") + "：成功 " + result.Printed + " 份 PDF，失败 " + result.Failures.Count + " 项。";
            if (result.Warnings.Count > 0)
                message += "\n已自动确认关联网络评估警告，涉及 " + result.Warnings.Count + " 张图纸，请核对关联对象。";
            Log(message + (result.Failures.Count == 0 ? "" : "\n" + string.Join("\n", result.Failures))
                + (result.Warnings.Count == 0 ? "" : "\n" + string.Join("\n", result.Warnings)));
            if (completed != null) completed(result); else Application.ShowAlertDialog(message + "\n详细信息见命令行。");
        }
    }
}
