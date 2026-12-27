using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.EditorInput;
using Autodesk.AutoCAD.Geometry;
using Autodesk.AutoCAD.Runtime;
using Application = Autodesk.AutoCAD.ApplicationServices.Application;

namespace XYDSignTool.Tests
{
    public partial class V13Tests
    {
        private static readonly Dictionary<string, Point2d> V16Paper = new Dictionary<string, Point2d>
        {
            ["A0"] = new Point2d(1189, 841), ["A0+0.25"] = new Point2d(1486, 841), ["A0+0.5"] = new Point2d(1783, 841),
            ["A1"] = new Point2d(841, 594), ["A1+0.25"] = new Point2d(1051, 594), ["A1+0.5"] = new Point2d(1261, 594),
            ["A1+0.75"] = new Point2d(1471, 594), ["A1+1"] = new Point2d(1682, 594),
            ["A2"] = new Point2d(594, 420), ["A2+0.25"] = new Point2d(743, 420), ["A2+0.5"] = new Point2d(891, 420),
            ["A2+0.75"] = new Point2d(1041, 420), ["A2+1"] = new Point2d(1189, 420), ["A2+1.25"] = new Point2d(1338, 420),
            ["A2+1.5"] = new Point2d(1486, 420), ["A2+1.75"] = new Point2d(1635, 420), ["A2+2"] = new Point2d(1783, 420),
            ["A3"] = new Point2d(420, 297), ["A3+0.25"] = new Point2d(525, 297), ["A3+0.5"] = new Point2d(630, 297),
            ["A4"] = new Point2d(210, 297)
        };

        [CommandMethod("XYD_V16_TEST")]
        public void VerifyV16()
        {
            var root = Environment.GetEnvironmentVariable("XYD_V16_TEST_ROOT");
            var output = Environment.GetEnvironmentVariable("XYD_V16_TEST_OUTPUT");
            Check(Path.GetFileName(Application.DocumentManager.MdiActiveDocument.Name) == "test-input.dwg" &&
                !string.IsNullOrEmpty(root) && !string.IsNullOrEmpty(output), "scratch drawing and runner settings expected");
            Directory.CreateDirectory(output);
            var lines = new List<string>();
            void Run(string name, Action action)
            {
                try { action(); lines.Add("PASS " + name); }
                catch (System.Exception ex) { lines.Add("FAIL " + name + " " + ex); }
            }
            string library = Path.Combine(root, "Blocks", "XYD_TitleBlocks.dwg");
            string signs = Path.Combine(root, "Blocks", "XYD_Blocks.dwg");
            Run("renamed signs, bilingual rows, count, writeback and explosion protection", () => VerifyV16Signs(signs, output));
            Run("27 native frame states, six shared cover sizes, visible text grips and save/reopen", () => VerifyV16Frames(library, output));
            Run("V2 independent and dynamic attribute frames", () => VerifyV20Frames(output));
            Run("stale sample handles and safe recovery", () => VerifyMissingHandle(output));
            Run("client MTEXT box, legacy alignment, source rebind and DWG center", () => VerifyClientWrapBox(output));
            Run("wizard accepts copied TEXT and new MTEXT only in the sample bounds and space", () => VerifyCopiedFrameText(output));
            Run("frame formatting and external sample round trip", () => VerifyFrameWorkflow(output));
            Run("external dynamic frames, layout, rich text, backup and version", () => VerifyExternalFrames(output));
            Run("duplicate attribute rejection and field protection", () => VerifyDuplicateAndProtectedTags(output));
            Run("22 injected media, 1 mm margins and representative PDFs", () => VerifyV16PlotMedia(root, library, output));
            Run("prefix/suffix opt-in, filename collision and explicit directory writeback", () => VerifyV16Affixes(output));
            Run("CAD sign and directory table break settings survive reopening", () => VerifyTableBreaks(output));
            File.WriteAllLines(Path.Combine(output, "results.txt"), lines);
        }

        private static void VerifyTableBreaks(string output)
        {
            var path = Path.Combine(output, "table-breaks.dwg");
            var tables = new List<Handle>();
            var priorDatabase = HostApplicationServices.WorkingDatabase;
            using (var db = new Database(true, true))
            {
                HostApplicationServices.WorkingDatabase = db;
                try
                {
                    var signs = StandardSignAdapter.Rows(Enumerable.Range(1, 18).Select(i =>
                        SortFixture("站房", "吊挂", i.ToString(), "标识 " + i)).ToList());
                    var columns = StandardSignAdapter.Profile(false).Columns.Where(c => c.Id == "Name" || c.Id == "No").ToList();
                    AttributeReportExporter.Cad(db, Point3d.Origin, signs, columns, "标识清单", true);
                    var directory = Enumerable.Range(1, 18).Select(i => new TitleBlockModel { DrawNum = i.ToString(), DrawTitle = "图纸 " + i }).ToList();
                    var directoryColumns = new List<DirColumnDef>
                    {
                        new DirColumnDef { Header = "图号", BindingPath = "DrawNum", DefaultWidth = 30 },
                        new DirColumnDef { Header = "图纸名称", BindingPath = "DrawTitle", DefaultWidth = 90 }
                    };
                    typeof(BatchCommands).GetMethod("DrawDynamicDirectoryTable", BindingFlags.Instance | BindingFlags.NonPublic)
                        .Invoke(new BatchCommands(), new object[] { db, new Point3d(0, -20000, 0), directory, directoryColumns });

                    using (var tr = db.TransactionManager.StartTransaction())
                    {
                        var space = (BlockTableRecord)tr.GetObject(db.CurrentSpaceId, OpenMode.ForRead);
                        foreach (ObjectId id in space)
                        {
                            var table = tr.GetObject(id, OpenMode.ForRead) as Table;
                            if (table == null) continue;
                            CheckTableBreakDefaults(table);
                            tables.Add(table.Handle);
                        }
                        Check(tables.Count == 2, "both generators create native CAD tables");
                        tr.Commit();
                    }
                    db.SaveAs(path, DwgVersion.AC1032);
                }
                finally { HostApplicationServices.WorkingDatabase = priorDatabase; }
            }

            using (var db = new Database(false, true))
            {
                db.ReadDwgFile(path, FileShare.Read, true, "");
                using (var tr = db.TransactionManager.StartTransaction())
                    foreach (var handle in tables)
                        CheckTableBreakDefaults((Table)tr.GetObject(db.GetObjectId(false, handle, 0), OpenMode.ForRead));
            }
        }

