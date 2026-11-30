using System;
using System.Globalization;
using System.Windows.Forms;
using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.EditorInput;
using Autodesk.AutoCAD.Geometry;
using Autodesk.AutoCAD.Runtime;
using Application = Autodesk.AutoCAD.ApplicationServices.Application;
using Exception = System.Exception;
using Registry = Microsoft.Win32.Registry;
using RegistryKey = Microsoft.Win32.RegistryKey;

namespace XYDSignTool
{
    public class BatchOleImageEmbedCommands
    {
        [CommandMethod("XYD_BATCHOLE", CommandFlags.Modal | CommandFlags.NoBlockEditor)]
        [CommandMethod("BatchOLE", CommandFlags.Modal | CommandFlags.NoBlockEditor)]
        public void RunBatchImageEmbed()
        {
            var document = Application.DocumentManager.MdiActiveDocument;
            if (document == null) return;

            var editor = document.Editor;
            try
            {
                var settings = new Settings();
                settings.Load();
                if (!TryGetInsertionPoint(editor, settings, out var point)) return;

                var owner = new MainWindowOwner();
                double size = settings.SizeByWidth ? settings.Width : settings.Height;
                int rowOrColumnCount = settings.ByRows ? settings.Rows : settings.Columns;
                ObjectId[] inserted;
                if (settings.SelectFiles)
                {
                    using (var picker = new OpenFileDialog
                    {
                        Title = "选择要嵌入的图片（可按 Ctrl 或 Shift 多选）",
                        Filter = "图片文件|" + NativeBatchImageEmbed.SupportedImagePatterns,
                        Multiselect = true,
                        CheckFileExists = true,
                        RestoreDirectory = true
                    })
                    {
                        if (picker.ShowDialog(owner) != DialogResult.OK) return;
                        inserted = ImportFiles(document, picker.FileNames, point, size, settings.SizeByWidth,
                            settings.GapX, settings.GapY, settings.ByRows, rowOrColumnCount, NativeBatchImageEmbed.Dib);
                    }
                }
                else
                {
                    using (var picker = new FolderBrowserDialog
                    {
                        Description = "选择要批量嵌入其中全部图片的文件夹",
                        ShowNewFolderButton = false
                    })
                    {
                        if (picker.ShowDialog(owner) != DialogResult.OK) return;
                        inserted = ImportFolder(document, picker.SelectedPath, point, size, settings.SizeByWidth,
                            settings.GapX, settings.GapY, settings.ByRows, rowOrColumnCount, NativeBatchImageEmbed.Dib);
                    }
                }
                if (inserted.Length > 0) settings.Save();
            }
            catch (OperationCanceledException)
            {
                editor.WriteMessage("\n[批量嵌图] 已取消。");
            }
            catch (Exception ex)
            {
                editor.WriteMessage("\n[批量嵌图] " + ex.Message);
            }
        }

        internal static ObjectId[] ImportFolder(Document document, string folder, Point3d insertionUcs,
            double size, bool sizeByWidth, double gapX, double gapY, bool byRows, int rowOrColumnCount, int format)
        {
            return NativeBatchImageEmbed.Import(document, folder, insertionUcs, size, sizeByWidth,
                gapX, gapY, byRows, rowOrColumnCount, format);
        }

        internal static ObjectId[] ImportFiles(Document document, string[] files, Point3d insertionUcs,
            double size, bool sizeByWidth, double gapX, double gapY, bool byRows, int rowOrColumnCount, int format)
        {
            return NativeBatchImageEmbed.ImportFiles(document, files, insertionUcs, size, sizeByWidth,
                gapX, gapY, byRows, rowOrColumnCount, format);
        }

        private static bool TryGetInsertionPoint(Editor editor, Settings settings, out Point3d point)
        {
            point = Point3d.Origin;
            while (true)
            {
                string size = settings.SizeByWidth ? $"宽度 {settings.Width:G}" : $"高度 {settings.Height:G}";
                string grid = settings.ByRows ? $"{settings.Rows} 行" : $"每行 {settings.Columns} 张";
                string source = settings.SelectFiles ? "多选图片" : "整文件夹";
                var options = new PromptPointOptions(
                    $"\n指定第一张图片的左上角（回车使用当前 UCS 原点）或设置参数（{source}，{size}，横距 {settings.GapX:G}，纵距 {settings.GapY:G}，{grid}）")
                {
                    AllowNone = true
                };
                options.Keywords.Add("Files", "F", "多选图片(F)");
                options.Keywords.Add("Directory", "D", "选文件夹(D)");
                options.Keywords.Add("Height", "H", "高度(H)");
                options.Keywords.Add("Width", "W", "宽度(W)");
                options.Keywords.Add("Horizontal", "X", "横距(X)");
                options.Keywords.Add("Vertical", "Y", "纵距(Y)");
                options.Keywords.Add("Columns", "C", "列数(C)");
                options.Keywords.Add("Rows", "R", "行数(R)");
                var result = editor.GetPoint(options);
                switch (result.Status)
                {
                    case PromptStatus.OK:
                        point = result.Value;
                        return true;
                    case PromptStatus.None:
                        return true;
                    case PromptStatus.Keyword:
                        settings.Prompt(editor, result.StringResult);
                        break;
                    default:
                        return false;
                }
            }
        }

        private sealed class MainWindowOwner : IWin32Window
        {
            public IntPtr Handle => Application.MainWindow.Handle;
        }

