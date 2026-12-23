using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using Autodesk.AutoCAD.DatabaseServices;

namespace XYDSignTool
{
    // Author native visibility parameters in an isolated, newly created drawing only.
    // DxfIn/DxfOut preserves the evaluation graph when the target file is saved as DWG.
    internal sealed class FrameParameter
    {
        internal string Name;
        internal bool Interactive = true;
        internal double X, Y;
        internal readonly Dictionary<string, List<string>> States = new Dictionary<string, List<string>>();
    }

    internal sealed class FrameMotion
    {
        internal double[] Values;
        internal double X, Y;
        internal bool Scale;
        internal List<string> Targets = new List<string>();
    }

    internal static class FrameGraph
    {
        internal static void Mark(Database db, Transaction tr, BlockTableRecord def)
        {
            var table = (RegAppTable)tr.GetObject(db.RegAppTableId, OpenMode.ForRead);
            foreach (var key in new[] { "AcDbBlockRepETag", "AcDbDynamicBlockGUID", "AcDbDynamicBlockTrueName" })
                if (!table.Has(key))
                {
                    if (!table.IsWriteEnabled)
                        table.UpgradeOpen();
                    var app = new RegAppTableRecord { Name = key };
                    table.Add(app);
                    tr.AddNewlyCreatedDBObject(app, true);
                }
            if (def.ExtensionDictionary.IsNull)
                def.CreateExtensionDictionary();
            int i = 0;
            foreach (ObjectId id in def)
            {
                var e = (Entity)tr.GetObject(id, OpenMode.ForWrite);
                using (var x = new ResultBuffer(new TypedValue(1001, "AcDbBlockRepETag"), new TypedValue(1070, (short)1),
                    new TypedValue(1071, i++), new TypedValue(1005, id.Handle.ToString())))
                    e.XData = x;
            }
            using (var x = new ResultBuffer(new TypedValue(1001, "AcDbBlockRepETag"), new TypedValue(1070, (short)1),
                new TypedValue(1071, i), new TypedValue(1001, "AcDbDynamicBlockGUID"), new TypedValue(1000, Guid.NewGuid().ToString("B").ToUpperInvariant()),
                new TypedValue(1001, "AcDbDynamicBlockTrueName"), new TypedValue(1000, def.Name)))
                def.XData = x;
        }