        private static void CheckTableBreakDefaults(Table table)
        {
            const TableBreakOptions options = TableBreakOptions.EnableBreaking | TableBreakOptions.RepeatTopLabels |
                TableBreakOptions.AllowManualPositions | TableBreakOptions.AllowManualHeights;
            Check(table.BreakEnabled && table.BreakFlowDirection == TableBreakFlowDirection.Right && table.BreakOptions == options,
                "all six break options match " + table.Cells[0, 0].TextString + " actual " + table.BreakOptions);
        }

        private static ObjectId _lockedFixture;
        private static ObjectId _legacyFixture;
        private static ObjectId[] _blockLayers;
        private static ObjectId _unrelatedLayer;

        [CommandMethod("XYD_V16_BLOCK_LAYER_FIXTURE")]
        public void CreateBlockLayerFixture()
        {
            var doc = Application.DocumentManager.MdiActiveDocument;
            Check(Path.GetFileName(doc.Name) == "test-input.dwg", "scratch drawing expected");
            var db = doc.Database;
            var id = CreateFrame(db, "XYD_LAYER_TEST", new Dictionary<string, string> { ["DRAWTITLE"] = "测试" });
            using (var tr = db.TransactionManager.StartTransaction())
            {
                var layers = (LayerTable)tr.GetObject(db.LayerTableId, OpenMode.ForWrite);
                ObjectId AddLayer(string name)
                {
                    var layer = new LayerTableRecord { Name = name };
                    layers.Add(layer);
                    tr.AddNewlyCreatedDBObject(layer, true);
                    return layer.ObjectId;
                }
                _blockLayers = new[] { AddLayer("XYD_QA_Parent"), AddLayer("XYD_QA_Attribute"),
                    AddLayer("XYD_QA_Nested"), AddLayer("XYD_QA_Geometry") };
                _unrelatedLayer = AddLayer("XYD_QA_Unrelated");
                var parent = (BlockReference)tr.GetObject(id, OpenMode.ForWrite);
                parent.LayerId = _blockLayers[0];
                var attribute = (AttributeReference)tr.GetObject(parent.AttributeCollection.Cast<ObjectId>().Single(), OpenMode.ForWrite);
                attribute.LayerId = _blockLayers[1];
                var table = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForWrite);
                var nested = new BlockTableRecord { Name = "XYD_NESTED_LAYER_TEST" };
                table.Add(nested);
                tr.AddNewlyCreatedDBObject(nested, true);
                var line = new Line(Point3d.Origin, new Point3d(10, 10, 0)) { LayerId = _blockLayers[3] };
                nested.AppendEntity(line);
                tr.AddNewlyCreatedDBObject(line, true);
                var definition = (BlockTableRecord)tr.GetObject(parent.BlockTableRecord, OpenMode.ForWrite);
                var reference = new BlockReference(Point3d.Origin, nested.ObjectId) { LayerId = _blockLayers[2] };
                definition.AppendEntity(reference);
                tr.AddNewlyCreatedDBObject(reference, true);
                foreach (ObjectId layer in _blockLayers.Concat(new[] { _unrelatedLayer }))
                    ((LayerTableRecord)tr.GetObject(layer, OpenMode.ForWrite)).IsLocked = true;
                tr.Commit();
            }
            doc.Editor.SetImpliedSelection(new[] { id });
        }

        [CommandMethod("XYD_V16_BLOCK_LAYER_CHECK", CommandFlags.NoUndoMarker)]
        public void CheckLayersUnlocked() => VerifyBlockLayers(false);

        [CommandMethod("XYD_V16_BLOCK_LAYER_UNDO", CommandFlags.NoUndoMarker)]
        public void CheckLayersRestored()
        {
            VerifyBlockLayers(true);
            var output = Environment.GetEnvironmentVariable("XYD_V16_TEST_OUTPUT");
            File.WriteAllText(Path.Combine(output, "block-layers.txt"), "PASS unlock block, attribute and nested layers, skip unrelated layer and undo");
        }

        private static void VerifyBlockLayers(bool locked)
        {
            var db = Application.DocumentManager.MdiActiveDocument.Database;
            using (var tr = db.TransactionManager.StartTransaction())
            {
                foreach (var id in _blockLayers)
                    Check(((LayerTableRecord)tr.GetObject(id, OpenMode.ForRead)).IsLocked == locked, "block layer state");
                Check(((LayerTableRecord)tr.GetObject(_unrelatedLayer, OpenMode.ForRead)).IsLocked, "unrelated layer stays locked");
            }
        }

