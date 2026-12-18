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
        private static string Root { get { return Environment.GetEnvironmentVariable("XYD_V13_TEST_ROOT"); } }
        [CommandMethod("XYD_V13_INSPECT")]
        public void Inspect()
        {
            var lines = new List<string>();
            using (var db = new Database(false, true))
            {
                db.ReadDwgFile(Path.Combine(Root, "Blocks", "XYD_TitleBlocks.dwg"), FileShare.Read, true, "");
                using (var tr = db.TransactionManager.StartTransaction())
                {
                    foreach (ObjectId id in (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead))
                    {
                        var btr = (BlockTableRecord)tr.GetObject(id, OpenMode.ForRead); if (btr.IsLayout || btr.IsAnonymous) continue;
                        bool first = true; Extents3d bounds = new Extents3d(); var attrs = new List<string>();
                        foreach (ObjectId child in btr)
                        {
                            var e = tr.GetObject(child, OpenMode.ForRead) as Entity;
                            var a = e as AttributeDefinition;
                            if (a != null) { attrs.Add(a.Tag + "=" + a.TextString); continue; }
                            if (e is DBText || e is MText || e == null) continue;
                            var ext = e.GeometricExtents; if (first) { bounds = ext; first = false; } else bounds.AddExtents(ext);
                        }
                        lines.Add(btr.Name + "|" + bounds.MinPoint + "|" + bounds.MaxPoint + "|" + string.Join(";", attrs));
                    }
                    lines.Add("INSUNITS=" + db.Insunits);
                }
            }
            File.WriteAllLines(Path.Combine(Root, "artifacts", "v13-tests", "frames.txt"), lines);
        }
        private static void Check(bool condition, string name) { if (!condition) throw new InvalidOperationException(name); }

        [CommandMethod("XYD_V13_INSERT_SIGN")]
        public void InsertSign()
        {
            var ed = Application.DocumentManager.MdiActiveDocument.Editor;
            var state = ed.GetString("\nFixture state A/D/E/F/G: ");
            if (state.Status != PromptStatus.OK || state.StringResult.Length != 1 || "ADEFG".IndexOf(state.StringResult[0]) < 0) return;
            typeof(BlockManager).GetMethod("InsertSignFromLibrary", BindingFlags.NonPublic | BindingFlags.Static)
                .Invoke(null, new object[] { state.StringResult + "型" });
        }

        [CommandMethod("XYD_V13_VERIFY_SIGNS")]
        public void VerifyInsertedSigns()
        {
            string file = Path.Combine(Root, "artifacts", "v13-tests", "results.txt");
            try
            {
                var items = SignExtractor.ExtractFromDatabase(Application.DocumentManager.MdiActiveDocument.Database);
                Check(items.Count == 6 && items.Select(i => i.ObjId).Distinct().Count() == 5 &&
                      items.Select(i => i.SourceRecord.SignState).Distinct().Count() == 5 &&
                      items.All(i => i.BlockName == "XYD-SIGNBLOCK_DYNAMIC_1TO1" && i.IsCount == "是"), "five insertion entries initialize state and attributes");
                var db = Application.DocumentManager.MdiActiveDocument.Database;
                using (var tr = db.TransactionManager.StartTransaction())
                    foreach (ObjectId id in items.Select(i => i.ObjId).Distinct())
                    {
                        var block = (BlockReference)tr.GetObject(id, OpenMode.ForRead);
                        var scale = block.ScaleFactors;
                        Check(scale.X == 300 && scale.Y == 300 && scale.Z == 300, "default XYZ scale is 300");
                    }
                File.AppendAllText(file, "PASS native five sign insertion entries share one definition\n");
            }
            catch (System.Exception ex) { File.AppendAllText(file, "FAIL " + ex + "\n"); }
        }

        [CommandMethod("XYD_V13_TEST")]
        public void Run()
        {
            var output = new List<string>();
            try
            {
                TestLines(); output.Add("PASS geometry: three groups / isolated / branches / loops / tolerance diameter / plane and 3D");
                TestMapping(); output.Add("PASS mapping: empty title / layout / source conflict / backups / summarization / selected exports");
                TestSources(); output.Add("PASS sources: multi-block same column / model and layout / constants / same filename different directories / readonly / unsaved document memory write");
                TestStandard(); output.Add("PASS standard signs: quantity inference / count filtering / cost arithmetic / successive size edits / shared bilingual conflict / full JSON roundtrip");
                TestSignOrder(Path.Combine(Root, "artifacts", "v13-tests")); output.Add("PASS standard sign order: common order / regional override / edited output / area subtotals");
                TestManualRowMoves(Path.Combine(Root, "artifacts", "v13-tests")); output.Add("PASS manual sign row movements, export and count writeback");
                TestDynamicSigns(); output.Add("PASS dynamic signs: five states / independent stretch and properties / mixed legacy / guarded edit / DWG roundtrip");
                TestSignatures(); output.Add("PASS signatures: 100 people -> 8 definitions / multi-position / name visibility / repeat / replacement / nested privacy");
                TestResources(); output.Add("PASS resources: canonical aliases for all title blocks / full paper tokens / CAD tables");
                TestPrint(); output.Add("PASS printing: native PMP association / all new paper sizes / model and layout PDFs / rotated UCS restoration");
                TestWindows(); output.Add("PASS WPF constructors, column bindings and rendered screens");
            }
            catch (System.Exception ex) { output.Add("FAIL " + ex); }
            File.WriteAllLines(Path.Combine(Root, "artifacts", "v13-tests", "results.txt"), output);
            Application.DocumentManager.MdiActiveDocument.Editor.WriteMessage("\n" + string.Join("\n", output));
        }
        private static LineSegmentInput Segment(double x1, double y1, double x2, double y2, string properties = "0", double z1 = 0, double z2 = 0)
        { return new LineSegmentInput { Start = new Point3d(x1, y1, z1), End = new Point3d(x2, y2, z2), Properties = properties }; }
        private static void TestLines()
        {
            var segments = new List<LineSegmentInput>();
            foreach (int count in new[] { 3, 4, 3 }) { double y = segments.Count * 10; for (int i = 0; i < count; i++) segments.Add(Segment(i, y, i + 1, y)); }
            Check(LineToPolylineService.Build(segments, .01).Count == 3, "three disconnected chains");
            Check(LineToPolylineService.Build(new[] { Segment(0, 0, 1, 0), Segment(3, 0, 4, 0) }, 0).Count == 2, "isolated");
            Check(LineToPolylineService.Build(new[] { Segment(0, 0, 1, 0), Segment(1, 0, 2, 0, "other") }, 0).Count == 2, "properties");
            Check(LineToPolylineService.Build(new[] { Segment(0, 0, 1, 0), Segment(1, 0, 2, 0), Segment(1, 0, 1, 1) }, 0).Count == 3, "branch");
            var gap = LineToPolylineService.Build(new[] { Segment(0, 0, 1, 0), Segment(1.01, 0, 2, 0) }, .011).Single();
            Check(gap.Points.Count == 4 && gap.Points[1].X == 1 && gap.Points[2].X == 1.01, "preserved gap endpoints");
            var cycle = LineToPolylineService.Build(new[] { Segment(0, 0, 1, 0), Segment(1, 0, 1, 1), Segment(1, 1, 0, 0) }, 0).Single(); Check(cycle.Closed, "closed");
            var elevated = LineToPolylineService.Build(new[] { Segment(0, 0, 1, 0, "0", 7, 7) }, 0).Single();
            using (var entity = LineToPolylineService.Create(elevated)) Check(entity is Polyline && Math.Abs(((Polyline)entity).GetPoint3dAt(0).Z - 7) < 1e-8, "elevation");
            var nonplane = LineToPolylineService.Build(new[] { Segment(0, 0, 1, 0), Segment(1, 0, 1, 1), Segment(1, 1, 0, 1, "0", 0, 1) }, 0).Single();
            using (var entity = LineToPolylineService.Create(nonplane)) Check(entity is Polyline3d, "3D");
            // Nearby endpoints may not chain through a cluster wider than the tolerance.
            var transitive = LineToPolylineService.Build(new[] { Segment(-2, 0, 0, 0), Segment(.009, 0, 2, 0), Segment(.018, 0, 4, 0) }, .01);
            foreach (var p in transitive) for (int i = 1; i < p.Points.Count; i++)
                if (p.Points[i - 1].X >= 0 && p.Points[i].X < .02) Check(p.Points[i - 1].DistanceTo(p.Points[i]) <= .01, "cluster diameter");
        }
        private static ObjectId CreateFrame(Database db, string name, Dictionary<string, string> attrs, ObjectId space = default(ObjectId), bool transformed = true, Point3d? position = null)
        {
            using (var tr = db.TransactionManager.StartTransaction())
            {
                var bt = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForWrite); ObjectId def;
                if (bt.Has(name)) def = bt[name];
                else
                {
                    var btr = new BlockTableRecord { Name = name }; def = bt.Add(btr); tr.AddNewlyCreatedDBObject(btr, true);
                    foreach (var pair in attrs) { var a = new AttributeDefinition(Point3d.Origin, pair.Value, pair.Key, pair.Key, db.Textstyle); a.Height = 2; btr.AppendEntity(a); tr.AddNewlyCreatedDBObject(a, true); }
                }
                if (space.IsNull) space = bt[BlockTableRecord.ModelSpace]; var target = (BlockTableRecord)tr.GetObject(space, OpenMode.ForWrite);
                var block = new BlockReference(position ?? (transformed ? new Point3d(30, 20, 0) : Point3d.Origin), def) { Rotation = transformed ? .3 : 0, ScaleFactors = new Scale3d(transformed ? 2 : 1) }; target.AppendEntity(block); tr.AddNewlyCreatedDBObject(block, true);
                foreach (ObjectId id in (BlockTableRecord)tr.GetObject(def, OpenMode.ForRead))
                {
                    var a = tr.GetObject(id, OpenMode.ForRead) as AttributeDefinition; if (a == null || a.Constant) continue;
                    var r = new AttributeReference(); r.SetAttributeFromBlock(a, block.BlockTransform); r.TextString = attrs.ContainsKey(a.Tag) ? attrs[a.Tag] : a.TextString; block.AttributeCollection.AppendAttribute(r); tr.AddNewlyCreatedDBObject(r, true);
                }
                tr.Commit(); return block.ObjectId;
            }
        }
        private static void TestMapping()
        {
            string file = Path.Combine(Root, "artifacts", "v13-tests", "mapping.dwg");
            using (var db = new Database(true, true)) { CreateFrame(db, "TEST_FRAME", new Dictionary<string, string> { { "NAME", "" }, { "QTY", "2" } }); db.SaveAs(file, DwgVersion.AC1027); }
            var p = new AttributeMappingProfile { Columns = new List<MappingColumn> { new MappingColumn { Id = "name", Name = "名称", Group = true }, new MappingColumn { Id = "qty", Name = "数量" } }, QuantityColumnId = "qty" };
            p.Rules.Add(new MappingRule { BlockName = "TEST_FRAME", Fields = new List<MappingField> { new MappingField { Tag = "NAME", ColumnId = "name" }, new MappingField { Tag = "QTY", ColumnId = "qty" } } });
            List<AttributeRecord> rows;
            using (var db = new Database(false, true)) { db.ReadDwgFile(file, FileShare.Read, true, ""); rows = AttributeMappingService.Scan(db, file, p, "全部"); foreach (var r in rows) { r.OpenDatabase = null; r.ObjectId = ObjectId.Null; } }
            Check(rows.Count == 1, "empty title frame scan"); rows[0].Cells["name"].Value = "edited";
            var write = AttributeMappingWriter.Write(rows, p, false); Check(write.Updated == 1 && write.Backups == 1, "external writeback");
            using (var db = new Database(false, true)) { db.ReadDwgFile(file, FileShare.Read, true, ""); Check(db.OriginalFileVersion == DwgVersion.AC1027, "DWG version"); Check(AttributeMappingService.Scan(db, file, p, "全部")[0].Value("name") == "edited", "saved value"); }
            var summary = AttributeMappingService.Summarize(new[] { rows[0], rows[0] }, p); Check(summary[0].Value("qty") == "4", "quantity sum");
            try
            {
                MappingProfileStore.Save(p);
                var loaded = MappingProfileStore.LoadAll(false).Single(v => v.Id == p.Id);
                Check(loaded.Columns[0].Id == "name" && loaded.Columns[0].Group && loaded.QuantityColumnId == "qty", "template roundtrip");
                loaded.Columns[0].Name = "更改名称"; MappingProfileStore.Save(loaded);
                Check(MappingProfileStore.LoadAll(false).Single(v => v.Id == p.Id).Rules[0].Fields[0].ColumnId == "name", "stable mapping id after rename");
            }
            finally { MappingProfileStore.Delete(p); }
            AttributeReportExporter.Excel(file + ".xls", rows, new List<MappingColumn> { p.Columns[1] }, false, false);
            Check(!File.ReadAllText(file + ".xls").Contains("名称") && File.ReadAllText(file + ".xls").Contains("数量"), "selected columns");
            rows[0].Cells["name"].Value = "later"; rows[0].OriginalAttributes["NAME"] = "stale";
            Check(AttributeMappingWriter.Write(rows, p, false).Updated == 0, "stale original rejected");
        }
        private static void TestSources()
        {
            var p = new AttributeMappingProfile { Columns = new List<MappingColumn> { new MappingColumn { Id = "person", Name = "设计人", Group = true }, new MappingColumn { Id = "constant", Name = "常量" } } };
            p.Rules.Add(new MappingRule { BlockName = "SOURCE_A", Fields = new List<MappingField> { new MappingField { Tag = "DESIGNER", ColumnId = "person" }, new MappingField { Tag = "CONST", ColumnId = "constant", ReadOnly = true } } });
            p.Rules.Add(new MappingRule { BlockName = "SOURCE_B", Fields = new List<MappingField> { new MappingField { Tag = "AUTHOR", ColumnId = "person" } } });
            var rows = new List<AttributeRecord>();
            foreach (string folder in new[] { "one", "two" })
            {
                string dir = Path.Combine(Root, "artifacts", "v13-tests", folder); Directory.CreateDirectory(dir); string file = Path.Combine(dir, "same.dwg");
                using (var db = new Database(true, true))
                {
                    var frame = CreateFrame(db, "SOURCE_A", new Dictionary<string, string> { { "DESIGNER", "张三" } });
                    ObjectId paper = ObjectId.Null;
                    using (var tr = db.TransactionManager.StartTransaction())
                    {
                        var br = (BlockReference)tr.GetObject(frame, OpenMode.ForRead); var btr = (BlockTableRecord)tr.GetObject(br.BlockTableRecord, OpenMode.ForWrite);
                        var constant = new AttributeDefinition(Point3d.Origin, "固定", "CONST", "常量说明", db.Textstyle) { Constant = true, Height = 2 }; btr.AppendEntity(constant); tr.AddNewlyCreatedDBObject(constant, true);
                        foreach (DBDictionaryEntry entry in (DBDictionary)tr.GetObject(db.LayoutDictionaryId, OpenMode.ForRead)) { var layout = (Layout)tr.GetObject(entry.Value, OpenMode.ForRead); if (!layout.ModelType) { paper = layout.BlockTableRecordId; break; } }
                        tr.Commit();
                    }
                    CreateFrame(db, "SOURCE_B", new Dictionary<string, string> { { "AUTHOR", "张三" } }, paper);
                    Check(AttributeMappingService.Scan(db, file, p, "模型").Count == 1 && AttributeMappingService.Scan(db, file, p, "布局").Count == 1, "space selection");
                    var sample = AttributeMappingService.Samples(db, new[] { frame }); Check(sample.Any(s => s.Tag == "CONST" && s.ReadOnly && s.Example == "固定"), "constant attribute sample");
                    db.SaveAs(file, DwgVersion.AC1027); var source = AttributeMappingService.Scan(db, file, p, "全部");
                    Check(source[0].Cells["constant"].ReadOnly && source[0].Value("constant") == "固定", "constant readonly display");
                    foreach (var r in source) { r.OpenDatabase = null; r.ObjectId = ObjectId.Null; r.Cells["person"].Value = folder == "one" ? "李四" : "王五"; } rows.AddRange(source);
                }
            }
            var written = AttributeMappingWriter.Write(rows, p, false); Check(written.Updated == 4 && written.Backups == 2, "same name separated by full path");
            Check(!AttributeMappingService.SamePath(rows[0].FilePath, rows[2].FilePath) && AttributeMappingService.SamePath(rows[0].FilePath, rows[0].FilePath.ToUpperInvariant()), "normalized source comparison");
            Check(AttributeMappingService.Summarize(rows.Take(2), p).Single().Value("__COUNT") == "2", "group instance count without quantity");
            string readonlyFile = rows[0].FilePath; var previous = File.GetAttributes(readonlyFile);
            try { File.SetAttributes(readonlyFile, previous | FileAttributes.ReadOnly); rows[0].Cells["person"].Value = "不能保存"; var blocked = AttributeMappingWriter.Write(rows.Take(1), p, false); Check(blocked.Updated == 0 && blocked.Details.Any(d => d.Contains("只读")), "readonly external file reported"); }
            finally { File.SetAttributes(readonlyFile, previous); }
            var doc = Application.DocumentManager.MdiActiveDocument;
            var id = CreateFrame(doc.Database, "SOURCE_A", new Dictionary<string, string> { { "DESIGNER", "内存旧值" } });
            try
            {
                var current = AttributeMappingService.Scan(doc.Database, doc.Name, p, "模型").Single(r => r.ObjectId == id); current.Cells["person"].Value = "内存新值";
                var result = AttributeMappingWriter.Write(new[] { current }, p, false); Check(result.Updated == 1 && result.Backups == 0 && result.Details.Any(d => d.Contains("等待保存")), "unsaved open document only memory updated");
                Check(AttributeMappingService.Scan(doc.Database, doc.Name, p, "模型").Single(r => r.ObjectId == id).Value("person") == "内存新值", "open document actual value");
            }
            finally { using (var tr = doc.Database.TransactionManager.StartTransaction()) { tr.GetObject(id, OpenMode.ForWrite).Erase(); tr.Commit(); } }
        }
        private static void TestStandard()
        {
            string file = Path.Combine(Root, "artifacts", "v13-tests", "standard.dwg");
            var attrs = new Dictionary<string, string> { { "--XYDAREA", "区域一" }, { "--XYDNAME", "名称" }, { "--XYDISCOUNT", "是" }, { "XYD-NUMBER", "A01~03" }, { "XYD-TYPE", "贴装" }, { "XYD-SIZE", "100*200*3" }, { "XYD-QTY", "" }, { "XYD-TECH", "测试工艺" }, { "XYD-WEIGHT", "1" }, { "XYD-POWER", "0" }, { "XYD-REMARKS", "备注" }, { "XYD-CNSIZE", "10*20*1" }, { "XYD-ENSIZE", "30*40*2" }, { "XYD-CNQTY", "2" }, { "XYD-ENQTY", "1" } };
            using (var db = new Database(true, true)) { CreateFrame(db, "XYD-SIGNBLOCK_A", attrs); CreateFrame(db, "XYD-SIGNBLOCK_D", attrs); var excluded = new Dictionary<string, string>(attrs); excluded["--XYDISCOUNT"] = "否"; CreateFrame(db, "XYD-SIGNBLOCK_B", excluded); db.SaveAs(file, DwgVersion.AC1027); }
            Func<List<AttributeRecord>> read = () => { using (var db = new Database(false, true)) { db.ReadDwgFile(file, FileShare.Read, true, ""); var items = SignExtractor.ExtractFromDatabase(db); foreach (var i in items) { i.SourceRecord.OpenDatabase = null; i.SourceRecord.ObjectId = ObjectId.Null; i.SourceRecord.FilePath = file; } return StandardSignAdapter.Rows(items); } };
            var rows = read(); Check(rows.Count == 3 && rows[0].Value("Qty") == "3", "quantity range and excluded filtering");
            rows[0].Sign.BasePrice = 100; rows[0].Cells["BasePrice"].Value = "100"; rows[0].Cells["Width"].Value = "101.5"; StandardSignAdapter.RefreshCalculated(rows[0]);
            Check(Math.Abs(rows[0].Sign.TotalPrice - 6.09) < 1e-8, "cost area formula");
            var profile = StandardSignAdapter.Profile(true); Check(AttributeMappingWriter.Write(rows, profile, false).Updated == 1, "computed cost columns do not block write");
            Check(rows[0].OriginalAttributes["XYD-SIZE"] == "101.5*200*3", "composed size snapshot");
            rows[0].Cells["Height"].Value = "250"; Check(AttributeMappingWriter.Write(rows, profile, false).Updated == 1, "second edit with refreshed original");
            rows[1].Cells["Name"].Value = "新名中文"; rows[2].Cells["Name"].Value = "冲突英文"; rows[0].Cells["Width"].Value = "111";
            Check(AttributeMappingWriter.Write(rows, profile, false).Updated == 0 && read()[0].Value("Width") == "101.5", "shared conflict rolls entire file back");
            var itemsForJson = read().Select(r => r.Sign).ToList(); itemsForJson[0].Remarks = "引号\" / 反斜线\\ / 换行\n下一行";
            string json = file + ".json"; AttributeReportExporter.FullJson(json, itemsForJson); var imported = SignExtractor.ReadJson(json);
            Check(imported.Count == 3 && imported[0].Remarks == itemsForJson[0].Remarks && imported[0].Width == 101.5 && imported[1].Mode == "CN", "complete JSON escaped data roundtrip");
            var all = StandardSignAdapter.Rows(imported); Check(all.All(r => r.Imported), "imported JSON cannot write to DWG");
            all[0].Cells["Area"].Value = "新增区域"; StandardSignAdapter.RefreshCalculated(all[0]);
            var reordered = StandardSignAdapter.SortRows(all, new[] { "区域一" }); Check(reordered.Last().Area == "新增区域" && reordered.Last().Category != reordered.First().Category, "edited areas regroup exports and subtotals");
        }
        [CommandMethod("XYD_SIGN_ORDER_TEST")]
        public void VerifySignOrder()
        {
            string output = Path.Combine(Root, "artifacts", "v13-tests");
            try
            {
                TestSignOrder(output);
                TestManualRowMoves(output);
                File.WriteAllText(Path.Combine(output, "sign-order-results.txt"),
                    "PASS: region and global moves, regional override and reset, cancel, stable preview, edits, count filter, CAD, Excel, cost subtotals, both JSON formats, manual blocks, filtering, reset and count writeback");
            }
            catch (System.Exception ex)
            {
                File.WriteAllText(Path.Combine(output, "sign-order-results.txt"), "FAIL " + ex);
            }
        }

        private static void TestSignOrder(string output)
        {
            TestDefaultInstallationOrder();
            var signs = new List<SignItem>
            {
                SortFixture("站房", "嵌入", "A01", "RoomWall"),
                SortFixture("站台", "落地", "B04", "PlatformFloor"),
                SortFixture("站台", "嵌入", "B02", "PlatformWall"),
                SortFixture("站房", "落地", "A04", "RoomFloor4"),
                SortFixture("站房", " 落地 ", "a02", "RoomFloor2First", "XYD-SIGNBLOCK_D"),
                SortFixture("站房", "落地", "A02", "RoomFloor2Second"),
                SortFixture("站台", "", "B01", "PlatformBlank"),
                SortFixture("站房", null, "A00", "RoomBlank"),
                SortFixture("站台", "嵌入", "B09", "PlatformWall9"),
                SortFixture("站台", "嵌入", "B03", "PlatformExcluded")
            };
            signs.Last().IsCount = "否";

            const BindingFlags internalInstance = BindingFlags.Instance | BindingFlags.NonPublic;
            var ctor = typeof(AreaSorterWindow).GetConstructor(internalInstance, null, new[] { typeof(List<SignItem>) }, null);
            var cancelled = (AreaSorterWindow)ctor.Invoke(new object[] { signs });
            var cancelledControls = (System.Windows.DependencyObject)cancelled.Content;
            var cancelledArea = SortControls<System.Windows.Controls.ListBox>(cancelledControls).Single(list => list.Name == "AreaOrderList");
            MoveSortEntry(cancelledArea, 1, "▲ 上移");
            Click(SortControls<System.Windows.Controls.Button>(cancelledControls).Single(b => Equals(b.Content, "取消")));
            Check(!cancelled.IsConfirmed && signs.All(sign => sign.CategoryId == -1), "cancel leaves source untouched");

            var sorter = (AreaSorterWindow)ctor.Invoke(new object[] { signs });
            var controls = (System.Windows.DependencyObject)sorter.Content;
            var area = SortControls<System.Windows.Controls.ListBox>(controls).Single(list => list.Name == "AreaOrderList");
            var global = SortControls<System.Windows.Controls.ListBox>(controls).Single(list => list.Name == "GlobalInstallOrderList");
            var local = SortControls<System.Windows.Controls.ListBox>(controls).Single(list => list.Name == "RegionalInstallOrderList");
            var tabs = SortControls<System.Windows.Controls.TabControl>(controls).Single();
            Check(area.Items.Cast<string>().SequenceEqual(new[] { "站房", "站台" }), "default region heuristic");
            Check(global.Items.Cast<string>().SequenceEqual(new[] { "嵌入", "落地", "" }), "default install order and one blank");
            Check(!SortControls<System.Windows.Controls.Button>(System.Windows.LogicalTreeHelper.GetParent(area)).Single(b => Equals(b.Content, "▲ 上移")).IsEnabled, "cannot move above first entry");
            MoveSortEntry(area, 1, "▲ 上移");
            MoveSortEntry(area, 0, "▼ 下移");
            MoveSortEntry(area, 1, "▲ 上移");
            MoveSortEntry(global, 1, "▲ 上移");
            tabs.SelectedIndex = 1;
            Check(local.Items.Cast<string>().SequenceEqual(new[] { "落地", "嵌入", "" }), "selected region inherits global changes");
            MoveSortEntry(local, 1, "▲ 上移");
            tabs.SelectedIndex = 0;
            MoveSortEntry(global, 2, "▲ 上移");
            tabs.SelectedIndex = 1;
            Check(local.Items.Cast<string>().SequenceEqual(new[] { "嵌入", "落地", "" }), "regional override survives global changes");
            area.SelectedIndex = 1;
            Check(local.Items.Cast<string>().SequenceEqual(new[] { "落地", "", "嵌入" }), "other region still uses global order");
            area.SelectedIndex = 0;
            Click(SortControls<System.Windows.Controls.Button>(controls).Single(b => Equals(b.Content, "恢复通用顺序")));
            Check(local.Items.Cast<string>().SequenceEqual(new[] { "落地", "", "嵌入" }), "reset restores current global order");
            MoveSortEntry(local, 2, "▲ 上移");
            MoveSortEntry(local, 1, "▲ 上移");
            MoveSortEntry(local, 1, "▼ 下移");
            MoveSortEntry(local, 2, "▲ 上移");
            RenderWindow(sorter, "sign-order-dialog.png");
            Click(SortControls<System.Windows.Controls.Button>(controls).Single(b => Equals(b.Content, "确定")));
            Check(sorter.IsConfirmed, "confirm records the choices");

            object order = typeof(AreaSorterWindow).GetMethod("CreateOrder", internalInstance).Invoke(sorter, new object[] { signs });
            var sorted = (List<SignItem>)order.GetType().GetMethod("SortSigns", internalInstance).Invoke(order, new object[] { signs });
            string[] preview = { "PlatformWall", "PlatformExcluded", "PlatformWall9", "PlatformFloor", "PlatformBlank",
                "RoomFloor2First", "RoomFloor2Second", "RoomFloor4", "RoomBlank", "RoomWall" };
            Check(sorted.Select(sign => sign.Name).SequenceEqual(preview), "area, installation, number and stable ties");
            Check(sorted.Select(sign => sign.CategoryId).Distinct().SequenceEqual(new[] { 0, 1 }), "category identifies only the area");

            var completeJson = Path.Combine(output, "sign-order-full.json");
            AttributeReportExporter.FullJson(completeJson, sorted.Where(sign => sign.IsCount == "是"));
            Check(SignExtractor.ReadJson(completeJson).Select(sign => sign.Name).SequenceEqual(preview.Where(name => name != "PlatformExcluded")),
                "complete JSON preserves order");

            var profile = StandardSignAdapter.Profile(true);
            var rows = StandardSignAdapter.Rows(sorted);
            var center = (AttributeCenterWindow)typeof(AttributeCenterWindow).GetConstructor(internalInstance, null,
                new[] { typeof(AttributeMappingProfile), typeof(List<AttributeRecord>), typeof(bool), typeof(bool), order.GetType() }, null)
                .Invoke(new[] { (object)profile, rows, true, true, order });
            var outputRows = typeof(AttributeCenterWindow).GetMethod("OutputRows", internalInstance);
            var unchanged = (List<AttributeRecord>)outputRows.Invoke(center, null);
            Check(unchanged.Select(row => row.Value("Name")).SequenceEqual(preview.Where(name => name != "PlatformExcluded")),
                "unmodified output matches the preview and excludes uncounted signs");
            rows.Single(row => row.Value("Name") == "PlatformWall9").Cells["No"].Value = "B00";
            rows.Single(row => row.Value("Name") == "RoomFloor4").Cells["No"].Value = "A02";
            rows.Single(row => row.Value("Name") == "PlatformFloor").Cells["InstallType"].Value = "新方式";
            rows.Single(row => row.Value("Name") == "RoomWall").Cells["Area"].Value = "新区";
            var exported = (List<AttributeRecord>)outputRows.Invoke(center, null);
            center.Close();

            string[] expected = { "PlatformWall9", "PlatformWall", "PlatformBlank", "PlatformFloor",
                "RoomFloor4", "RoomFloor2First", "RoomFloor2Second", "RoomBlank", "RoomWall" };
            Check(exported.Select(row => row.Value("Name")).SequenceEqual(expected), "output recalculates edited area, type and number");
            var columns = new[] { "Name", "No", "InstallType", "Qty", "TotalPrice" }
                .Select(id => profile.Columns.Single(column => column.Id == id)).ToList();
            foreach (bool cost in new[] { false, true })
            {
                string excel = Path.Combine(output, cost ? "sign-order-cost.xls" : "sign-order-list.xls");
                AttributeReportExporter.Excel(excel, exported, columns, cost, true);
                string html = File.ReadAllText(excel);
                CheckOrderedText(html, expected.Select(name => "<td>" + name + "</td>"));
                if (cost)
                    Check(System.Text.RegularExpressions.Regex.Matches(html, "<td>小计</td><td></td><td></td><td>4</td><td>80</td>").Count == 2 &&
                        html.Contains("<td>小计</td><td></td><td></td><td>1</td><td>20</td>") &&
                        html.Contains("<td>总计</td><td></td><td></td><td>9</td><td>180</td>"), "one correct subtotal per area");
            }
            string json = Path.Combine(output, "sign-order-list.json");
            AttributeReportExporter.Json(json, exported, columns);
            CheckOrderedText(File.ReadAllText(json), expected.Select(name => "\"" + name + "\""));

            var db = Application.DocumentManager.MdiActiveDocument.Database;
            AttributeReportExporter.Cad(db, Point3d.Origin, exported, columns, "排序验证", true);
            using (var tr = db.TransactionManager.StartTransaction())
            {
                var space = (BlockTableRecord)tr.GetObject(db.CurrentSpaceId, OpenMode.ForRead);
                var table = space.Cast<ObjectId>().Select(id => tr.GetObject(id, OpenMode.ForRead)).OfType<Table>().Last();
                string[] cadRows = { "站台数量清单", "PlatformWall9", "PlatformWall", "PlatformBlank", "PlatformFloor",
                    "站房数量清单", "RoomFloor4", "RoomFloor2First", "RoomFloor2Second", "RoomBlank", "新区数量清单", "RoomWall" };
                Check(Enumerable.Range(2, table.Rows.Count - 2).Select(i => table.Cells[i, 0].TextString).SequenceEqual(cadRows),
                    "CAD table has ordered detail rows and one header per area");
            }
        }

        private static void TestDefaultInstallationOrder()
        {
            var specified = ("吊挂/吊挂式/悬挂/动静结合/动静结合式/双面动静结合/单面动静结合/" +
                "嵌入/嵌入式/镶嵌/镶嵌式/落地式/落地/贴附式/贴附/粘贴/粘贴式/贴膜/丝印式").Split('/');
            var options = new[] { null, "自定义Z", " ", "自定义A", " 吊挂 ", "自定义Z " }
                .Concat(specified.Reverse()).ToList();
            var sortOrder = typeof(SignItem).Assembly.GetType("XYDSignTool.SignSortOrder");
            var defaults = sortOrder.GetMethod("DefaultInstallTypes", BindingFlags.NonPublic | BindingFlags.Static);
            var sortedOptions = (IEnumerable<string>)defaults.Invoke(null, new object[] { options });
            Check(sortedOptions.SequenceEqual(specified.Concat(new[] { "自定义Z", "自定义A", "" })),
                "all preferred labels, trim and deduplicate, unlisted first appearance, empty last");

            var signs = new[]
            {
                SortFixture("站房", "贴附", "001", "attached"),
                SortFixture("站台", " 吊挂 ", "099", "second area"),
                SortFixture("站房", null, "001", "blank"),
                SortFixture("站房", "吊挂式", "001", "suspended style"),
                SortFixture("站房", "吊挂", "015", "suspended 15"),
                SortFixture("站房", " 吊挂 ", "003", "suspended 03"),
                SortFixture("站房", "落地", "001", "floor"),
                SortFixture("站房", "自定义Z", "009", "unlisted first"),
                SortFixture("站房", "自定义A", "001", "unlisted second")
            };
            var rows = StandardSignAdapter.SortRows(StandardSignAdapter.Rows(signs), new[] { "站房", "站台" });
            Check(rows.Select(row => row.Value("Name")).SequenceEqual(new[]
            {
                "suspended 03", "suspended 15", "suspended style", "floor", "attached", "unlisted first", "unlisted second", "blank", "second area"
            }), "area, label and number decide row order with missing labels omitted");
            Check(rows[0].Value("InstallType") == " 吊挂 ", "sorting preserves source label");
        }

        private static List<SignItem> RowMoveFixtures()
        {
            var signs = new List<SignItem>
            {
                SortFixture("站房", "嵌入", "A01", "Row01"),
                SortFixture("站房", "嵌入", "A02", "Hidden02"),
                SortFixture("站房", "嵌入", "A03", "Row03"),
                SortFixture("站房", "嵌入", "A04", "Hidden04"),
                SortFixture("站房", "落地", "A05", "Row05"),
                SortFixture("站房", "落地", "A06", "Row06"),
                SortFixture("站台", "嵌入", "B01", "Row07"),
                SortFixture("站台", "嵌入", "B02", "Row08"),
                SortFixture("站房", "落地", "A09", "Excluded09")
            };
            signs.Last().IsCount = "否";
            return signs;
        }

        [CommandMethod("XYD_SIGN_ROWS_DESKTOP_TEST")]
        public void OpenDesktopRowMoveFixture()
        {
            var profile = StandardSignAdapter.Profile(false);
            profile.Columns.Single(column => column.Id == "Area").Visible = true;
            var rows = StandardSignAdapter.Rows(RowMoveFixtures());
            var window = new AttributeCenterWindow(profile, rows, true);
            window.Title = "标识清单中心 · 调行测试";
            if (Environment.GetEnvironmentVariable("XYD_DESKTOP_ROW_BLOCK") == "1")
            {
                var grid = SortControls<System.Windows.Controls.DataGrid>((System.Windows.DependencyObject)window.Content).Single();
                window.Loaded += (sender, args) =>
                {
                    grid.SelectedItems.Add(rows[0]);
                    grid.SelectedItems.Add(rows[1]);
                };
            }
            Application.ShowModalWindow(window);
        }

        private static void TestManualRowMoves(string output)
        {
            var signs = RowMoveFixtures();
            var profile = StandardSignAdapter.Profile(true);
            var rows = StandardSignAdapter.Rows(signs);
            var center = new AttributeCenterWindow(profile, rows, true, true);
            var root = (System.Windows.DependencyObject)center.Content;
            var grid = SortControls<System.Windows.Controls.DataGrid>(root).Single();
            var toggle = SortControls<System.Windows.Controls.CheckBox>(root).Single(box => Equals(box.Content, "显示不计数标识"));
            var outputRows = typeof(AttributeCenterWindow).GetMethod("OutputRows", BindingFlags.NonPublic | BindingFlags.Instance);
            Action<string> command = label => Click(SortControls<System.Windows.Controls.Button>(root).Single(button => Equals(button.Content, label)));
            Action<AttributeRecord[]> select = selected =>
            {
                grid.SelectedItems.Clear();
                foreach (var row in selected) grid.SelectedItems.Add(row);
            };
            Func<string> displayed = () => string.Join(",", grid.Items.Cast<AttributeRecord>().Select(row => row.Value("Name")));
            const string initial = "Row01,Hidden02,Row03,Hidden04,Row05,Row06,Row07,Row08";
            Check(displayed() == initial && toggle.IsChecked == false, "excluded signs hidden by default");

            select(new[] { rows[0] });
            command("移动到…");
            select(new[] { rows[4] });
            command("放在之后");
            Check(displayed() == "Hidden02,Row03,Hidden04,Row05,Row01,Row06,Row07,Row08", "single row moves across installation types");

            select(new[] { rows[4], rows[0] });
            command("移动到…");
            select(new[] { rows[1] });
            command("放在之前");
            const string blockMoved = "Row05,Row01,Hidden02,Row03,Hidden04,Row06,Row07,Row08";
            Check(displayed() == blockMoved, "block moves with its internal order");

            select(new[] { rows[3], rows[5] });
            command("移动到…");
            select(new[] { rows[7] });
            command("放在之前");
            Check(displayed() == blockMoved, "cross-region placement is rejected");
            command("取消移动");
            Check(displayed() == blockMoved, "cancel preserves order");

            var fields = SortControls<System.Windows.Controls.ComboBox>(root)
                .Single(combo => ReferenceEquals(combo.ItemsSource, profile.Columns));
            fields.SelectedItem = profile.Columns.Single(column => column.Id == "Name");
            SortControls<System.Windows.Controls.TextBox>(root).First().Text = "Row";
            command("筛选");
            select(new[] { rows[2], rows[5] });
            command("移动到…");
            select(new[] { rows[4] });
            command("放在之前");
            Check(displayed() == "Row03,Row06,Row05,Row01,Row07,Row08", "visible consecutive rows can move while filtered");
            command("清除筛选");
            const string filteredMove = "Row03,Row06,Row05,Row01,Hidden02,Hidden04,Row07,Row08";
            Check(displayed() == filteredMove, "filtered-out rows preserve relative order");

            toggle.IsChecked = true;
            toggle.RaiseEvent(new System.Windows.RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
            Check(grid.Items.Contains(rows[8]), "show excluded");
            Check(!((List<AttributeRecord>)outputRows.Invoke(center, null)).Contains(rows[8]), "shown excluded row omitted from reports");
            rows[8].Cells["IsCount"].Value = "是";
            rows[7].Cells["Area"].Value = "站房";
            var ordered = (List<AttributeRecord>)outputRows.Invoke(center, null);
            string[] expected = { "Row03", "Row06", "Row05", "Row01", "Hidden02", "Hidden04", "Excluded09", "Row08", "Row07" };
            Check(ordered.Select(row => row.Value("Name")).SequenceEqual(expected), "reactivated row exports and edited region entry is appended");
            Check(ordered.GroupBy(row => row.Category).Select(group => group.Count()).SequenceEqual(new[] { 8, 1 }), "area categories are preserved");
            var columns = new[] { "Name", "No", "Qty", "TotalPrice" }
                .Select(id => profile.Columns.Single(column => column.Id == id)).ToList();
            foreach (bool cost in new[] { false, true })
            {
                string excel = Path.Combine(output, cost ? "manual-row-cost.xls" : "manual-row-list.xls");
                AttributeReportExporter.Excel(excel, ordered, columns, cost, true);
                string html = File.ReadAllText(excel);
                CheckOrderedText(html, expected.Select(name => "<td>" + name + "</td>"));
                if (cost)
                    Check(html.Contains("<td>小计</td><td></td><td>8</td><td>160</td>") &&
                        html.Contains("<td>小计</td><td></td><td>1</td><td>20</td>") &&
                        html.Contains("<td>总计</td><td></td><td>9</td><td>180</td>"), "manual order preserves area subtotals");
            }
            string json = Path.Combine(output, "manual-row-list.json");
            AttributeReportExporter.Json(json, ordered, columns);
            CheckOrderedText(File.ReadAllText(json), expected.Select(name => "\"" + name + "\""));

            var db = Application.DocumentManager.MdiActiveDocument.Database;
            AttributeReportExporter.Cad(db, Point3d.Origin, ordered, columns, "手动调行验证", true);
            using (var tr = db.TransactionManager.StartTransaction())
            {
                var space = (BlockTableRecord)tr.GetObject(db.CurrentSpaceId, OpenMode.ForRead);
                var table = space.Cast<ObjectId>().Select(id => tr.GetObject(id, OpenMode.ForRead)).OfType<Table>()
                    .Single(item => item.Cells[0, 0].TextString == "手动调行验证");
                string[] cadRows = new[] { "站房数量清单" }.Concat(expected.Take(8))
                    .Concat(new[] { "站台数量清单", "Row07" }).ToArray();
                Check(Enumerable.Range(2, table.Rows.Count - 2).Select(i => table.Cells[i, 0].TextString).SequenceEqual(cadRows),
                    "manual order reaches CAD with one header per area");
            }
            command("恢复自动排序");
            Check(displayed() == "Row01,Hidden02,Row03,Hidden04,Row08,Row05,Row06,Excluded09,Row07", "restore uses current automatic sort values");
            center.Close();

            string drawing = Path.Combine(output, "manual-row-count.dwg");
            using (var fixture = new Database(true, true))
            {
                CreateFrame(fixture, "XYD-SIGNBLOCK_A", new Dictionary<string, string>
                {
                    { "--XYDAREA", "站房" }, { "XYD-NUMBER", "A10" }, { "--XYDISCOUNT", "否" },
                    { "XYD-SIZE", "1000*1000" }, { "XYD-QTY", "1" }
                });
                fixture.SaveAs(drawing, DwgVersion.AC1027);
            }
            using (var fixture = new Database(false, true))
            {
                fixture.ReadDwgFile(drawing, FileShare.Read, true, "");
                var excluded = SignExtractor.ExtractFromDatabase(fixture, true).Single();
                var row = StandardSignAdapter.Rows(new[] { excluded }).Single();
                row.OpenDatabase = null;
                row.ObjectId = ObjectId.Null;
                row.FilePath = drawing;
                row.Cells["IsCount"].Value = "是";
                fixture.CloseInput(true);
                Check(AttributeMappingWriter.Write(new[] { row }, profile, false).Updated == 1, "excluded sign can be reactivated in DWG");
            }
            Check(SignExtractor.ExtractExternalDatabase(drawing).Single().IsCount == "是", "reactivated DWG sign participates in later extraction");
        }

        private static SignItem SortFixture(string area, string type, string number, string name, string block = "XYD-SIGNBLOCK_A")
        {
            return new SignItem { Area = area, InstallType = type, No = number, Name = name, BlockName = block, IsCount = "是",
                CategoryId = -1, Mode = "NORMAL", Qty = 1, Width = 1000, Height = 1000, BasePrice = 20, Tech = "排序验证工艺" };
        }

        private static IEnumerable<T> SortControls<T>(System.Windows.DependencyObject root) where T : System.Windows.DependencyObject
        {
            if (root is T match) yield return match;
            foreach (var child in System.Windows.LogicalTreeHelper.GetChildren(root).OfType<System.Windows.DependencyObject>())
                foreach (var control in SortControls<T>(child))
                    yield return control;
        }

        private static void MoveSortEntry(System.Windows.Controls.ListBox list, int index, string direction)
        {
            list.SelectedIndex = index;
            Click(SortControls<System.Windows.Controls.Button>(System.Windows.LogicalTreeHelper.GetParent(list))
                .Single(button => Equals(button.Content, direction)));
        }

        private static void Click(System.Windows.Controls.Button button)
        {
            Check(button.IsEnabled, "enabled button: " + button.Content);
            button.RaiseEvent(new System.Windows.RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
        }

        private static void CheckOrderedText(string text, IEnumerable<string> values)
        {
            int offset = 0;
            foreach (string value in values)
            {
                int found = text.IndexOf(value, offset, StringComparison.Ordinal);
                Check(found >= 0, "ordered output contains " + value);
                offset = found + value.Length;
            }
        }

        private static void TestDynamicSigns()
        {
            const string unified = "XYD-SIGNBLOCK_DYNAMIC_1TO1";
            string file = Path.Combine(Root, "artifacts", "v13-tests", "dynamic-signs.dwg");
            File.Copy(Path.Combine(Root, "Blocks", "XYD_Blocks.dwg"), file, true);
            using (var db = new Database(false, true))
            {
                db.ReadDwgFile(file, FileShare.Read, true, "");
                db.CloseInput(true);
                var samples = SignExtractor.ExtractFromDatabase(db);
                Check(samples.Count == 8 && samples.All(s => s.BlockName == unified), "unified library samples including two D rows");
                var byState = samples.GroupBy(s => s.SourceRecord.SignState).ToDictionary(g => g.Key, g => g.ToList());
                Check(byState.Count == 5 && byState["A型"].Count == 3 && byState["D型"].Count == 2, "five states with A/B/C samples");
                using (var tr = db.TransactionManager.StartTransaction())
                {
                    Func<BlockReference,string,DynamicBlockReferenceProperty> prop = (b,n) =>
                        b.DynamicBlockReferencePropertyCollection.Cast<DynamicBlockReferenceProperty>().Single(p => p.PropertyName == n);
                    var aHeights = byState["A型"].Select(item => Convert.ToDouble(
                        prop((BlockReference)tr.GetObject(item.ObjId, OpenMode.ForRead), "A型向上").Value)).OrderBy(value => value).ToArray();
                    Check(Math.Abs(aHeights[1] - aHeights[0] - 3000) < 1e-5 &&
                          Math.Abs(aHeights[2] - aHeights[0] - 8000.3467606418) < 1e-5, "B/C heights recreated with A");
                    foreach (var state in byState)
                    {
                        var block = (BlockReference)tr.GetObject(state.Value[0].ObjId, OpenMode.ForWrite);
                        var visibility = prop(block, "可见性");
                        Check(visibility.GetAllowedValues().Length == 5, "visibility choices");
                        var right = prop(block, state.Key + "向右");
                        var up = prop(block, state.Key + "向上");
                        Check(!right.ReadOnly && !up.ReadOnly, state.Key + " has two writable axes");
                        Extents3d before = VisibleSignFrame(block, tr);
                        double newWidth = Convert.ToDouble(right.Value) + 650;
                        double newHeight = Convert.ToDouble(up.Value) + 850;
                        right.Value = newWidth;
                        up.Value = newHeight;
                        Extents3d after = VisibleSignFrame(block, tr);
                        Check(Math.Abs(after.MaxPoint.X - before.MaxPoint.X - 650) < 1e-5 &&
                              Math.Abs(after.MaxPoint.Y - before.MaxPoint.Y - 850) < 1e-5 &&
                              before.MinPoint.DistanceTo(after.MinPoint) < 1e-5,
                            state.Key + " expands right/up from fixed base, " + before.MinPoint + " / " + before.MaxPoint +
                            " -> " + after.MinPoint + " / " + after.MaxPoint);
                        visibility.Value = state.Key == "A型" ? "D型" : "A型";
                        visibility.Value = state.Key;
                        Check(Math.Abs(Convert.ToDouble(prop(block, state.Key + "向右").Value) - newWidth) < 1e-5 &&
                              Math.Abs(Convert.ToDouble(prop(block, state.Key + "向上").Value) - newHeight) < 1e-5, "stretch restored after switch");
                    }
                    tr.Commit();
                }
                var afterStretch = SignExtractor.ExtractFromDatabase(db);
                Check(afterStretch.Select(i => i.Width).SequenceEqual(samples.Select(i => i.Width)), "finished dimensions still read from attributes");
                ObjectId aId = byState["A型"][0].ObjId;
                Check(ObjectScaleService.ScaleToSize(db, new[] { aId }, 12000, null).Scaled == 1, "size uses visible sign frame");
                using (var tr = db.TransactionManager.StartTransaction())
                {
                    var frame = VisibleSignFrame((BlockReference)tr.GetObject(aId, OpenMode.ForRead), tr);
                    Check(Math.Abs(frame.MaxPoint.X - frame.MinPoint.X - 12000) < 1e-5, "sign has visible target width");
                }
                CreateFrame(db, "XYD-SIGNBLOCK_B", new Dictionary<string, string> { { "XYD-SIZE", "123*456*7" }, { "--XYDNAME", "旧标识" } });
                db.SaveAs(file, DwgVersion.AC1032);
            }

            var rows = StandardSignAdapter.Rows(SignExtractor.ExtractExternalDatabase(file));
            Check(rows.Count == 9 && rows.Any(r => r.BlockName == "XYD-SIGNBLOCK_B" && r.Value("IsCount") == "是"), "legacy sign without count attribute");
            var profile = StandardSignAdapter.Profile(false);
            var bilingual = rows.Where(r => r.SignState == "D型").ToList();
            var cn = bilingual.Single(r => r.Mode == "CN");
            cn.Cells["Width"].Value = "1234.5";
            cn.Cells["IsCount"].Value = "否";
            Check(AttributeMappingWriter.Write(bilingual, profile, false).Updated == 1, "write active D state");
            Check(SignExtractor.ExtractExternalDatabase(file).Count == 7, "D pair excluded by shared count");
            using (var db = new Database(false, true))
            {
                db.ReadDwgFile(file, FileShare.Read, true, "");
                db.CloseInput(true);
                var excluded = StandardSignAdapter.Rows(SignExtractor.ExtractFromDatabase(db, true)).Where(r => r.SignState == "D型").ToList();
                Check(excluded.Count == 2 && excluded.Single(r => r.Mode == "CN").Value("Width") == "1234.5", "bilingual width updated and excluded still editable");
                using (var tr = db.TransactionManager.StartTransaction())
                {
                    var block = (BlockReference)tr.GetObject(excluded[0].ObjectId, OpenMode.ForWrite);
                    block.DynamicBlockReferencePropertyCollection.Cast<DynamicBlockReferenceProperty>()
                        .Single(p => p.PropertyName == "可见性").Value = "A型";
                    tr.Commit();
                }
                db.SaveAs(file, DwgVersion.AC1032);
            }
            cn.Cells["Width"].Value = "2200";
            var stale = AttributeMappingWriter.Write(bilingual, profile, false);
            Check(stale.Updated == 0 && stale.Details.Any(s => s.Contains("已切换")), "stale state blocks attribute write");
        }

        private static Extents3d VisibleSignFrame(BlockReference block, Transaction tr)
        {
            var definition = (BlockTableRecord)tr.GetObject(block.BlockTableRecord, OpenMode.ForRead);
            var frames = definition.Cast<ObjectId>().Select(id => tr.GetObject(id, OpenMode.ForRead))
                .OfType<Polyline>().Where(p => p.Visible).Select(p => p.GeometricExtents).ToList();
            var extents = frames[0];
            foreach (var box in frames.Skip(1)) extents.AddExtents(box);
            extents.TransformBy(block.BlockTransform);
            return extents;
        }

        private static void TestSignatures()
        {
            string file = Path.Combine(Root, "artifacts", "v13-tests", "signature-library.dwg");
            using (var library = new Database(true, true))
            {
                using (var tr = library.TransactionManager.StartTransaction())
                {
                    var bt = (BlockTable)tr.GetObject(library.BlockTableId, OpenMode.ForWrite);
                    for (int i = 0; i < 100; i++)
                    {
                        var btr = new BlockTableRecord { Name = "PERSON" + i }; bt.Add(btr); tr.AddNewlyCreatedDBObject(btr, true);
                        Entity glyph = i == 0 ? (Entity)new Spline(new Point3dCollection(new[] { Point3d.Origin, new Point3d(3, 5, 0), new Point3d(6, 1, 0), new Point3d(10, 4, 0) }), 3, .0001) : new Line(Point3d.Origin, new Point3d(10 + i, 4, 0));
                        btr.AppendEntity(glyph); tr.AddNewlyCreatedDBObject(glyph, true);
                        if (i == 1)
                        {
                            var hatch = new Hatch(); btr.AppendEntity(hatch); tr.AddNewlyCreatedDBObject(hatch, true); hatch.SetHatchPattern(HatchPatternType.PreDefined, "SOLID");
                            hatch.AppendLoop(HatchLoopTypes.External, new Point2dCollection(new[] { new Point2d(0, 0), new Point2d(10, 0), new Point2d(10, 4), new Point2d(0, 4) }), new DoubleCollection(new double[] { 0, 0, 0, 0 })); hatch.EvaluateHatch(true);
                        }
                    }
                    tr.Commit();
                }
                library.SaveAs(file, DwgVersion.AC1027);
            }
            var p = new AttributeMappingProfile { TitleBlocks = true, SignatureLibraryPath = file, People = ElectronicSignatureService.Catalog(file) };
            Check(p.People.Count == 100, "catalog count"); var rule = new MappingRule { BlockName = "SIGN_FRAME" };
            for (int i = 0; i < 8; i++) rule.Signatures.Add(new SignaturePosition { NameTag = "ROLE" + i, Role = "角色" + i, X = i * 20, Y = 0, Width = 18, Height = 6, Countersign = i >= 4 });
            rule.Signatures.Add(new SignaturePosition { NameTag = "ROLE0", Role = "设计第二位置", X = 0, Y = 10, Width = 18, Height = 6 }); p.Rules.Add(rule);
            var attrs = Enumerable.Range(0, 8).ToDictionary(i => "ROLE" + i, i => "PERSON" + i);
            using (var db = new Database(true, true))
            {
                var frameId = CreateFrame(db, "SIGN_FRAME", attrs);
                for (int pass = 0; pass < 2; pass++)
                using (var tr = db.TransactionManager.StartTransaction())
                {
                    var frame = (BlockReference)tr.GetObject(frameId, OpenMode.ForRead); var current = AttributeMappingService.ReadAttributes(frame, tr);
                    var prepared = ElectronicSignatureService.Prepare(p, rule, current, new Dictionary<string, string>());
                    try { ElectronicSignatureService.Apply(db, tr, frame, rule, prepared, false); } catch (System.Exception ex) { throw new InvalidOperationException("signature pass=" + pass, ex); }
                    foreach (var s in prepared) s.Dispose(); ElectronicSignatureService.PurgeUnused(db, tr); tr.Commit();
                }
                using (var tr = db.TransactionManager.StartTransaction())
                {
                    var bt = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
                    Check(bt.Cast<ObjectId>().Select(id => (BlockTableRecord)tr.GetObject(id, OpenMode.ForRead)).Count(b => b.Name.StartsWith("XYD_SIG_")) == 8, "only eight isolated definitions");
                    Check(!bt.Cast<ObjectId>().Select(id => (BlockTableRecord)tr.GetObject(id, OpenMode.ForRead)).Any(b => b.Name.StartsWith("PERSON")), "no source person definitions");
                    var ms = (BlockTableRecord)tr.GetObject(bt[BlockTableRecord.ModelSpace], OpenMode.ForRead);
                    Check(ms.Cast<ObjectId>().Count(id => tr.GetObject(id, OpenMode.ForRead) is BlockReference) == 10, "one frame + nine positions without duplicates");
                    var frame = (BlockReference)tr.GetObject(frameId, OpenMode.ForRead);
                    foreach (ObjectId id in ms)
                    {
                        var signature = tr.GetObject(id, OpenMode.ForRead) as BlockReference; if (signature == null || id == frameId) continue;
                        using (var x = signature.GetXDataForApplication("XYD_SIGNATURE_V13"))
                        {
                            var slot = rule.Signatures.Single(s => s.Id == (string)x.AsArray()[2].Value); var geometry = (BlockTableRecord)tr.GetObject(signature.BlockTableRecord, OpenMode.ForRead);
                            bool first = true; Extents3d bounds = new Extents3d(); foreach (ObjectId child in geometry) { var ext = ((Entity)tr.GetObject(child, OpenMode.ForRead)).GeometricExtents; if (first) { bounds = ext; first = false; } else bounds.AddExtents(ext); }
                            var center = new Point3d((bounds.MinPoint.X + bounds.MaxPoint.X) / 2, (bounds.MinPoint.Y + bounds.MaxPoint.Y) / 2, 0).TransformBy(signature.BlockTransform);
                            Check(center.DistanceTo(new Point3d(slot.X, slot.Y, slot.Z).TransformBy(frame.BlockTransform)) < 1e-7, "signature center follows rotated scaled frame");
                        }
                    }
                }
                db.SaveAs(Path.Combine(Root, "artifacts", "v13-tests", "signed.dwg"), DwgVersion.AC1027);
            }
            string signed = Path.Combine(Root, "artifacts", "v13-tests", "signed.dwg");
            Func<List<AttributeRecord>> read = () => { using (var db = new Database(false, true)) { db.ReadDwgFile(signed, FileShare.Read, true, ""); var rows = AttributeMappingService.Scan(db, signed, p, "全部"); foreach (var r in rows) { r.OpenDatabase = null; r.ObjectId = ObjectId.Null; } return rows; } };
            Check(AttributeMappingWriter.Write(read(), p, false).Updated == 1, "hide countersign even without electronic-sign checkbox");
            using (var db = new Database(false, true))
            {
                db.ReadDwgFile(signed, FileShare.Read, true, "");
                using (var tr = db.TransactionManager.StartTransaction())
                {
                    var frame = (BlockReference)tr.GetObject(AttributeMappingService.Resolve(db, read()[0]), OpenMode.ForRead);
                    var values = AttributeMappingService.ReadAttributes(frame, tr);
                    Check(!values["ROLE0"].Invisible && values["ROLE0"].Visible, "title name kept");
                    Check(values["ROLE4"].Invisible && !values["ROLE4"].Visible && values["ROLE4"].TextString == "PERSON4", "countersign text hidden, value kept");
                }
            }
            p.Columns.Add(new MappingColumn { Id = "designer", Name = "设计人" }); rule.Fields.Add(new MappingField { Tag = "ROLE0", ColumnId = "designer" });
            var edited = read(); edited[0].Cells["designer"].Value = "PERSON9";
            Check(AttributeMappingWriter.Write(edited, p, true).Updated == 1, "person replacement with two slots");
            using (var db = new Database(false, true))
            {
                db.ReadDwgFile(signed, FileShare.Read, true, ""); using (var tr = db.TransactionManager.StartTransaction())
                {
                    var bt = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead); Check(bt.Cast<ObjectId>().Select(id => (BlockTableRecord)tr.GetObject(id, OpenMode.ForRead)).Count(b => b.Name.StartsWith("XYD_SIG_")) == 8, "old unused signature purged");
                    var ms = (BlockTableRecord)tr.GetObject(bt[BlockTableRecord.ModelSpace], OpenMode.ForRead); int names = 0;
                    foreach (ObjectId id in ms) { var br = tr.GetObject(id, OpenMode.ForRead) as BlockReference; if (br == null) continue; using (var x = br.GetXDataForApplication("XYD_SIGNATURE_V13")) if (x != null && (string)x.AsArray()[3].Value == "PERSON9") names++; }
                    Check(names == 2, "same person at both configured positions");
                }
            }
            using (var db = new Database(false, true))
            {
                db.ReadDwgFile(file, FileOpenMode.OpenForReadAndWriteNoShare, true, ""); db.CloseInput(true);
                using (var tr = db.TransactionManager.StartTransaction()) { var bt = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead); var root = (BlockTableRecord)tr.GetObject(bt["PERSON1"], OpenMode.ForWrite); var child = new BlockReference(Point3d.Origin, bt["PERSON99"]); root.AppendEntity(child); tr.AddNewlyCreatedDBObject(child, true); tr.Commit(); }
                db.SaveAs(file, DwgVersion.AC1027);
            }
            bool blocked = false; try { using (var item = ElectronicSignatureService.PrepareOne(p, p.People.Single(s => s.Name == "PERSON1"), rule.Signatures[1])) { } } catch (InvalidOperationException) { blocked = true; }
            Check(blocked, "nested other-person signature rejected");
            using (var db = new Database(true, true))
            using (var tr = db.TransactionManager.StartTransaction())
            {
                var bt = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForWrite); var user = new BlockTableRecord { Name = "XYD_SIG_GEOMETRY_KEEP" }; var id = bt.Add(user); tr.AddNewlyCreatedDBObject(user, true);
                ElectronicSignatureService.PurgeUnused(db, tr); Check(!id.IsErased, "do not purge user-defined similarly named geometry"); tr.Commit();
            }
        }
        private static void TestResources()
        {
            using (var db = new Database(true, true))
            {
                var import = typeof(BlockManager).GetMethod("ImportBlockDefinition", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static);
                foreach (string size in new[] { "A4", "A0", "A0+0.25", "A0+0.5", "A1", "A1+0.25", "A1+0.5", "A1+0.75", "A1+1", "A2", "A2封面", "A2+0.25", "A2+0.5", "A2+0.75", "A2+1", "A2+1.25", "A2+1.5", "A2+1.75", "A2+2", "A3", "A3+0.25", "A3+0.5" })
                {
                    object[] args = { db, Path.Combine(Root, "Blocks", "XYD_TitleBlocks.dwg"), "XYD-TITLEBLOCK_" + size, DuplicateRecordCloning.Ignore, null };
                    Check((bool)import.Invoke(null, args), "title import " + size + " " + args[4]);
                }
                var p = StandardSignAdapter.Profile(false); var row = new AttributeRecord(); foreach (var c in p.Columns) row.Cells[c.Id] = new AttributeCell { Value = "0" };
                AttributeReportExporter.Cad(db, Point3d.Origin, new List<AttributeRecord> { row }, p.Columns.Take(2).ToList(), "测试表格", false);
            }
            Check(NativePlotEngine.TryMatchMedia("A3", new List<MediaInfo> { new MediaInfo { LocalName = "A3+0.25", CanonicalName = "long" } }) == null, "A3 does not match longer sheet");
            Check(NativePlotEngine.TryMatchMedia("A0", new List<MediaInfo> { new MediaInfo { LocalName = "A0+0.5", CanonicalName = "long" } }) == null, "A0 does not match longer sheet");
        }
        private static void TestWindows()
        {
            var p = StandardSignAdapter.Profile(false); var row = new AttributeRecord { Imported = true }; foreach (var c in p.Columns) row.Cells[c.Id] = new AttributeCell { Value = "0", Original = "0", ReadOnly = true };
            row.Cells["Name"].Value = "标识中文"; row.Cells["Qty"].Value = "3";
            var w = new AttributeCenterWindow(p, new List<AttributeRecord> { row }, true); RenderWindow(w, "sign-center.png"); w.Close();
            var generic = new AttributeMappingProfile { Columns = new List<MappingColumn> { new MappingColumn { Id = "name", Name = "设计人" }, new MappingColumn { Id = "num", Name = "图号" } }, TitleBlocks = true };
            generic.Rules.Add(new MappingRule { BlockName = "TEST_FRAME", Fields = new List<MappingField> { new MappingField { Tag = "DESIGNER", ColumnId = "name" }, new MappingField { Tag = "DRAWNUM", ColumnId = "num" } }, Signatures = new List<SignaturePosition> { new SignaturePosition { NameTag = "DESIGNER", Role = "设计", X = 30, Y = 10 } } });
            generic.People.Add(new SignaturePerson { Name = "张三", BlockName = "张三" });
            var m = new MappingEditorWindow(true, generic); RenderWindow(m, "mapping-editor.png"); m.Close();
            var s = new SignatureSetupWindow(generic); RenderWindow(s, "signature-setup.png"); s.Close();
        }
        private static void RenderWindow(System.Windows.Window window, string file)
        {
            var root = (System.Windows.FrameworkElement)window.Content;
            root.Measure(new System.Windows.Size(window.Width, window.Height)); root.Arrange(new System.Windows.Rect(0, 0, window.Width, window.Height)); root.UpdateLayout();
            var bitmap = new System.Windows.Media.Imaging.RenderTargetBitmap((int)window.Width, (int)window.Height, 96, 96, System.Windows.Media.PixelFormats.Pbgra32); bitmap.Render(root);
            var encoder = new System.Windows.Media.Imaging.PngBitmapEncoder(); encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bitmap));
            using (var stream = File.Create(Path.Combine(Root, "artifacts", "v13-tests", file))) encoder.Save(stream);
        }
        private static void TestPrint()
        {
            var doc = Application.DocumentManager.MdiActiveDocument; var db = doc.Database;
            var flags = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static;
            var printers = NativePlotEngine.GetAvailablePrinters(); string printer = printers.FirstOrDefault(p => p.IndexOf("PDF", StringComparison.OrdinalIgnoreCase) >= 0 && p.EndsWith(".pc3", StringComparison.OrdinalIgnoreCase));
            Check(printer != null, "PDF PC3 exists");
            string original = (string)typeof(PlotPaperSizeInjector).GetMethod("GetPlotConfigPath", flags).Invoke(null, new object[] { printer });
            File.WriteAllText(Path.Combine(Root, "artifacts", "v13-tests", "print-config.txt"), printer + Environment.NewLine + original);
            string scratch = Path.Combine(Path.GetDirectoryName(original), "XYD_V13_Validation_" + Guid.NewGuid().ToString("N") + ".pc3");
            string pmp = Path.Combine(Root, "artifacts", "v13-tests", "validation.pmp"); var ids = new List<ObjectId>(); var oldUcs = doc.Editor.CurrentUserCoordinateSystem; string backup = null;
            try
            {
                File.Copy(original, scratch);
                typeof(PlotPaperSizeInjector).GetMethod("WritePmpForTargetPrinter", flags).Invoke(null, new object[] { Path.Combine(Root, "PMPFiles", "XYD_PaperSizes.pmp"), pmp });
                object[] association = { scratch, pmp, null, null }; Check((bool)typeof(PlotPaperSizeInjector).GetMethod("TryAssociatePc3WithPmp", flags).Invoke(null, association), "PC3 association " + association[3]); backup = (string)association[2];
                NativePlotEngine.RefreshPlotConfigurationList(); var media = NativePlotEngine.GetMediaInfoList(Path.GetFileName(scratch));
                Check(media.Count > 0, "scratch PC3 media loaded"); File.WriteAllLines(Path.Combine(Root, "artifacts", "v13-tests", "media.txt"), media.Select(m => m.LocalName + "|" + m.CanonicalName));
                string[] sizes = { "A4", "A3+0.25", "A3+0.5", "A0+0.25", "A0+0.5" };
                var import = typeof(BlockManager).GetMethod("ImportBlockDefinition", flags);
                foreach (string size in sizes)
                {
                    object[] args = { db, Path.Combine(Root, "Blocks", "XYD_TitleBlocks.dwg"), "XYD-TITLEBLOCK_" + size, DuplicateRecordCloning.Ignore, null }; Check((bool)import.Invoke(null, args), "print frame import " + size);
                    var id = CreateFrame(db, "XYD-TITLEBLOCK_" + size, new Dictionary<string, string> { { "DRAWTITLE", "TEST_" + size }, { "DRAWNUM", "V13" }, { "PAGESIZE", size }, { "DRAWSCALE", "1:1" } }, ObjectId.Null, false, new Point3d(ids.Count * 4000, 0, 0)); ids.Add(id);
                }
                doc.Editor.CurrentUserCoordinateSystem = Matrix3d.Rotation(.35, Vector3d.ZAxis, Point3d.Origin) * Matrix3d.Displacement(new Vector3d(15, 25, 0));
                var frames = TitleBlockExtractor.ScanDatabase(db, doc.Name).Where(b => ids.Contains(b.ObjId)).ToList(); Check(frames.Count == 5, "new frame extraction");
                string style = NativePlotEngine.GetAvailablePlotStyles().FirstOrDefault(s => s.Equals("monochrome.ctb", StringComparison.OrdinalIgnoreCase));
                Check(db.PlotStyleMode && style != null, "CTB test drawing and monochrome plot style");
                foreach (var frame in frames)
                {
                    string canonical = NativePlotEngine.TryMatchMedia(frame.PageSize, media); Check(canonical != null, "PMP recognizes " + frame.PageSize);
                    string pdf = Path.Combine(Root, "artifacts", "v13-tests", "frame_" + frame.PageSize + ".pdf");
                    Check(NativePlotEngine.PlotToPdf(db, frame, pdf, Path.GetFileName(scratch), canonical, style) && File.Exists(pdf) && new FileInfo(pdf).Length > 1000, "PDF " + frame.PageSize);
                }
                Check(doc.Editor.CurrentUserCoordinateSystem.IsEqualTo(Matrix3d.Rotation(.35, Vector3d.ZAxis, Point3d.Origin) * Matrix3d.Displacement(new Vector3d(15, 25, 0))), "UCS restored after PDF");
                ObjectId paper = ObjectId.Null;
                using (var tr = db.TransactionManager.StartTransaction()) { var layouts = (DBDictionary)tr.GetObject(db.LayoutDictionaryId, OpenMode.ForRead); foreach (DBDictionaryEntry entry in layouts) { var layout = (Layout)tr.GetObject(entry.Value, OpenMode.ForRead); if (!layout.ModelType) { paper = layout.BlockTableRecordId; break; } } }
                var layoutId = CreateFrame(db, "XYD-TITLEBLOCK_A4", new Dictionary<string, string> { { "DRAWTITLE", "LAYOUT_TEST" }, { "DRAWNUM", "V13" }, { "PAGESIZE", "A4" } }, paper, false); ids.Add(layoutId);
                var layoutFrame = TitleBlockExtractor.ScanDatabase(db, doc.Name).Single(b => b.ObjId == layoutId);
                Check(NativePlotEngine.PlotToPdf(db, layoutFrame, Path.Combine(Root, "artifacts", "v13-tests", "layout_A4.pdf"), Path.GetFileName(scratch), NativePlotEngine.TryMatchMedia("A4", media), style), "layout PDF");
            }
            finally
            {
                doc.Editor.CurrentUserCoordinateSystem = oldUcs;
                using (var tr = db.TransactionManager.StartTransaction()) { foreach (var id in ids) if (id.IsValid && !id.IsErased) tr.GetObject(id, OpenMode.ForWrite).Erase(); tr.Commit(); }
                Autodesk.AutoCAD.PlottingServices.PlotConfigManager.SetCurrentConfig(printer);
                if (File.Exists(scratch)) File.Delete(scratch); if (!string.IsNullOrEmpty(backup) && File.Exists(backup)) File.Delete(backup); NativePlotEngine.RefreshPlotConfigurationList();
            }
        }

        [CommandMethod("XYD_PLOT_ORIENTATION_TEST")]
        public void PlotOrientation()
        {
            string output = Environment.GetEnvironmentVariable("XYD_PLOT_ORIENTATION_TEST_OUTPUT");
            if (string.IsNullOrWhiteSpace(output) || !Directory.Exists(output))
                throw new InvalidOperationException("Plot orientation test output directory is missing.");
            string results = Path.Combine(output, "results.txt");
            try
            {
                TestPlotOrientation(output);
                File.WriteAllText(results, "PASS rotated model and paper layout plots restored their original views\n");
            }
            catch (System.Exception ex)
            {
                File.WriteAllText(results, "FAIL " + ex + Environment.NewLine);
            }
        }

        private static void TestPlotOrientation(string output)
        {
            TestExternalPlotSnapshot(output);
            var doc = Application.DocumentManager.MdiActiveDocument;
            Check(Path.GetFileName(doc.Name).Equals("orientation-input.dwg", StringComparison.OrdinalIgnoreCase),
                "orientation regression must use the scratch drawing");
            var database = doc.Database;
            var editor = doc.Editor;
            var layouts = LayoutManager.Current;
            string previousLayout = layouts.CurrentLayout;
            Matrix3d previousUcs = editor.CurrentUserCoordinateSystem;
            string printer = NativePlotEngine.GetAvailablePrinters()
                .First(device => device.Equals("DWG To PDF.pc3", StringComparison.OrdinalIgnoreCase));
            string media = NativePlotEngine.TryMatchMedia("A4", NativePlotEngine.GetMediaInfoList(printer));
            Check(database.PlotStyleMode && media != null &&
                NativePlotEngine.ResolveColorPlotStyle("monochrome.ctb") != null, "PDF plot device, A4 and CTB are available");

            const string name = "XYD-TITLEBLOCK_A4_ROTATION_QA";
            var attributes = new Dictionary<string, string>
            {
                { "DRAWTITLE", "Rotation test" }, { "DRAWNUM", "QA" }, { "PAGESIZE", "A4" }
            };
            ObjectId paperLayout = layouts.CreateLayout("XYD Rotation QA");
            ObjectId baseline = CreateFrame(database, name, attributes, transformed: false, position: new Point3d(2000, 1000, 0));
            ObjectId paperSpace;
            using (var tr = database.TransactionManager.StartTransaction())
            {
                paperSpace = ((Layout)tr.GetObject(paperLayout, OpenMode.ForRead)).BlockTableRecordId;
                var insert = (BlockReference)tr.GetObject(baseline, OpenMode.ForRead);
                var definition = (BlockTableRecord)tr.GetObject(insert.BlockTableRecord, OpenMode.ForWrite);
                // The border gives a stable crop. Asymmetric marks identify a rotation or a mirror
                // even when the page itself has been rotated to fit the A4 sheet.
                AddOrientationRectangle(definition, tr, 0, 0, 400, 200);
                AddOrientationRectangle(definition, tr, 25, 132, 94, 170);
                var circle = new Circle(new Point3d(313, 57, 0), Vector3d.ZAxis, 24);
                definition.AppendEntity(circle);
                tr.AddNewlyCreatedDBObject(circle, true);
                tr.Commit();
            }
            ObjectId model = CreateFrame(database, name, attributes, transformed: false, position: new Point3d(539821, 4650220, 17));
            ObjectId paper = CreateFrame(database, name, attributes, paperSpace, transformed: false, position: new Point3d(1000, 800, 0));
            ObjectId obliquePaper = CreateFrame(database, name, attributes, paperSpace, transformed: false, position: new Point3d(110, 240, 0));
            using (var tr = database.TransactionManager.StartTransaction())
            {
                ((BlockReference)tr.GetObject(model, OpenMode.ForWrite)).Rotation = 3.75755;
                ((BlockReference)tr.GetObject(obliquePaper, OpenMode.ForWrite)).Rotation = -.47;
                foreach (ObjectId id in new[] { baseline, model, paper, obliquePaper })
                    foreach (ObjectId attributeId in ((BlockReference)tr.GetObject(id, OpenMode.ForRead)).AttributeCollection)
                        ((AttributeReference)tr.GetObject(attributeId, OpenMode.ForWrite)).Invisible = true;
                tr.Commit();
            }

            var frames = TitleBlockExtractor.ScanDatabase(database, doc.Name).ToDictionary(frame => frame.ObjId);
            try
            {
                layouts.CurrentLayout = "Model";
                using (var view = editor.GetCurrentView())
                {
                    view.ViewDirection = Vector3d.ZAxis;
                    view.ViewTwist = .61;
                    view.Target = new Point3d(140, -230, 3);
                    view.CenterPoint = new Point2d(120, -30);
                    view.Width = 970;
                    view.Height = 420;
                    editor.SetCurrentView(view);
                }
                editor.CurrentUserCoordinateSystem = Matrix3d.Displacement(new Vector3d(15, 25, 0))
                    * Matrix3d.Rotation(.35, Vector3d.ZAxis, Point3d.Origin);
                PlotAndCheckView(frames[baseline], "baseline");
                TestBlankPlot(database, frames[baseline], output, printer, media);
                PlotAndCheckView(frames[model], "rotated-model");
                PlotAndCheckView(frames[paper], "paper-from-model");
                layouts.CurrentLayout = "XYD Rotation QA";
                PlotAndCheckView(frames[paper], "paper-active");
                PlotAndCheckView(frames[obliquePaper], "oblique-paper");
            }
            finally
            {
                layouts.CurrentLayout = previousLayout;
                editor.CurrentUserCoordinateSystem = previousUcs;
            }

            void PlotAndCheckView(TitleBlockModel frame, string fixture)
            {
                string layout = layouts.CurrentLayout;
                object viewport = Application.GetSystemVariable("CVPORT");
                Matrix3d ucs = editor.CurrentUserCoordinateSystem;
                using (var before = editor.GetCurrentView())
                {
                    string pdf = Path.Combine(output, fixture + ".pdf");
                    Check(NativePlotEngine.PlotToPdf(database, frame, pdf, printer, media, "monochrome.ctb") &&
                        File.Exists(pdf) && new FileInfo(pdf).Length > 1000, fixture + " produces a PDF");
                    Check(layouts.CurrentLayout == layout && Equals(Application.GetSystemVariable("CVPORT"), viewport),
                        fixture + " restores layout and viewport");
                    Check(editor.CurrentUserCoordinateSystem.IsEqualTo(ucs), fixture + " restores UCS");
                    using (var after = editor.GetCurrentView())
                    {
                        double twist = before.ViewTwist - after.ViewTwist;
                        Check(before.Target.DistanceTo(after.Target) < 1e-7 &&
                            before.CenterPoint.GetDistanceTo(after.CenterPoint) < 1e-7 &&
                            (before.ViewDirection - after.ViewDirection).Length < 1e-7 &&
                            Math.Abs(before.Width - after.Width) < 1e-7 &&
                            Math.Abs(before.Height - after.Height) < 1e-7 &&
                            Math.Abs(Math.Atan2(Math.Sin(twist), Math.Cos(twist))) < 1e-7,
                            fixture + " restores view orientation, location and bounds");
                    }
                }
            }
        }

        private static void TestExternalPlotSnapshot(string output)
        {
            string input = Path.Combine(output, "external.dwg");
            string copy = Path.Combine(output, "external-copy.dwg");
            var origin = new Point3d(493635569, 3204938284, 0);
            using (var db = new Database(true, true))
            {
                db.Ucs = (Matrix3d.Displacement(origin - Point3d.Origin)
                    * Matrix3d.Rotation(-.33119, Vector3d.ZAxis, Point3d.Origin)).CoordinateSystem3d;
                var id = CreateFrame(db, "XYD-TITLEBLOCK_A4_EXTERNAL_QA", new Dictionary<string, string>
                    { { "DRAWTITLE", "Site" }, { "DRAWNUM", "EXT" }, { "PAGESIZE", "A4" } },
                    position: origin + new Vector3d(320000, -87000, 0));
                using (var tr = db.TransactionManager.StartTransaction())
                {
                    var insert = (BlockReference)tr.GetObject(id, OpenMode.ForWrite);
                    insert.Rotation = -.33119;
                    insert.ScaleFactors = new Scale3d(250);
                    AddOrientationRectangle((BlockTableRecord)tr.GetObject(insert.BlockTableRecord, OpenMode.ForWrite),
                        tr, 0, 0, 297, 210);
                    tr.Commit();
                }
                db.SaveAs(input, DwgVersion.Current);
            }
            const BindingFlags flags = BindingFlags.Static | BindingFlags.NonPublic;
            var sheet = TitleBlockExtractor.ScanExternalDwg(input).Single();
            typeof(BatchPlotSession).GetMethod("CopyExternalDrawing", flags).Invoke(null, new object[] { input, copy });
            var frames = TitleBlockExtractor.ScanExternalDwg(copy);
            var actual = frames.Single();
            Check(sheet.SourceHandle == actual.SourceHandle && sheet.MinPt.DistanceTo(actual.MinPt) < 1e-5 &&
                sheet.MaxPt.DistanceTo(actual.MaxPt) < 1e-5, "external copy retains WCS and frame identity");

            var refresh = typeof(BatchPlotSession).GetMethod("RefreshFrame", flags);
            sheet.MinPt = Point3d.Origin;
            refresh.Invoke(null, new object[] { sheet, frames, false });
            Check(sheet.MinPt == actual.MinPt, "render uses current geometry");
            actual.SourceHandle = "ABCD";
            sheet.MinPt = Point3d.Origin;
            refresh.Invoke(null, new object[] { sheet, frames, true });
            Check(sheet.MinPt == actual.MinPt, "cloned drawing uses new handles and geometry");
            frames.Add(actual);
            try { refresh.Invoke(null, new object[] { sheet, frames, true }); }
            catch (TargetInvocationException e) when (e.InnerException is InvalidOperationException) { return; }
            throw new InvalidOperationException("ambiguous cloned frame accepted");
        }

        private static void TestBlankPlot(Database db, TitleBlockModel baseline, string output, string printer, string media)
        {
            var validate = typeof(BatchPlotSession).Assembly.GetType("XYDSignTool.PlotPdfGuard")
                .GetMethod("Validate", BindingFlags.Static | BindingFlags.NonPublic);
            validate.Invoke(null, new object[] { Path.Combine(output, "baseline.pdf") });
            var blank = new TitleBlockModel { IsModelSpace = true, LayoutName = baseline.LayoutName,
                DrawTitle = "Blank", MinPt = new Point3d(-9000000, -9000000, 0), MaxPt = new Point3d(-8999600, -8999800, 0) };
            string path = Path.Combine(output, "blank.pdf");
            Check(NativePlotEngine.PlotToPdf(db, blank, path, printer, media, "monochrome.ctb") &&
                new FileInfo(path).Length > 0, "driver produced nonzero empty PDF");
            try { validate.Invoke(null, new object[] { path }); }
            catch (TargetInvocationException e) when (e.InnerException is InvalidDataException) { return; }
            throw new InvalidOperationException("blank PDF accepted");
        }

        private static void AddOrientationRectangle(BlockTableRecord definition, Transaction transaction,
            double left, double bottom, double right, double top)
        {
            var border = new Polyline(4) { Closed = true };
            border.AddVertexAt(0, new Point2d(left, bottom), 0, 0, 0);
            border.AddVertexAt(1, new Point2d(right, bottom), 0, 0, 0);
            border.AddVertexAt(2, new Point2d(right, top), 0, 0, 0);
            border.AddVertexAt(3, new Point2d(left, top), 0, 0, 0);
            definition.AppendEntity(border);
            transaction.AddNewlyCreatedDBObject(border, true);
        }

        [CommandMethod("XYD_V13_LINE_FIXTURE")]
        public void LineFixture()
        {
            var db = Application.DocumentManager.MdiActiveDocument.Database;
            using (var tr = db.TransactionManager.StartTransaction())
            {
                var bt = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead); var ms = (BlockTableRecord)tr.GetObject(bt[BlockTableRecord.ModelSpace], OpenMode.ForWrite); int y = 0;
                foreach (int count in new[] { 3, 4, 3 }) { for (int i = 0; i < count; i++) { var line = new Line(new Point3d(i, y, 0), new Point3d(i + 1, y, 0)); ms.AppendEntity(line); tr.AddNewlyCreatedDBObject(line, true); } y += 10; }
                tr.Commit();
            }
        }
        [CommandMethod("XYD_V13_LINE_VERIFY", CommandFlags.NoUndoMarker)]
        public void VerifyLineConversion() { VerifyEntities(0, 3, "native LINE2PL preselection"); }
        [CommandMethod("XYD_V13_UNDO_VERIFY", CommandFlags.NoUndoMarker)]
        public void VerifyLineUndo() { VerifyEntities(10, 0, "single undo restores all originals"); }
        private static void VerifyEntities(int expectedLines, int expectedPolylines, string test)
        {
            var db = Application.DocumentManager.MdiActiveDocument.Database;
            using (var tr = db.TransactionManager.StartTransaction())
            {
                var bt = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead); var ms = (BlockTableRecord)tr.GetObject(bt[BlockTableRecord.ModelSpace], OpenMode.ForRead); var entities = ms.Cast<ObjectId>().Select(id => tr.GetObject(id, OpenMode.ForRead)).ToList();
                File.AppendAllText(Path.Combine(Root, "artifacts", "v13-tests", "results.txt"), (entities.Count(e => e is Line) == expectedLines && entities.Count(e => e is Polyline) == expectedPolylines ? "PASS " : "FAIL ") + test + Environment.NewLine);
            }
        }
    }
}
