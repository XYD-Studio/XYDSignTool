using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.Geometry;
using Autodesk.AutoCAD.PlottingServices;
using Autodesk.AutoCAD.Runtime;
using Application = Autodesk.AutoCAD.ApplicationServices.Application;

[assembly: CommandClass(typeof(XYDSignTool.Tests.ImageEmbedDesktopTests))]

namespace XYDSignTool.Tests
{
    public sealed class ImageEmbedDesktopTests
    {
        private const string PaperLayout = "ImageEmbedQA";

        private static string Root
        {
            get
            {
                string root = Environment.GetEnvironmentVariable("XYD_IMAGE_EMBED_TEST_ROOT");
                if (string.IsNullOrEmpty(root) || !Directory.Exists(root))
                    throw new InvalidOperationException("Image-embed regression workspace is missing.");
                return Path.GetFullPath(root);
            }
        }

        private static Document TestDocument
        {
            get
            {
                Document doc = Application.DocumentManager.MdiActiveDocument;
                if (doc == null || !Path.GetFullPath(doc.Name).StartsWith(Root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException("A temporary regression drawing is required.");
                return doc;
            }
        }

        [CommandMethod("XYD_IMGQA_DISABLE_AUTOLOAD", CommandFlags.NoUndoMarker)]
        public static void DisableAutoload()
        {
            Run("disable-autoload", doc =>
            {
                string backup = Path.Combine(Root, "appautoload-before.txt");
                if (!File.Exists(backup))
                    File.WriteAllText(backup, Convert.ToString(Application.GetSystemVariable("APPAUTOLOAD"), CultureInfo.InvariantCulture));
                File.WriteAllText(Path.Combine(Root, "autocad-profile.txt"), Convert.ToString(Application.GetSystemVariable("CPROFILE"), CultureInfo.InvariantCulture));
                File.WriteAllText(Path.Combine(Root, "autocad-product-key.txt"), HostApplicationServices.Current.UserRegistryProductRootKey);
                Application.SetSystemVariable("APPAUTOLOAD", (short)0);
                Require(Convert.ToInt32(Application.GetSystemVariable("APPAUTOLOAD")) == 0, "APPAUTOLOAD set for clean test process");
            });
        }

        [CommandMethod("XYD_IMGQA_RESTORE_AUTOLOAD", CommandFlags.NoUndoMarker)]
        public static void RestoreAutoload()
        {
            Run("restore-autoload", doc =>
            {
                short oldValue = short.Parse(File.ReadAllText(Path.Combine(Root, "appautoload-before.txt")), CultureInfo.InvariantCulture);
                Application.SetSystemVariable("APPAUTOLOAD", oldValue);
                Require(Convert.ToInt32(Application.GetSystemVariable("APPAUTOLOAD")) == oldValue, "APPAUTOLOAD restored");
            });
        }

        [CommandMethod("XYD_IMGQA_SEED", CommandFlags.NoUndoMarker)]
        public static void CreateSeed()
        {
            Run("seed drawing", doc =>
            {
                using (var database = new Database(true, true))
                    database.SaveAs(Path.Combine(Root, "ImageEmbedSeed.dwg"), DwgVersion.AC1032);
            });
        }

        [CommandMethod("XYD_IMGQA_IMPORT_UNDO")]
        public static void ImportUndoSample()
        {
            Run("insert for undo", doc =>
            {
                CheckDrawing(doc.Database, 0, 0);
                ObjectId[] added = InvokeImport(doc, "undo", new Point3d(10, 400, 0), 80, false, false, 2);
                Require(added.Length == 3, "expected two frames and one group before undo");
                CheckDrawing(doc.Database, 3, 0, 4);
            });
        }

        [CommandMethod("XYD_IMGQA_CHECK_UNDO", CommandFlags.NoUndoMarker)]
        public static void CheckUndo()
        {
            Run("one U removes the batch", doc => CheckDrawing(doc.Database, 0, 0));
        }

        [CommandMethod("XYD_IMGQA_SELECTED_FILES")]
        public static void ImportSelectedFiles()
        {
            Run("import only selected files in filename order", doc =>
            {
                CheckDrawing(doc.Database, 0, 0);
                string folder = Path.Combine(Root, "fixtures", "undo");
                string first = Path.Combine(folder, "01-red.png");
                string last = Path.Combine(folder, "03-green.bmp");
                ObjectId[] images = InvokeImport(doc, "ImportFiles", new[] { last, first, last },
                    new Point3d(10, 400, 0), 80, false, false, 2);
                CheckPlacement(doc.Database, images, new[]
                {
                    new[] { 10.0, 400, 0, 320.0 * 80 / 240, 80, 1 },
                    new[] { 21.0 + 320.0 * 80 / 240, 400, 0, 640.0 * 80 / 520, 80, 4 }
                });
                CheckDrawing(doc.Database, 2, 0, 4);
            });
        }

        [CommandMethod("XYD_IMGQA_IMPORT")]
        public static void Import()
        {
            Run("import small, large and mixed batches", doc =>
            {
                Require(Path.GetFileNameWithoutExtension(doc.Name) == "ImageEmbedImport", "unexpected import drawing name");
                CheckDrawing(doc.Database, 0, 0);

                LayoutManager.Current.CurrentLayout = "Model";
                PopulateSpace(doc);
                ObjectId layoutId = LayoutManager.Current.CreateLayout(PaperLayout);
                LayoutManager.Current.CurrentLayout = PaperLayout;
                using (Transaction read = doc.Database.TransactionManager.StartOpenCloseTransaction())
                {
                    var layout = (Layout)read.GetObject(layoutId, OpenMode.ForRead);
                    Require(layout.BlockTableRecordId == doc.Database.CurrentSpaceId, "layout space is active");
                }
                PopulateSpace(doc);
                doc.Editor.Command("_.ZOOM", "_Extents");
                LayoutManager.Current.CurrentLayout = "Model";
                CheckDrawing(doc.Database, 7, 7);
                doc.Editor.Command("_.ZOOM", "_Extents");
            });
        }

        [CommandMethod("XYD_IMGQA_REOPEN", CommandFlags.NoUndoMarker)]
        public static void Reopen()
        {
            Run("fresh-process DWG and PDF verification", doc =>
            {
                Require(Path.GetFileNameWithoutExtension(doc.Name) == "ImageEmbedReopen", "unexpected reopened drawing name");
                Require(!Directory.Exists(Path.Combine(Root, "fixtures")), "source folder offline");
                Require(Convert.ToInt32(Application.GetSystemVariable("APPAUTOLOAD")) == 0, "plug-in auto-loading disabled");
                Require(!AppDomain.CurrentDomain.GetAssemblies().Any(assembly => assembly.GetName().Name == "XYDSignTool"), "XYDSignTool is not loaded");
                CheckDrawing(doc.Database, 7, 7);
                PlotSpace(doc, "Model", "model-reopened.pdf");
                PlotSpace(doc, PaperLayout, "paper-reopened.pdf");
            });
        }

        private static void PopulateSpace(Document doc)
        {
            bool paper = LayoutManager.Current.CurrentLayout == PaperLayout;
            double z = paper ? 0 : 17;
            ObjectId[] small = InvokeImport(doc, "small", new Point3d(10, 400, z), 80, false, false, 2);
            CheckPlacement(doc.Database, small,
                new[] { new[] { 10.0, 400, z, 320.0 * 80 / 240, 80, 1 }, new[] { 10 + 320.0 * 80 / 240 + 11, 400, z, 320.0 * 80 / 240, 80, 1 } });
            ObjectId[] large = InvokeImport(doc, "large", new Point3d(10, 270, z), 150, true, false, 2);
            CheckPlacement(doc.Database, large, new[] { new[] { 10.0, 270, z, 150, 100, 96 }, new[] { 171.0, 270, z, 150, 100, 96 } });
            ObjectId[] mixed = InvokeImport(doc, "mixed", new Point3d(10, 120, z), 35, false, true, 2);
            CheckPlacement(doc.Database, mixed,
                new[] { new[] { 10.0, 120, z, 320.0 * 35 / 240, 35, 1 }, new[] { 10 + 320.0 * 35 / 240 + 11, 120, z, 52.5, 35, 96 }, new[] { 10.0, 72, z, 320.0 * 35 / 240, 35, 1 } });
        }

        private static ObjectId[] InvokeImport(Document doc, string name, Point3d origin, double size, bool byWidth, bool byRows, int count)
        {
            return InvokeImport(doc, "ImportFolder", Path.Combine(Root, "fixtures", name),
                origin, size, byWidth, byRows, count);
        }

        private static ObjectId[] InvokeImport(Document doc, string method, object source,
            Point3d origin, double size, bool byWidth, bool byRows, int count)
        {
            Assembly[] loaded = AppDomain.CurrentDomain.GetAssemblies().Where(assembly => assembly.GetName().Name == "XYDSignTool").ToArray();
            Assembly plugin = loaded.SingleOrDefault(assembly => assembly.GetName().Version == new Version(1, 6, 0, 0));
            if (plugin == null && loaded.Length == 0)
            {
                string stagedPlugin = Path.Combine(Path.GetDirectoryName(typeof(ImageEmbedDesktopTests).Assembly.Location), "XYDSignTool.dll");
                plugin = Assembly.LoadFile(stagedPlugin);
            }
            Require(plugin != null, "expected V1.6 managed assembly in profile " + Application.GetSystemVariable("CPROFILE")
                + ", APPAUTOLOAD " + Application.GetSystemVariable("APPAUTOLOAD") + ", loaded "
                + string.Join(", ", loaded.Select(assembly => assembly.FullName + " from " + assembly.Location)));
            MethodInfo import = plugin.GetType("XYDSignTool.BatchOleImageEmbedCommands", true)
                .GetMethod(method, BindingFlags.Static | BindingFlags.NonPublic);
            Require(import != null, method + " contract missing");
            int format = int.Parse(Environment.GetEnvironmentVariable("XYD_IMAGE_EMBED_TEST_FORMAT") ?? "0", CultureInfo.InvariantCulture);
            return (ObjectId[])import.Invoke(null, new object[] { doc, source, origin, size, byWidth, 11.0, 13.0, byRows, count, format });
        }

        private static void CheckPlacement(Database db, ObjectId[] ids, double[][] values)
        {
            Require(ids != null && ids.Length == values.Length, "unexpected number of successful files");
            using (Transaction read = db.TransactionManager.StartOpenCloseTransaction())
            {
                for (int index = 0; index < ids.Length; index++)
                {
                    DBObject image = read.GetObject(ids[index], OpenMode.ForRead);
                    var members = image is Group group ? group.GetAllEntityIds() : new[] { ids[index] };
                    double[] expected = values[index];
                    double left = expected[0];
                    double top = expected[1];
                    double z = expected[2];
                    double width = expected[3];
                    double height = expected[4];
                    double right = left + width;
                    double bottom = top - height;
                    int expectedParts = (int)expected[5];
                    Require(members.Length == expectedParts, "wrong tile count for image " + index);
                    Require(expectedParts == 1 || ((Group)image).Selectable, "large image group should be selectable");

                    var rectangles = new List<Rectangle3d>(members.Length);
                    foreach (ObjectId member in members)
                    {
                        var frame = (Ole2Frame)read.GetObject(member, OpenMode.ForRead);
                        Require(IsEmbedded(frame) && frame.OwnerId == db.CurrentSpaceId, "expected an embedded frame in active space");
                        Rectangle3d rect = frame.Position3d;
                        Require(Math.Abs(rect.UpperLeft.Z - z) < 1e-6 && Math.Abs(rect.LowerRight.Z - z) < 1e-6
                            && rect.UpperLeft.X >= left - 1e-6 && rect.UpperLeft.Y <= top + 1e-6
                            && rect.LowerRight.X <= right + 1e-6 && rect.LowerRight.Y >= bottom - 1e-6,
                            "wrong placement for tile at image slot " + index + ", " + rect);
                        Require(!rectangles.Any(other => Overlaps(rect, other)), "overlapping tiles at image slot " + index);
                        rectangles.Add(rect);
                    }

                    double imageArea = width * height;
                    double coveredArea = rectangles.Sum(rect => (rect.UpperRight.X - rect.UpperLeft.X) * (rect.UpperLeft.Y - rect.LowerLeft.Y));
                    Require(Math.Abs(imageArea - coveredArea) < imageArea * 1e-9, "uncovered image area at slot " + index);
                }
            }
        }

        private static bool Overlaps(Rectangle3d first, Rectangle3d second)
        {
            return Math.Min(first.LowerRight.X, second.LowerRight.X) - Math.Max(first.UpperLeft.X, second.UpperLeft.X) > 1e-6
                && Math.Min(first.UpperLeft.Y, second.UpperLeft.Y) - Math.Max(first.LowerRight.Y, second.LowerRight.Y) > 1e-6;
        }

        private static void CheckDrawing(Database db, int modelCount, int paperCount, int tilesPerGroup = 96)
        {
            var modelFrames = new HashSet<ObjectId>();
            var paperFrames = new HashSet<ObjectId>();
            int modelGroups = 0;
            int paperGroups = 0;
            using (Transaction read = db.TransactionManager.StartOpenCloseTransaction())
            {
                var blocks = (BlockTable)read.GetObject(db.BlockTableId, OpenMode.ForRead);
                foreach (ObjectId blockId in blocks)
                {
                    var block = (BlockTableRecord)read.GetObject(blockId, OpenMode.ForRead);
                    Require(!block.IsFromExternalReference, "unexpected external drawing reference");
                    foreach (ObjectId id in block)
                    {
                        DBObject entity = read.GetObject(id, OpenMode.ForRead);
                        Require(!(entity is RasterImage), "unexpected external raster entity");
                        if (!(entity is Ole2Frame frame))
                            continue;
                        Require(IsEmbedded(frame) && block.IsLayout, "OLE frame missing payload or unexpectedly linked");
                        var layout = (Layout)read.GetObject(block.LayoutId, OpenMode.ForRead);
                        if (layout.ModelType)
                            modelFrames.Add(id);
                        else if (layout.LayoutName == PaperLayout)
                            paperFrames.Add(id);
                        else
                            throw new InvalidOperationException("OLE found outside the two tested spaces");
                    }
                }

                ObjectId imageDictionaryId = RasterImageDef.GetImageDictionary(db);
                if (!imageDictionaryId.IsNull)
                {
                    var imageDictionary = (DBDictionary)read.GetObject(imageDictionaryId, OpenMode.ForRead);
                    Require(imageDictionary.Count == 0, "unexpected raster image definition");
                }

                var groups = (DBDictionary)read.GetObject(db.GroupDictionaryId, OpenMode.ForRead);
                foreach (DBDictionaryEntry entry in groups)
                {
                    var group = (Group)read.GetObject(entry.Value, OpenMode.ForRead);
                    ObjectId[] members = group.GetAllEntityIds();
                    Require(group.Selectable && members.Length == tilesPerGroup, "large image did not retain its complete tile group");
                    if (members.All(modelFrames.Contains))
                    {
                        modelGroups++;
                        modelFrames.ExceptWith(members);
                    }
                    else
                    {
                        Require(members.All(paperFrames.Contains), "tile group references missing frames or crosses spaces");
                        paperGroups++;
                        paperFrames.ExceptWith(members);
                    }
                }
            }
            int model = modelFrames.Count + modelGroups;
            int paper = paperFrames.Count + paperGroups;
            Require(model == modelCount && paper == paperCount, "unexpected embedded counts, model " + model + ", paper " + paper);
        }

        private static bool IsEmbedded(Ole2Frame frame)
        {
            return !frame.IsLinked && (frame.Type == Ole2Frame.ItemType.Static || frame.Type == Ole2Frame.ItemType.Embedded);
        }

        private static void PlotSpace(Document doc, string layoutName, string pdfName)
        {
            LayoutManager.Current.CurrentLayout = layoutName;
            doc.Editor.Command("_.ZOOM", "_Extents");
            using (Transaction read = doc.Database.TransactionManager.StartOpenCloseTransaction())
            {
                var layout = (Layout)read.GetObject(LayoutManager.Current.GetLayoutId(layoutName), OpenMode.ForRead);
                using (var settings = new PlotSettings(layout.ModelType))
                using (var info = new PlotInfo())
                {
                    settings.CopyFrom(layout);
                    PlotSettingsValidator validator = PlotSettingsValidator.Current;
                    validator.SetPlotConfigurationName(settings, "DWG To PDF.pc3", "ISO_A3_(297.00_x_420.00_MM)");
                    validator.RefreshLists(settings);
                    validator.SetPlotRotation(settings, PlotRotation.Degrees000);
                    using (var view = doc.Editor.GetCurrentView())
                    {
                        Matrix3d wcsToDcs = (Matrix3d.Displacement(view.Target - Point3d.Origin)
                            * Matrix3d.Rotation(-view.ViewTwist, view.ViewDirection, Point3d.Origin)
                            * Matrix3d.PlaneToWorld(view.ViewDirection)).Inverse();
                        Point3d lower = new Point3d(0, 0, 0).TransformBy(wcsToDcs);
                        Point3d upper = new Point3d(340, 430, 0).TransformBy(wcsToDcs);
                        validator.SetPlotWindowArea(settings, new Extents2d(lower.X, lower.Y, upper.X, upper.Y));
                    }
                    validator.SetPlotType(settings, Autodesk.AutoCAD.DatabaseServices.PlotType.Window);
                    validator.SetUseStandardScale(settings, true);
                    validator.SetStdScaleType(settings, StdScaleType.ScaleToFit);
                    validator.SetPlotCentered(settings, true);
                    settings.PlotPlotStyles = false;
                    info.Layout = layout.ObjectId;
                    info.OverrideSettings = settings;
                    new PlotInfoValidator { MediaMatchingPolicy = MatchingPolicy.MatchEnabled }.Validate(info);
                    string path = Path.Combine(Root, pdfName);
                    using (PlotEngine engine = PlotFactory.CreatePublishEngine())
                    using (var page = new PlotPageInfo())
                    {
                        engine.BeginPlot(null, null);
                        engine.BeginDocument(info, doc.Name, null, 1, true, path);
                        engine.BeginPage(page, info, true, null);
                        engine.BeginGenerateGraphics(null);
                        engine.EndGenerateGraphics(null);
                        engine.EndPage(null);
                        engine.EndDocument(null);
                        engine.EndPlot(null);
                    }
                    Require(File.Exists(path) && new FileInfo(path).Length > 0, "missing plot " + pdfName);
                }
            }
        }

        private static void Require(bool condition, string reason)
        {
            if (!condition) throw new InvalidOperationException(reason);
        }

        private static void Run(string name, Action<Document> action)
        {
            try
            {
                action(TestDocument);
                File.AppendAllText(Path.Combine(Root, "results.txt"), "PASS " + name + Environment.NewLine);
            }
            catch (System.Exception error)
            {
                File.AppendAllText(Path.Combine(Root, "results.txt"), "FAIL " + name + Environment.NewLine + error + Environment.NewLine);
            }
        }
    }
}