        [CommandMethod("XYD_V16_ROTATED_FRAME")]
        public void InsertRotatedFrame()
        {
            var doc = Application.DocumentManager.MdiActiveDocument;
            Check(Path.GetFileName(doc.Name) == "test-input.dwg", "scratch drawing expected");
            var db = doc.Database;
            var oldUcs = doc.Editor.CurrentUserCoordinateSystem;
            var ucs = Matrix3d.Displacement(new Vector3d(240, -80, 10)) *
                      Matrix3d.Rotation(0.37, Vector3d.ZAxis, Point3d.Origin);
            using (var tr = db.TransactionManager.StartTransaction())
            {
                var styles = (TextStyleTable)tr.GetObject(db.TextStyleTableId, OpenMode.ForWrite);
                var legacyStyle = new TextStyleTableRecord { Name = "MyTitleBlockStyle", FileName = "arial.ttf", ObliquingAngle = 0.31 };
                styles.Add(legacyStyle);
                tr.AddNewlyCreatedDBObject(legacyStyle, true);
                tr.Commit();
            }
            try
            {
                doc.Editor.CurrentUserCoordinateSystem = ucs;
                BlockManager.InsertBlockFromLibrary("XYD-TITLEBLOCK_A2+0.25");
                using (var tr = db.TransactionManager.StartTransaction())
                {
                    var space = (BlockTableRecord)tr.GetObject(db.CurrentSpaceId, OpenMode.ForRead);
                    var inserts = space.Cast<ObjectId>().Select(id => tr.GetObject(id, OpenMode.ForRead)).OfType<BlockReference>();
                    Point3d expected = new Point3d(3000, 400, 0).TransformBy(ucs);
                    var frame = inserts.Single(block => block.Position.DistanceTo(expected) < 1e-7);
                    var definition = (BlockTableRecord)tr.GetObject(frame.DynamicBlockTableRecord, OpenMode.ForRead);
                    Check(definition.BlockScaling == BlockScaling.Uniform, "native frame only allows uniform scaling");
                    var template = definition.Cast<ObjectId>().Select(id => tr.GetObject(id, OpenMode.ForRead)).OfType<AttributeDefinition>()
                        .ToDictionary(attribute => attribute.Tag);
                    Vector3d edge = Vector3d.XAxis.TransformBy(frame.BlockTransform).GetNormal();
                    Check(edge.IsEqualTo(Vector3d.XAxis.TransformBy(ucs).GetNormal()), "frame follows the current UCS axis");
                    Check(frame.AttributeCollection.Count == 3, "all frame attributes were attached");
                    foreach (ObjectId id in frame.AttributeCollection)
                    {
                        var attr = (AttributeReference)tr.GetObject(id, OpenMode.ForRead);
                        var baseline = Vector3d.XAxis.RotateBy(attr.Rotation, Vector3d.ZAxis)
                            .TransformBy(Matrix3d.PlaneToWorld(attr.Normal)).GetNormal();
                        var style = (TextStyleTableRecord)tr.GetObject(attr.TextStyleId, OpenMode.ForRead);
                        Check(baseline.IsEqualTo(edge) && Math.Abs(attr.Oblique) < 1e-8 && Math.Abs(style.ObliquingAngle) < 1e-8,
                            "attribute remains upright and parallel to the frame " + attr.Tag);
                        Check(AttributeAnchor(attr).DistanceTo(template[attr.Tag].AlignmentPoint.TransformBy(frame.BlockTransform)) < 1e-7,
                            "attribute stays anchored to its position in the frame " + attr.Tag);
                    }
                    Check(doc.Editor.CurrentUserCoordinateSystem.IsEqualTo(ucs), "insertion keeps the drawing UCS");
                }
                string output = Environment.GetEnvironmentVariable("XYD_V16_TEST_OUTPUT");
                File.WriteAllText(Path.Combine(output, "rotated-frame.txt"), "PASS rotated UCS, frame and text have aligned axes and anchors");
            }
            finally { doc.Editor.CurrentUserCoordinateSystem = oldUcs; }
        }

        [CommandMethod("XYD_V16_INSERT_FRAME")]
        public void InsertV16Frame()
        {
            var doc = Application.DocumentManager.MdiActiveDocument;
            Check(Path.GetFileName(doc.Name) == "test-input.dwg", "scratch drawing expected");
            BlockManager.InsertBlockFromLibrary("XYD-TITLEBLOCK_A1+0.5");
            var frame = TitleBlockExtractor.ScanDatabase(doc.Database, doc.Name).Single(item => item.PageSizeFromDynamicBlock);
            Check(frame.PageSize == "A1+0.5" && Math.Abs(frame.MaxPt.X - frame.MinPt.X - 1261) < .01,
                "the public insertion route selects the correct native visibility state");
            using (var tr = doc.Database.TransactionManager.StartTransaction())
                Check(((BlockReference)tr.GetObject(frame.ObjId, OpenMode.ForRead)).Layer == "MyTitleBlock",
                    "built-in frame uses its source library layer");
            var output = Environment.GetEnvironmentVariable("XYD_V16_TEST_OUTPUT");
            File.WriteAllText(Path.Combine(output, "frame-insert.txt"), "PASS built-in frame insertion");
        }

        [CommandMethod("XYD_V16_REUSE_FIXTURE")]
        public void CreateV16ReuseFixture()
        {
            var doc = Application.DocumentManager.MdiActiveDocument;
            Check(Path.GetFileName(doc.Name) == "test-input.dwg", "scratch drawing expected");
            _lockedFixture = SignExtractor.ExtractFromDatabase(doc.Database).Single().ObjId;
            CheckExplosionRefused(_lockedFixture);
            using (var tr = doc.Database.TransactionManager.StartTransaction())
            {
                var block = (BlockReference)tr.GetObject(_lockedFixture, OpenMode.ForRead);
                Check(block.Layer == "XYD-Style", "built-in sign uses its original library layer");
                var definition = (BlockTableRecord)tr.GetObject(block.DynamicBlockTableRecord, OpenMode.ForWrite);
                definition.Explodable = true;
                foreach (ObjectId anonymous in definition.GetAnonymousBlockIds())
                    ((BlockTableRecord)tr.GetObject(anonymous, OpenMode.ForWrite)).Explodable = true;
                tr.Commit();
            }
        }