        private sealed class Settings
        {
            private const string HistoryKey = @"\Applications\XYD_BATCHOLE_History";

            public double Height = 287;
            public double Width = 287;
            public double GapX = 150;
            public double GapY = 50;
            public int Columns = 10;
            public int Rows = 1;
            public bool SizeByWidth;
            public bool ByRows;
            public bool SelectFiles;

            public void Prompt(Editor editor, string keyword)
            {
                switch (keyword)
                {
                    case "Files":
                        SelectFiles = true;
                        break;
                    case "Directory":
                        SelectFiles = false;
                        break;
                    case "Height":
                        Height = ReadDistance(editor, "图片目标高度", Height, false);
                        SizeByWidth = false;
                        break;
                    case "Width":
                        Width = ReadDistance(editor, "图片目标宽度", Width, false);
                        SizeByWidth = true;
                        break;
                    case "Horizontal":
                        GapX = ReadDistance(editor, "横向间距", GapX, true);
                        break;
                    case "Vertical":
                        GapY = ReadDistance(editor, "纵向间距", GapY, true);
                        break;
                    case "Columns":
                        Columns = ReadCount(editor, "每行图片数量", Columns);
                        ByRows = false;
                        break;
                    case "Rows":
                        Rows = ReadCount(editor, "图片排列行数", Rows);
                        ByRows = true;
                        break;
                }
            }

            public void Load()
            {
                using (var key = Registry.CurrentUser.OpenSubKey(RegistryPath))
                {
                    if (key == null) return;
                    Height = ReadSavedDistance(key, "TargetHeight", Height, false);
                    Width = ReadSavedDistance(key, "TargetWidth", Width, false);
                    GapX = ReadSavedDistance(key, "GapX", GapX, true);
                    GapY = ReadSavedDistance(key, "GapY", GapY, true);
                    Columns = ReadSavedCount(key, "MaxCols", Columns);
                    Rows = ReadSavedCount(key, "Rows", Rows);
                    SizeByWidth = Equals(key.GetValue("SizeMode"), "Width");
                    ByRows = Equals(key.GetValue("GridMode"), "Rows");
                    SelectFiles = Equals(key.GetValue("SourceMode"), "Files");
                }
            }

            public void Save()
            {
                using (var key = Registry.CurrentUser.CreateSubKey(RegistryPath))
                {
                    if (key == null) return;
                    key.SetValue("TargetHeight", Height.ToString("R", CultureInfo.InvariantCulture));
                    key.SetValue("TargetWidth", Width.ToString("R", CultureInfo.InvariantCulture));
                    key.SetValue("GapX", GapX.ToString("R", CultureInfo.InvariantCulture));
                    key.SetValue("GapY", GapY.ToString("R", CultureInfo.InvariantCulture));
                    key.SetValue("MaxCols", Columns.ToString(CultureInfo.InvariantCulture));
                    key.SetValue("Rows", Rows.ToString(CultureInfo.InvariantCulture));
                    key.SetValue("SizeMode", SizeByWidth ? "Width" : "Height");
                    key.SetValue("GridMode", ByRows ? "Rows" : "Columns");
                    key.SetValue("SourceMode", SelectFiles ? "Files" : "Directory");
                }
            }

            private static string RegistryPath => HostApplicationServices.Current.UserRegistryProductRootKey + HistoryKey;

            private static double ReadDistance(Editor editor, string label, double current, bool allowZero)
            {
                var result = editor.GetDistance(new PromptDistanceOptions("\n" + label)
                {
                    AllowNegative = false, AllowZero = allowZero, AllowNone = true,
                    UseDefaultValue = true, DefaultValue = current, Only2d = true
                });
                if (result.Status == PromptStatus.None) return current;
                if (result.Status != PromptStatus.OK) throw new OperationCanceledException();
                return IsDistanceValid(result.Value, allowZero) ? result.Value : current;
            }

            private static int ReadCount(Editor editor, string label, int current)
            {
                var result = editor.GetInteger(new PromptIntegerOptions("\n" + label)
                {
                    AllowNegative = false, AllowZero = false, AllowNone = true,
                    UseDefaultValue = true, DefaultValue = current, LowerLimit = 1, UpperLimit = int.MaxValue
                });
                if (result.Status == PromptStatus.None) return current;
                if (result.Status != PromptStatus.OK) throw new OperationCanceledException();
                return result.Value;
            }

            private static double ReadSavedDistance(RegistryKey key, string name, double fallback, bool allowZero)
            {
                var value = Convert.ToString(key.GetValue(name), CultureInfo.InvariantCulture);
                return (double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var distance) ||
                        double.TryParse(value, NumberStyles.Float, CultureInfo.CurrentCulture, out distance)) &&
                        IsDistanceValid(distance, allowZero) ? distance : fallback;
            }

            private static int ReadSavedCount(RegistryKey key, string name, int fallback)
            {
                return int.TryParse(Convert.ToString(key.GetValue(name), CultureInfo.InvariantCulture),
                    NumberStyles.Integer, CultureInfo.InvariantCulture, out var count) && count > 0 ? count : fallback;
            }

            private static bool IsDistanceValid(double value, bool allowZero)
            {
                return !double.IsNaN(value) && !double.IsInfinity(value) && (allowZero ? value >= 0 : value > 0);
            }
        }
    }
}