        internal static void Write(string input, string output, string dict, List<FrameParameter> parameters, List<FrameMotion> moves = null)
        {
            var utf = new UTF8Encoding(false, true);
            var lines = File.ReadAllLines(input, utf);
            int seed = Array.IndexOf(lines, "$HANDSEED") + 2;
            if (seed < 2 || lines[seed - 1].Trim() != "5")
                throw new InvalidDataException("缺少 DXF 句柄种子");
            long next = Convert.ToInt64(lines[seed].Trim(), 16);
            string Handle() => (next++).ToString("X");
            string graph = Handle(), guard = Handle();
            bool lookup = moves != null && moves.Count > 0;
            // A lookup owns nodes 0..4 and drives a hidden visibility parameter at 5.
            // A programmatically controlled parameter needs no grip or grip location nodes.
            int firstMotion = lookup ? 5 : 0;
            var indices = new int[parameters.Count];
            bool Interactive(int index) => parameters[index].Interactive && !(lookup && index == 0);
            for (int j = 0; j < parameters.Count; j++)
            {
                indices[j] = firstMotion;
                firstMotion += Interactive(j) ? 4 : 1;
            }
            var nodes = Enumerable.Range(0, firstMotion + (lookup ? 2 * moves.Count : 0)).Select(_ => Handle()).ToArray();
            var records = new List<string>();
            void Put(params object[] tags)
            {
                for (int j = 0; j < tags.Length; j += 2)
                {
                    records.Add(tags[j].ToString().PadLeft(3));
                    records.Add(Convert.ToString(tags[j + 1], CultureInfo.InvariantCulture));
                }
            }
            void Owned(string type, string handle, string subclass)
            {
                Put(0, type, 5, handle, 102, "{ACAD_REACTORS", 330, dict, 102, "}", 330, dict, 100, subclass);
            }
            Owned("ACAD_EVALUATION_GRAPH", graph, "AcDbEvalGraph");
            Put(96, nodes.Length, 97, nodes.Length);
            var edges = new List<int[]>();
            void Link(int from, int to, int count = 1, bool reverse = false)
            {
                edges.Add(new[] { from, to, count, reverse ? edges.Count + 1 : -1 });
                if (reverse)
                    edges.Add(new[] { to, from, count, edges.Count - 1 });
            }
            void Grip(int n)
            {
                Link(n + 1, n);
                Link(n, n + 2);
                Link(n, n + 3);
            }
            if (lookup) Grip(0);
            for (int j = 0; j < parameters.Count; j++)
                if (Interactive(j)) Grip(indices[j]);
            if (lookup)
            {
                for (int n = firstMotion; n < nodes.Length; n += 2)
                {
                    Link(n, n + 1, 2);
                    Link(n, 4, 1, true);
                }
                Link(5, 4, 1, true);
                Link(4, 0, 1, true);
            }
            var incoming = nodes.Select(_ => new List<int>()).ToArray();
            var outgoing = nodes.Select(_ => new List<int>()).ToArray();
            for (int i = 0; i < edges.Count; i++)
            {
                outgoing[edges[i][0]].Add(i);
                incoming[edges[i][1]].Add(i);
            }
            for (int i = 0; i < nodes.Length; i++)
            {
                Put(91, i, 93, 32, 95, i + 1, 360, nodes[i]);
                foreach (var list in new[] { incoming[i], outgoing[i] })
                    Put(92, list.Count == 0 ? -1 : list.First(), 92, list.Count == 0 ? -1 : list.Last());
            }
            for (int i = 0; i < edges.Count; i++)
            {
                var e = edges[i];
                Put(92, i, 93, e[3] < 0 ? 0 : 4, 94, e[2], 91, e[0], 91, e[1]);
                foreach (var list in new[] { incoming[e[1]], outgoing[e[0]] })
                {
                    int j = list.IndexOf(i);
                    Put(92, j == 0 ? -1 : list[j - 1], 92, j + 1 == list.Count ? -1 : list[j + 1]);
                }
                Put(92, e[3]);
            }
            void Node(int i, string kind) => Put(0, kind, 5, nodes[i], 330, graph, 100, "AcDbEvalExpr", 90, i + 1, 98, 33, 99, 248);
            void Element(string label) => Put(100, "AcDbBlockElement", 300, label, 98, 33, 99, 248, 1071, 0);
            void GripData(int i, FrameParameter p, bool table)
            {
                Node(i + 1, table ? "BLOCKLOOKUPGRIP" : "BLOCKVISIBILITYGRIP");
                Element("夹点");
                Put(100, "AcDbBlockGrip", 91, i + 3, 92, i + 4, 1010, p.X, 1020, p.Y, 1030, 0, 280, 0, 93, -1, 100, table ? "AcDbBlockLookUpGrip" : "AcDbBlockVisibilityGrip");
                for (int n = 2; n < 4; n++)
                {
                    Node(i + n, "BLOCKGRIPLOCATIONCOMPONENT");
                    Put(1, "", 70, 40, 140, 0, 100, "AcDbBlockGripExpr", 91, i + 1, 300, n == 2 ? "UpdatedX" : "UpdatedY");
                }
            }
            for (int j = 0; j < parameters.Count; j++)
            {
                int i = indices[j];
                bool driver = lookup && j == 0;
                bool hidden = !Interactive(j);
                var p = parameters[j];
                var members = p.States.Values.SelectMany(s => s).Distinct().ToList();
                Node(i, "BLOCKVISIBILITYPARAMETER");
                Element(p.Name);
                Put(100, "AcDbBlockParameter", 280, hidden ? 0 : 1, 281, 0, 100, "AcDbBlock1PtParameter", 1010, p.X, 1020, p.Y, 1030, 0,
                    93, hidden ? 0 : i + 2, 170, 0, 171, 0, 100, "AcDbBlockVisibilityParameter", 281, 1, 301, driver ? "外框" : p.Name, 302, "", 91, 0, 93, members.Count);
                foreach (var h in members)
                    Put(331, h);
                Put(92, p.States.Count);
                foreach (var pair in p.States)
                {
                    Put(303, pair.Key, 94, pair.Value.Count);
                    foreach (var h in pair.Value)
                        Put(332, h);
                    // Every visibility state must include the sheet selector. Otherwise a
                    // second visibility parameter masks the grip even when Show == true.
                    var acts = lookup ? new[] { 0, 1, 4 }.Concat(Enumerable.Range(firstMotion, nodes.Length - firstMotion)).ToArray()
                        : j != 0 && Interactive(0) ? new[] { 0, 1 } : new int[0];
                    Put(95, acts.Length);
                    foreach (int a in acts)
                        Put(333, nodes[a]);
                }
                if (!hidden)
                    GripData(i, p, false);
            }
            if (lookup)
            {
                var p = parameters[0];
                Node(0, "BLOCKLOOKUPPARAMETER");
                Element("查寻");
                Put(100, "AcDbBlockParameter", 280, 1, 281, 0, 100, "AcDbBlock1PtParameter", 1010, p.X, 1020, p.Y, 1030, 0,
                    93, 2, 170, 0, 171, 0, 100, "AcDbBlockLookUpParameter", 303, p.Name, 304, "", 94, 5);
                GripData(0, p, true);
                Node(4, "BLOCKLOOKUPACTION");
                Element("切换图幅");
                Put(100, "AcDbBlockAction", 70, 0, 71, 0, 1010, p.X, 1020, p.Y, 1030, 0, 100, "AcDbBlockLookupAction",
                    92, p.States.Count, 93, moves.Count + 2, 301, "");
                int row = 0;
                foreach (string label in p.States.Keys)
                {
                    foreach (var m in moves)
                        Put(302, m.Values[row]);
                    Put(302, label, 302, label);
                    row++;
                }
                for (int n = firstMotion; n < nodes.Length; n += 2)
                    Put(303, "", 94, n + 1, 95, 40, 96, 2, 282, 0, 305, "Custom", 281, 0, 304, "UpdatedDistance");
                Put(303, "", 94, 6, 95, 1, 96, 0, 282, 0, 305, "Custom", 281, 0, 304, "VisibilityState",
                    303, "", 94, 1, 95, 1, 96, 0, 282, 1, 305, "自定义", 281, 1, 304, "lookupString", 280, 1);
                for (int n = firstMotion; n < nodes.Length; n += 2)
                {
                    var m = moves[(n - firstMotion) / 2];
                    double x = m.Scale ? m.X : 0, y = m.Scale ? m.Y : 0;
                    Node(n, "BLOCKLINEARPARAMETER");
                    Element("距离" + n);
                    Put(100, "AcDbBlockParameter", 280, 0, 281, 0, 100, "AcDbBlock2PtParameter", 1010, x, 1020, y, 1030, 0,
                        1011, x + m.Values[0], 1021, y, 1031, 0, 170, 4, 91, 0, 91, 0, 91, 0, 91, 0, 171, 0, 172, 0, 173, 0, 174, 0, 177, 0,
                        100, "AcDbBlockLinearParameter", 305, "距离" + n, 306, "", 140, 0, 307, "", 96, 0, 141, 0, 142, 0, 143, 0, 175, 0);
                    Node(n + 1, m.Scale ? "BLOCKSCALEACTION" : "BLOCKMOVEACTION");
                    Element("联动" + n);
                    Put(100, "AcDbBlockAction", 70, 0, 71, m.Targets.Count);
                    foreach (var h in m.Targets)
                        Put(330, h);
                    Put(1010, 0, 1020, 0, 1030, 0);
                    if (m.Scale)
                        Put(100, "AcDbBlockActionWithBasePt", 92, n + 1, 93, n + 1, 301, "UpdatedBaseX", 302, "UpdatedBaseY",
                        1011, x, 1021, y, 1031, 0, 280, 0, 1012, 0, 1022, 0, 1032, 0, 100, "AcDbBlockScaleAction", 94, n + 1, 95, n + 1, 96, n + 1, 303, "Scale", 304, "XScale", 305, "YScale");
                    else
                        Put(100, "AcDbBlockMoveAction", 92, n + 1, 301, "EndXDelta", 93, n + 1, 302, "EndYDelta", 140, Math.Sqrt(m.X * m.X + m.Y * m.Y), 141, Math.Atan2(m.Y, m.X), 280, 0);
                }
            }
            Owned("ACDB_DYNAMICBLOCKPURGEPREVENTER_VERSION", guard, "AcDbDynamicBlockPurgePreventer");
            Put(70, 1);
            lines[seed] = next.ToString("X");
            bool found = false, objects = false, inserted = false;
            using (var file = new StreamWriter(output, false, utf))
            {
                for (int j = 0; j < lines.Length; j += 2)
                {
                    string code = lines[j].Trim(), value = lines[j + 1];
                    if (code == "2" && value == "OBJECTS")
                        objects = true;
                    if (objects && code == "0" && value == "ENDSEC")
                    {
                        foreach (var l in records)
                            file.WriteLine(l);
                        objects = false;
                        inserted = true;
                    }
                    file.WriteLine(lines[j]);
                    file.WriteLine(value);
                    if (objects && code == "0" && value == "DICTIONARY" && lines[j + 3].Trim() == dict)
                    {
                        while (lines[j + 2].Trim() != "0")
                        {
                            file.WriteLine(lines[j + 2]);
                            file.WriteLine(lines[j + 3]);
                            j += 2;
                        }
                        file.WriteLine("  3\r\nACAD_ENHANCEDBLOCK\r\n360\r\n" + graph + "\r\n  3\r\nAcDbDynamicBlockRoundTripPurgePreventer\r\n360\r\n" + guard);
                        found = true;
                    }
                }
            }
            if (!found || !inserted)
                throw new InvalidDataException("动态块扩展字典不完整。");
        }
    }
}