        [CommandMethod("XYD_V16_LOCK_FIXTURE")]
        public void CreateV16LockFixture()
        {
            var doc = Application.DocumentManager.MdiActiveDocument;
            Check(Path.GetFileName(doc.Name) == "test-input.dwg", "scratch drawing expected");
            var items = SignExtractor.ExtractFromDatabase(doc.Database);
            Check(items.Count == 3, "library A and D inserts use one recognized definition");
            foreach (ObjectId id in items.Select(item => item.ObjId).Distinct())
                CheckExplosionRefused(id);
            var attrs = new Dictionary<string, string> { ["--XYDNAME"] = "QA", ["XYD-NUMBER"] = "QA", ["XYD-SIZE"] = "200*300" };
            _legacyFixture = CreateFrame(doc.Database, "XYD_LEGACY_QA", attrs);
        }

        [CommandMethod("XYD_V16_LOCK_CHECK", CommandFlags.NoUndoMarker)]
        public void VerifyV16Lock()
        {
            var doc = Application.DocumentManager.MdiActiveDocument;
            using (var tr = doc.Database.TransactionManager.StartTransaction())
            {
                var block = (BlockReference)tr.GetObject(_legacyFixture, OpenMode.ForRead);
                Check(!((BlockTableRecord)tr.GetObject(block.BlockTableRecord, OpenMode.ForRead)).Explodable, "legacy block is locked");
            }
            CheckExplosionRefused(_legacyFixture);
        }

        [CommandMethod("XYD_V16_UNDO_CHECK")]
        public void VerifyV16Undo()
        {
            var doc = Application.DocumentManager.MdiActiveDocument;
            using (var tr = doc.Database.TransactionManager.StartTransaction())
            {
                var block = (BlockReference)tr.GetObject(_legacyFixture, OpenMode.ForRead);
                Check(((BlockTableRecord)tr.GetObject(block.BlockTableRecord, OpenMode.ForRead)).Explodable, "one Undo restores legacy definition");
            }
            string output = Environment.GetEnvironmentVariable("XYD_V16_TEST_OUTPUT");
            File.WriteAllText(Path.Combine(output, "lock-undo.txt"), "PASS native EXPLODE and Undo");
        }

        private static void CheckExplosionRefused(ObjectId id)
        {
            var editor = Application.DocumentManager.MdiActiveDocument.Editor;
            editor.Command("_.EXPLODE", SelectionSet.FromObjectIds(new[] { id }), "");
            Check(!id.IsErased, "native EXPLODE refuses protected reference");
        }

        private static void VerifyV16Signs(string library, string output)
        {
            const string original = "XYD-SIGNBLOCK_DYNAMIC_1TO1";
            const string renamed = "改名后的动态图块";
            var flags = BindingFlags.NonPublic | BindingFlags.Static;
            var protect = typeof(SignExtractor).GetMethod("ProtectLocalSigns", flags);
            var snapshot = Path.Combine(output, "renamed-signs.dwg");
            ObjectId dynamicId;
            using (var db = new Database(false, true))
            {
                db.ReadDwgFile(library, FileShare.Read, true, "");
                var first = SignExtractor.ExtractFromDatabase(db).First(item => item.Mode == "CN");
                dynamicId = first.ObjId;
                using (var tr = db.TransactionManager.StartTransaction())
                {
                    var block = (BlockReference)tr.GetObject(dynamicId, OpenMode.ForRead);
                    var definition = (BlockTableRecord)tr.GetObject(block.DynamicBlockTableRecord, OpenMode.ForWrite);
                    Check(!definition.Explodable && definition.Name == original, "library dynamic definition is protected");
                    Check(definition.BlockScaling == BlockScaling.Uniform &&
                          ((BlockTableRecord)tr.GetObject(block.BlockTableRecord, OpenMode.ForRead)).BlockScaling == BlockScaling.Uniform,
                        "normal and anonymous sign definitions enforce uniform scaling");
                    Check(block.ScaleFactors.X == 300 && block.ScaleFactors.Y == 300 && block.ScaleFactors.Z == 300,
                        "library sample sizes use a scale of 300");
                    foreach (ObjectId id in definition)
                    {
                        var entity = tr.GetObject(id, OpenMode.ForRead);
                        if (entity is MText mtext) Check(Math.Abs(mtext.TextHeight - 2.5) < 1e-8, "1:1 fixed label height");
                        if (entity is AttributeDefinition text && !text.Invisible)
                            Check(Math.Abs(text.Height - 2.5) < 1e-8, "1:1 visible attribute height");
                    }
                    definition.Name = renamed;
                    definition.Explodable = true;
                    tr.Commit();
                }
                var normal = new Dictionary<string, string> { ["--XYDNAME"] = "改名普通", ["XYD-NUMBER"] = "LEGACY", ["XYD-SIZE"] = "300*200" };
                ObjectId legacy = CreateFrame(db, "LOCAL_RENAMED", normal);
                var bilingual = new Dictionary<string, string> { ["--XYDNAME"] = "改名双语", ["XYD-NUMBER"] = "CNEN",
                    ["XYD-CNSIZE"] = "300*200", ["XYD-ENSIZE"] = "700*200", ["--XYDISCOUNT"] = "否" };
                ObjectId dual = CreateFrame(db, "LOCAL_BILINGUAL", bilingual);
                ObjectId unrelated = CreateFrame(db, "LOCAL_OTHER", new Dictionary<string, string> { ["--XYDNAME"] = "别的块", ["XYD-NUMBER"] = "OTHER" });
                var items = SignExtractor.ExtractFromDatabase(db, true);
                Check(items.Count(item => item.ObjId == dynamicId) == 2 && items.All(item => item.ObjId != unrelated), "schema lookup and unrelated block");
                Check(items.Single(item => item.ObjId == legacy).Width == 300 && items.Count(item => item.ObjId == dual) == 2 &&
                    SignExtractor.ExtractFromDatabase(db).All(item => item.ObjId != dual), "legacy bilingual and count filtering");
                Check((int)protect.Invoke(null, new object[] { db }) >= 3, "existing recognized definitions are protected");
                using (var tr = db.TransactionManager.StartTransaction())
                {
                    bool Explodable(ObjectId id)
                    {
                        var block = (BlockReference)tr.GetObject(id, OpenMode.ForRead);
                        return ((BlockTableRecord)tr.GetObject(block.BlockTableRecord, OpenMode.ForRead)).Explodable;
                    }
                    Check(!Explodable(dynamicId) && !Explodable(legacy) && !Explodable(dual) && Explodable(unrelated), "protection scope");
                }
                db.SaveAs(snapshot, DwgVersion.AC1032);
            }
            var rows = StandardSignAdapter.Rows(SignExtractor.ExtractExternalDatabase(snapshot));
            var selected = rows.First(row => row.BlockName == renamed && row.SignState == "D型" && row.Mode == "CN");
            selected.Cells["Name"].Value = "更新后中文";
            Check(AttributeMappingWriter.Write(new[] { selected }, StandardSignAdapter.Profile(false), false).Updated == 1, "renamed dynamic writeback");
            Check(SignExtractor.ExtractExternalDatabase(snapshot).Any(item => item.Name == "更新后中文"), "correct active attribute survives save");
        }

        private static void VerifyV16Frames(string library, string output)
        {
            var flags = BindingFlags.NonPublic | BindingFlags.Static;
            var frameType = typeof(BlockManager).Assembly.GetType("XYDSignTool.TitleFrameLibrary");
            var map = frameType.GetMethod("TryGetInsertion", flags);
            var set = frameType.GetMethod("SetPaper", flags);
            var import = typeof(BlockManager).GetMethod("ImportBlockDefinition", flags);
            var file = Path.Combine(output, "all-frames.dwg");
            var dims = new Dictionary<string, Point2d>(V16Paper)
            {
                ["A2封面"] = V16Paper["A2"],
                ["A4竖向封面"] = new Point2d(210, 297),
                ["A4横向封面"] = new Point2d(297, 210),
                ["A3横向封面"] = V16Paper["A3"],
                ["A1横向封面"] = V16Paper["A1"],
                ["A0横向封面"] = V16Paper["A0"]
            };
            var savedAttributes = new Dictionary<Handle, (Point3d Anchor, string Text)>();
            var insertionPoints = new Dictionary<string, Point3d>();
            using (var db = new Database(true, true))
            {
                int position = 0;
                foreach (var pair in dims)
                {
                    object[] mapped = { "XYD-TITLEBLOCK_" + pair.Key, null, null };
                    Check((bool)map.Invoke(null, mapped), "entry " + pair.Key);
                    string definition = (string)mapped[1], token = (string)mapped[2];
                    bool isCover = pair.Key.EndsWith("封面", StringComparison.Ordinal);
                    if (isCover) Check(definition == "XYD-TITLEBLOCK_COVER_V16_R4", "one shared cover definition");
                    object[] args = { db, library, definition, DuplicateRecordCloning.Ignore, null };
                    Check((bool)import.Invoke(null, args), "import " + pair.Key + " " + args[4]);
                    var insertion = new Point3d(position++ * 3000, 0, 0);
                    insertionPoints.Add(pair.Key, insertion);
                    var id = CreateFrame(db, definition, new Dictionary<string, string>
                        { ["DRAWTITLE"] = pair.Key, ["DRAWNUM"] = "QA-" + pair.Key, ["DRAWSCALE"] = "1:1" },
                        transformed: false, position: insertion);
                    using (var tr = db.TransactionManager.StartTransaction())
                    {
                        var insert = (BlockReference)tr.GetObject(id, OpenMode.ForWrite);
                        Check(insert.IsDynamicBlock, "native dynamic " + pair.Key);
                        set.Invoke(null, new object[] { insert, definition, token });
                        var properties = insert.DynamicBlockReferencePropertyCollection.Cast<DynamicBlockReferenceProperty>().ToList();
                        Check(properties.All(prop => !prop.PropertyName.StartsWith("XYD_PAGESIZE", StringComparison.OrdinalIgnoreCase)),
                            "no PAGESIZE text grip " + pair.Key);
                        var block = (BlockTableRecord)tr.GetObject(insert.DynamicBlockTableRecord, OpenMode.ForRead);
                        Check(block.BlockScaling == BlockScaling.Uniform, "uniform scale enforced " + pair.Key);
                        Check(block.Cast<ObjectId>().Select(child => tr.GetObject(child, OpenMode.ForRead)).OfType<AttributeDefinition>()
                            .All(attribute => !attribute.Tag.Equals("PAGESIZE", StringComparison.OrdinalIgnoreCase)),
                            "no PAGESIZE definition " + pair.Key);
                        var tags = insert.AttributeCollection.Cast<ObjectId>().Select(attributeId =>
                            ((AttributeReference)tr.GetObject(attributeId, OpenMode.ForRead)).Tag);
                        var expectedTags = isCover ? new[] { "DRAWNUM", "DRAWTITLE" } : new[] { "DRAWNUM", "DRAWTITLE", "DRAWSCALE" };
                        Check(new HashSet<string>(tags, StringComparer.OrdinalIgnoreCase).SetEquals(expectedTags),
                            "only title block text attributes " + pair.Key);
                        var positions = new List<(ObjectId Id, Point3d Before, string Text, double Delta)>();
                        foreach (ObjectId attributeId in insert.AttributeCollection)
                        {
                            var attribute = (AttributeReference)tr.GetObject(attributeId, OpenMode.ForRead);
                            var move = properties.FirstOrDefault(prop => prop.PropertyName.StartsWith("XYD_" + attribute.Tag, StringComparison.Ordinal) &&
                                prop.PropertyName.EndsWith("X", StringComparison.OrdinalIgnoreCase) && !prop.ReadOnly);
                            Check(move != null, "independent grip " + attribute.Tag + " " + pair.Key);
                            Check(move.VisibleInCurrentVisibilityState, "active text grip " + attribute.Tag + " " + pair.Key);
                            double delta = (positions.Count + 1) * 15.0;
                            positions.Add((attributeId, AttributeAnchor(attribute), attribute.TextString, delta));
                            move.Value = Convert.ToDouble(move.Value) + delta;
                        }
                        if (properties.Any(prop => prop.PropertyName == "图幅"))
                        {
                            var visibility = properties.Single(prop => prop.PropertyName == "图幅");
                            var another = visibility.GetAllowedValues().OfType<string>().First(value => value != token);
                            set.Invoke(null, new object[] { insert, definition, another });
                            set.Invoke(null, new object[] { insert, definition, token });
                        }
                        foreach (var positionBefore in positions)
                        {
                            var updated = (AttributeReference)tr.GetObject(positionBefore.Id, OpenMode.ForRead);
                            Check(Math.Abs(AttributeAnchor(updated).X - positionBefore.Before.X - positionBefore.Delta) < .01 &&
                                updated.TextString == positionBefore.Text, "native move and state switch preserve position and text " + pair.Key + " " + updated.Tag);
                            savedAttributes.Add(updated.Handle, (AttributeAnchor(updated), updated.TextString));
                        }
                        tr.Commit();
                    }
                }
                db.SaveAs(file, DwgVersion.AC1032);
            }
            var records = TitleBlockExtractor.ScanExternalDwg(file, true, out int ignored);
            Check(ignored == 0 && records.Count == dims.Count, "all frame states reopen and are recognized: " + records.Count);
            foreach (var record in records)
            {
                var expected = dims[record.DrawTitle];
                var insertion = insertionPoints[record.DrawTitle];
                var paper = record.DrawTitle.EndsWith("封面", StringComparison.Ordinal) ? record.DrawTitle.Substring(0, 2) : record.DrawTitle;
                Check(record.PageSizeFromDynamicBlock && record.PageSize == paper &&
                    Math.Abs(record.MaxPt.X - insertion.X) < .01 && Math.Abs(record.MinPt.Y - insertion.Y) < .01 &&
                    Math.Abs(record.MaxPt.X - record.MinPt.X - expected.X) < .01 &&
                    Math.Abs(record.MaxPt.Y - record.MinPt.Y - expected.Y) < .01, "paper state and exact outline " + record.DrawTitle +
                    " found " + (record.MaxPt.X - record.MinPt.X) + "x" + (record.MaxPt.Y - record.MinPt.Y) + " token " + record.PageSize);
                Check(record.DrawNum == "QA-" + record.DrawTitle, "drawing number survives reopening " + record.DrawTitle);
            }
            using (var reopened = new Database(false, true))
            {
                reopened.ReadDwgFile(file, FileShare.Read, true, "");
                reopened.CloseInput(true);
                using (var tr = reopened.TransactionManager.StartTransaction())
                {
                    foreach (var entry in savedAttributes)
                    {
                        var attr = (AttributeReference)tr.GetObject(reopened.GetObjectId(false, entry.Key, 0), OpenMode.ForRead);
                        Check(AttributeAnchor(attr).DistanceTo(entry.Value.Anchor) < .01 && attr.TextString == entry.Value.Text,
                            "adjusted attribute position and value survive reopening " + attr.Tag);
                    }
                    var table = (BlockTable)tr.GetObject(reopened.BlockTableId, OpenMode.ForRead);
                    var previous = (BlockTableRecord)tr.GetObject(table["XYD-TITLEBLOCK_A1_V16_R4"], OpenMode.ForWrite);
                    previous.Name = "XYD-TITLEBLOCK_A1_V16_R3";
                    tr.Commit();
                }
                var nonCovers = TitleBlockExtractor.ScanDatabase(reopened, file);
                Check(nonCovers.Count == V16Paper.Count, "exclude all native cover sizes");
                var priorFrame = nonCovers.Single(frame => frame.DrawTitle == "A1+0.5");
                Check(priorFrame.PageSizeFromDynamicBlock && priorFrame.PageSize == "A1+0.5",
                    "previously inserted dynamic family still resolves its active state");
            }
        }

        private static Point3d AttributeAnchor(AttributeReference attr) => attr.IsDefaultAlignment ? attr.Position : attr.AlignmentPoint;

        private static void VerifyV16Affixes(string output)
        {
            var flags = BindingFlags.NonPublic | BindingFlags.Static;
            var name = typeof(BatchPlotSession).GetMethod("BuildPdfFileName", flags);
            Check((string)name.Invoke(null, new object[] { "P-A01-S", "Sheet" }) == "P-A01-S_Sheet.pdf", "affixed file name");
            Check(Equals(name.Invoke(null, new object[] { "A/B", "sheet" }), name.Invoke(null, new object[] { "A:B", "sheet" })), "collision uses sanitized names");
            var conflicts = typeof(BatchCommands).GetMethod("DescribePdfNameConflicts", BindingFlags.NonPublic | BindingFlags.Instance);
            var pdfName = typeof(TitleBlockModel).GetProperty("PdfFileName", BindingFlags.NonPublic | BindingFlags.Instance);
            var sheets = new List<TitleBlockModel>();
            foreach (string number in new[] { "A/B", "a:b" })
            {
                var conflict = new TitleBlockModel { DrawNum = number, DrawTitle = "sheet" };
                pdfName.SetValue(conflict, name.Invoke(null, new object[] { number, conflict.DrawTitle }));
                sheets.Add(conflict);
            }
            Check(conflicts.Invoke(new BatchCommands(), new object[] { sheets }) is string, "preflight rejects case-insensitive sanitized collisions");
            var file = Path.Combine(output, "all-frames.dwg");
            var sheet = TitleBlockExtractor.ScanExternalDwg(file).Single(item => item.PageSize == "A1");
            string original = sheet.DrawNum;
            var errors = new List<System.Exception>();
            var ui = new System.Threading.Thread(() =>
            {
                try
                {
                    var preflight = new PlotPreflightWindow(new List<string>(), "", new List<string>(), "", new List<string>());
                    var checkbox = (System.Windows.Controls.CheckBox)typeof(PlotPreflightWindow).GetField("_useNumberAffixes", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(preflight);
                    var fields = (System.Windows.Controls.WrapPanel)typeof(PlotPreflightWindow).GetField("_numberAffixes", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(preflight);
                    var inputs = fields.Children.OfType<System.Windows.Controls.TextBox>().ToArray();
                    var format = typeof(PlotPreflightWindow).GetMethod("FormatPdfDrawingNumber", BindingFlags.NonPublic | BindingFlags.Instance);
                    string Format(string number) => (string)format.Invoke(preflight, new object[] { number });
                    Check(checkbox.IsChecked == false && !fields.IsEnabled && Format(original) == original, "default is off");
                    checkbox.IsChecked = true;
                    inputs[0].Text = "P-";
                    Check(Format(original) == "P-" + original, "prefix only");
                    inputs[0].Text = "";
                    inputs[1].Text = "-S";
                    Check(Format(original) == original + "-S", "suffix only");
                    inputs[0].Text = "P-";
                    Check(Format(original) == "P-" + original + "-S" && Format(" ") == " ", "combined affixes and blank numbers");
                    checkbox.IsChecked = false;
                    Check(Format(original) == original, "disabling affixes restores filename format");
                    preflight.Close();
                    VerifyV16DirectoryAffixes(sheet);
                }
                catch (System.Exception ex) { errors.Add(ex); }
            });
            ui.SetApartmentState(System.Threading.ApartmentState.STA);
            ui.Start();
            ui.Join();
            if (errors.Count != 0) throw errors[0];

            Check(TitleBlockExtractor.ScanExternalDwg(file).Single(item => item.PageSize == "A1").DrawNum == original,
                "directory edits stay local before explicit writeback");
            var written = TitleBlockAttributeWriter.WriteBack(new[] { sheet });
            Check(written.UpdatedBlocks == 1 && TitleBlockExtractor.ScanExternalDwg(file).Single(item => item.PageSize == "A1").DrawNum == sheet.DrawNum,
                "directory explicitly writes the updated number");
        }

        private static void VerifyV16DirectoryAffixes(TitleBlockModel sheet)
        {
            string original = sheet.DrawNum;
            var other = new TitleBlockModel { DrawNum = "B02" };
            var blank = new TitleBlockModel { DrawNum = "" };
            var directory = new DirectoryEditorWindow(new List<TitleBlockModel> { sheet, other, blank }, "QA")
                { ShowActivated = false };
            directory.Show();
            try
            {
                var grid = SortControls<System.Windows.Controls.DataGrid>(directory).Single();
                var open = SortControls<System.Windows.Controls.Button>(directory)
                    .Single(button => Equals(button.Content, "批量添加图号前后缀"));
                grid.SelectedItem = sheet;

                void Add(bool all, string prefix, string suffix)
                {
                    System.Exception error = null;
                    var pending = directory.Dispatcher.BeginInvoke(new Action(() =>
                    {
                        var dialog = directory.OwnedWindows.Cast<System.Windows.Window>().Single();
                        try
                        {
                            var scope = SortControls<System.Windows.Controls.ComboBox>(dialog).Single();
                            Check(scope.SelectedIndex == 0, "preselect selected rows");
                            scope.SelectedIndex = all ? 1 : 0;
                            var textBoxes = SortControls<System.Windows.Controls.TextBox>(dialog).ToArray();
                            textBoxes[0].Text = prefix;
                            textBoxes[1].Text = suffix;
                            Click(SortControls<System.Windows.Controls.Button>(dialog)
                                .Single(button => Equals(button.Content, "添加")));
                        }
                        catch (System.Exception ex)
                        {
                            error = ex;
                            dialog.Close();
                        }
                    }));
                    Click(open);
                    if (pending.Abort()) throw new InvalidOperationException("directory affix dialog did not open");
                    if (error != null) throw error;
                }

                Check(sheet.DrawNum == original, "directory has no automatic affixes");
                Add(false, "P-", "");
                Check(sheet.DrawNum == "P-" + original && other.DrawNum == "B02", "prefix selected rows only");
                Add(true, "", "-S");
                Check(sheet.DrawNum == "P-" + original + "-S" && other.DrawNum == "B02-S" && blank.DrawNum == "",
                    "suffix all non-empty numbers");
            }
            finally { directory.Close(); }
        }

        private static void VerifyV16PlotMedia(string root, string library, string output)
        {
            var flags = BindingFlags.NonPublic | BindingFlags.Static;
            string printer = NativePlotEngine.GetAvailablePrinters().First(p => p.Equals("DWG To PDF.pc3", StringComparison.OrdinalIgnoreCase));
            string original = (string)typeof(PlotPaperSizeInjector).GetMethod("GetPlotConfigPath", flags).Invoke(null, new object[] { printer });
            string device = "XYD_V16_" + Guid.NewGuid().ToString("N") + ".pc3";
            string pc3 = Path.Combine(Path.GetDirectoryName(original), device);
            string pmp = Path.Combine(output, Path.GetFileNameWithoutExtension(device) + ".pmp");
            string backup = null;
            try
            {
                File.Copy(original, pc3);
                typeof(PlotPaperSizeInjector).GetMethod("WritePmpForTargetPrinter", flags).Invoke(null,
                    new object[] { Path.Combine(root, "PMPFiles", "XYD_PaperSizes.pmp"), pmp });
                object[] association = { pc3, pmp, null, null };
                Check((bool)typeof(PlotPaperSizeInjector).GetMethod("TryAssociatePc3WithPmp", flags).Invoke(null, association), "PC3 association " + association[3]);
                backup = (string)association[2];
                NativePlotEngine.RefreshPlotConfigurationList();
                var media = NativePlotEngine.GetMediaInfoList(device);
                var metrics = new List<string>();
                foreach (var pair in new Dictionary<string,Point2d>(V16Paper) { ["A0+0.75"] = new Point2d(2080,841) })
                {
                    string canonical = NativePlotEngine.TryMatchMedia(pair.Key, media);
                    Check(canonical != null, "paper " + pair.Key);
                    using (var settings = new PlotSettings(true))
                    {
                        PlotSettingsValidator.Current.SetPlotConfigurationName(settings, device, canonical);
                        var size = settings.PlotPaperSize;
                        var mm = settings.PlotPaperMargins;
                        metrics.Add(pair.Key + " " + size + " " + mm.MinPoint + " " + mm.MaxPoint + " " + canonical);
                        Check((size.IsEqualTo(pair.Value, new Tolerance(.01, .01)) || size.IsEqualTo(new Point2d(pair.Value.Y, pair.Value.X), new Tolerance(.01, .01))) &&
                            Math.Abs(mm.MinPoint.X - 1) < .02 && Math.Abs(mm.MinPoint.Y - 1) < .02 &&
                            Math.Abs(mm.MaxPoint.X - 1) < .02 && Math.Abs(mm.MaxPoint.Y - 1) < .02,
                            "media dimensions and margins: " + metrics.Last());
                    }
                }
                File.WriteAllLines(Path.Combine(output, "paper-metrics.txt"), metrics);
                VerifyV16Pdfs(library, output, device, media);
            }
            finally
            {
                Autodesk.AutoCAD.PlottingServices.PlotConfigManager.SetCurrentConfig(printer);
                if (File.Exists(pc3)) File.Delete(pc3);
                if (!string.IsNullOrEmpty(backup) && File.Exists(backup)) File.Delete(backup);
                NativePlotEngine.RefreshPlotConfigurationList();
            }
        }

        private static void VerifyV16Pdfs(string library, string output, string device, List<MediaInfo> media)
        {
            var doc = Application.DocumentManager.MdiActiveDocument;
            var db = doc.Database;
            var flags = BindingFlags.NonPublic | BindingFlags.Static;
            var frameType = typeof(BlockManager).Assembly.GetType("XYDSignTool.TitleFrameLibrary");
            var map = frameType.GetMethod("TryGetInsertion", flags);
            var set = frameType.GetMethod("SetPaper", flags);
            var import = typeof(BlockManager).GetMethod("ImportBlockDefinition", flags);
            var ids = new List<ObjectId>();
            foreach (string paper in new[] { "A4", "A1+0.5", "A3+0.25" })
            {
                object[] mapping = { "XYD-TITLEBLOCK_" + paper, null, null };
                Check((bool)map.Invoke(null, mapping), "plot frame mapping " + paper);
                string definition = (string)mapping[1];
                object[] args = { db, library, definition, DuplicateRecordCloning.Ignore, null };
                Check((bool)import.Invoke(null, args), "plot frame import " + paper + " " + args[4]);
                var id = CreateFrame(db, definition, new Dictionary<string, string> { ["DRAWTITLE"] = paper, ["DRAWNUM"] = "QA",
                    ["DRAWSCALE"] = "1:1" }, transformed: false, position: new Point3d(4000 * (1 + ids.Count), 0, 0));
                using (var tr = db.TransactionManager.StartTransaction())
                {
                    var block = (BlockReference)tr.GetObject(id, OpenMode.ForWrite);
                    set.Invoke(null, new object[] { block, definition, paper });
                    tr.Commit();
                }
                ids.Add(id);
            }
            var frames = TitleBlockExtractor.ScanDatabase(db, doc.Name).Where(frame => ids.Contains(frame.ObjId)).ToList();
            Check(frames.Count == ids.Count, "plot extracts dynamic frames");
            foreach (var frame in frames)
            {
                string pdf = Path.Combine(output, "dynamic_" + frame.PageSize + ".pdf");
                Check(NativePlotEngine.PlotToPdf(db, frame, pdf, device, NativePlotEngine.TryMatchMedia(frame.PageSize, media), "monochrome.ctb") &&
                    File.Exists(pdf) && new FileInfo(pdf).Length > 1000, "PDF created " + frame.PageSize);
            }
        }
    }
}
