using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.EditorInput;
using Autodesk.AutoCAD.Geometry;
using Autodesk.AutoCAD.Runtime;
using Application = Autodesk.AutoCAD.ApplicationServices.Application;

namespace XYDSignTool
{
    public class CdrSimplifyCommands
    {
        private const double DefaultTolerance = .01;

        [CommandMethod("XYD_CDRSIMPLIFY", CommandFlags.UsePickSet | CommandFlags.NoBlockEditor)]
        public void SimplifyCurves()
        {
            var doc = Application.DocumentManager.MdiActiveDocument;
            if (doc == null) return;

            var editor = doc.Editor;
            double tolerance = DefaultTolerance;
            bool canceled = false;
            var selection = editor.SelectImplied();
            if (selection.Status != PromptStatus.OK)
            {
                var options = new PromptSelectionOptions
                {
                    MessageForAdding = "\n选择待简化的 PL、短直线或样条，回车处理 [设置偏差(T)]："
                };
                options.Keywords.Add("Tolerance", "T", "设置偏差(T)");
                options.KeywordInput += (sender, args) =>
                {
                    if (args.Input != "Tolerance") return;
                    var prompt = new PromptDoubleOptions("\n最大偏差（图纸单位，回车使用 " + tolerance.ToString("G", CultureInfo.InvariantCulture) + "）")
                    {
                        AllowNone = true,
                        AllowNegative = false,
                        AllowZero = false
                    };
                    var value = editor.GetDouble(prompt);
                    if (value.Status == PromptStatus.OK && !double.IsInfinity(value.Value) && !double.IsNaN(value.Value))
                        tolerance = value.Value;
                    else if (value.Status == PromptStatus.Cancel)
                        canceled = true;
                };
                selection = editor.GetSelection(options);
            }

            var ids = CurveEditSelection.Ids(selection);
            if (canceled || ids.Length == 0) return;

            var skipped = new List<KeyValuePair<ObjectId, string>>();
            var lines = new List<LineSegmentInput>();
            var other = new List<ObjectId>();
            var endpoints = new Dictionary<Point3d, int>();
            var curveEnds = new HashSet<Point3d>();

            using (var tr = doc.Database.TransactionManager.StartTransaction())
                foreach (var id in ids)
                {
                    try
                    {
                        var entity = (Entity)tr.GetObject(id, OpenMode.ForRead);
                        if (!(entity is Line line))
                        {
                            if (entity is Curve curve && !(curve is Ray || curve is Xline) && !curve.Closed)
                            {
                                curveEnds.Add(curve.StartPoint);
                                curveEnds.Add(curve.EndPoint);
                            }
                            other.Add(id);
                            continue;
                        }

                        CountEndpoint(endpoints, line.StartPoint);
                        CountEndpoint(endpoints, line.EndPoint);
                        CurveEditSelection.RequireEditable(line, tr);
                        CurveEditSelection.RequireReplaceable(line);
                        lines.Add(LineToPolylineService.Read(line, tr, tolerance));
                    }
                    catch (System.Exception ex) { skipped.Add(new KeyValuePair<ObjectId, string>(id, ex.Message)); }
                }

            int changed = 0, before = 0, after = 0;
            foreach (var id in other)
            {
                try
                {
                    using (var tr = doc.Database.TransactionManager.StartTransaction())
                    {
                        var source = (Entity)tr.GetObject(id, OpenMode.ForRead);
                        var owner = CurveEditSelection.RequireEditable(source, tr);
                        var spline = source as Spline;
                        var light = source as Polyline;
                        var legacy = source as Polyline2d;
                        if (light == null && spline == null && (legacy == null || legacy.PolyType != Poly2dType.SimplePoly))
                            throw new InvalidOperationException("只支持简单二维 PL、连续短直线及平面样条");
                        if (spline != null && !spline.IsPlanar)
                            throw new InvalidOperationException("样条位于三维空间");
                        if (light == null) CurveEditSelection.RequireReplaceable(source);

                        double budget = spline == null ? tolerance : tolerance / 2;
                        if (budget <= 0) throw new InvalidOperationException("指定的偏差过小");
                        var input = LineToPolylineService.Read((Curve)source, tr, budget, false);
                        if (spline != null)
                            using (var plane = spline.GetPlane())
                                input.Normal = plane.Normal;
                        var path = CdrCurveSimplifier.ToPath(input);
                        int originalCount = spline == null ? path.Points.Count :
                            (spline.NumFitPoints > 0 ? spline.NumFitPoints : spline.NumControlPoints);
                        var kept = CdrCurveSimplifier.SelectVertices(path, budget, endpoints, curveEnds);
                        if (kept.Count >= originalCount)
                        {
                            skipped.Add(new KeyValuePair<ObjectId, string>(id, "指定偏差内无需简化"));
                            continue;
                        }

                        using (var output = CdrCurveSimplifier.CreateVerified(path, kept))
                        {
                            if (light != null)
                            {
                                light.UpgradeOpen();
                                var retained = new HashSet<int>(kept);
                                for (int i = light.NumberOfVertices - 1; i >= 0; i--)
                                    if (!retained.Contains(i)) light.RemoveVertexAt(i);
                            }
                            else
                            {
                                CurveEditSelection.Append(owner, tr, source, output, true);
                                CurveEditSelection.PlaceAtSource(owner, tr, source, new ObjectIdCollection { output.ObjectId });
                                source.UpgradeOpen();
                                source.Erase();
                            }
                        }
                        tr.Commit();
                        changed++;
                        before += originalCount;
                        after += kept.Count;
                    }
                }
                catch (System.Exception ex) { skipped.Add(new KeyValuePair<ObjectId, string>(id, ex.Message)); }
            }

            var junctions = new HashSet<Point3d>(endpoints.Where(pair => pair.Value > 2).Select(pair => pair.Key));
            junctions.UnionWith(curveEnds);
            foreach (var path in LineToPolylineService.Build(lines, 0, junctions))
            {
                if (path.Originals.Count < 2)
                {
                    skipped.Add(new KeyValuePair<ObjectId, string>(path.Originals[0], "直线没有可合并的同属性相邻短线"));
                    continue;
                }

                try
                {
                    var kept = CdrCurveSimplifier.SelectVertices(path, tolerance, null, curveEnds);
                    using (var tr = doc.Database.TransactionManager.StartTransaction())
                    using (var output = CdrCurveSimplifier.CreateVerified(path, kept))
                    {
                        var anchor = (Line)tr.GetObject(path.Originals[0], OpenMode.ForRead);
                        var owner = CurveEditSelection.RequireEditable(anchor, tr);
                        CurveEditSelection.Append(owner, tr, anchor, output, true);
                        CurveEditSelection.PlaceAtSource(owner, tr, anchor, new ObjectIdCollection { output.ObjectId });

                        foreach (var id in path.Originals)
                            tr.GetObject(id, OpenMode.ForWrite).Erase();

                        tr.Commit();
                        changed += path.Originals.Count;
                        before += path.Points.Count;
                        after += kept.Count;
                    }
                }
                catch (System.Exception ex)
                {
                    foreach (var id in path.Originals) skipped.Add(new KeyValuePair<ObjectId, string>(id, ex.Message));
                }
            }

            editor.WriteMessage("\nCDR 曲线简化处理 " + changed + " 个源对象，路径点数 " + before + " → " + after +
                "，最大偏差 " + tolerance.ToString("G", CultureInfo.InvariantCulture) + " 图纸单位。");
            CurveEditSelection.ReportSkipped(editor, skipped);
        }

        private static void CountEndpoint(Dictionary<Point3d, int> counts, Point3d point)
        {
            counts.TryGetValue(point, out int count);
            counts[point] = count + 1;
        }
    }

    internal static class CdrCurveSimplifier
    {
        private const double PointTolerance = 1e-10;
        private const double CornerCosine = .7071067811865476;
        private const int MaxIntersectionCandidates = 2000000;

        internal static PolylinePath ToPath(LineSegmentInput input)
        {
            var path = new PolylinePath
            {
                Closed = input.Closed,
                Normal = input.Normal,
                Plinegen = input.Plinegen,
                Thickness = input.Thickness
            };
            path.Points.AddRange(input.Pieces.Select(piece => piece.Start));
            if (!input.Closed) path.Points.Add(input.Pieces.Last().End);
            path.Pieces.AddRange(input.Pieces);
            return path;
        }

        private static bool FormsLoop(PolylinePath path) => path.Closed ||
            path.Points.Count > 2 && path.Points[0].DistanceTo(path.Points.Last()) == 0;

        internal static List<int> SelectVertices(PolylinePath path, double tolerance,
            Dictionary<Point3d, int> lineEnds, HashSet<Point3d> curveEnds)
        {
            int count = path.Points.Count;
            if (count < 2)
                throw new InvalidOperationException("曲线没有足够的有效顶点");
            var points = path.Closed ? path.Points.Concat(new[] { path.Points[0] }).ToArray() : path.Points.ToArray();
            var keep = new bool[points.Length];
            keep[0] = keep[keep.Length - 1] = true;

            for (int i = 0; i < path.Pieces.Count; i++)
            {
                var piece = path.Pieces[i];
                if (piece.Bulge != 0 || piece.StartWidth != 0 || piece.EndWidth != 0)
                    keep[i] = keep[i + 1] = true;
            }
            for (int i = 1; i < points.Length - 1; i++)
            {
                var previous = points[i] - points[i - 1];
                var next = points[i + 1] - points[i];
                if ((lineEnds != null && lineEnds.ContainsKey(points[i])) || curveEnds.Contains(points[i]) ||
                    (previous.Length > PointTolerance && next.Length > PointTolerance &&
                     previous.DotProduct(next) < CornerCosine * previous.Length * next.Length))
                    keep[i] = true;
            }

            int last = points.Length - 1;
            if (FormsLoop(path) && path.Pieces.All(piece => piece.Bulge == 0) && last >= 3)
            {
                // Split the ring into open intervals with a nondegenerate triangle of anchors.
                int opposite = 1;
                for (int i = 2; i < last; i++)
                    if (points[i].DistanceTo(points[0]) > points[opposite].DistanceTo(points[0])) opposite = i;
                int third = opposite == 1 ? 2 : 1;
                for (int i = 1; i < last; i++)
                    if (i != opposite && DistanceToSegment(points[i], points[0], points[opposite]) >
                        DistanceToSegment(points[third], points[0], points[opposite])) third = i;
                keep[opposite] = keep[third] = true;
            }

            int start = 0;
            for (int end = 1; end < keep.Length; end++)
                if (keep[end])
                {
                    KeepWithinTolerance(points, keep, start, end, tolerance);
                    start = end;
                }

            return Enumerable.Range(0, count).Where(i => keep[i]).ToList();
        }

        private static void KeepWithinTolerance(Point3d[] points, bool[] keep, int start, int end, double tolerance)
        {
            var intervals = new Stack<(int Start, int End)>();
            intervals.Push((start, end));
            while (intervals.Count != 0)
            {
                var interval = intervals.Pop();
                double farthest = tolerance;
                int index = -1;
                for (int i = interval.Start + 1; i < interval.End; i++)
                {
                    double deviation = DistanceToSegment(points[i], points[interval.Start], points[interval.End]);
                    if (deviation > farthest)
                    {
                        farthest = deviation;
                        index = i;
                    }
                }
                if (index < 0) continue;
                keep[index] = true;
                intervals.Push((index, interval.End));
                intervals.Push((interval.Start, index));
            }
        }

        private static double DistanceToSegment(Point3d point, Point3d start, Point3d end)
        {
            var delta = end - start;
            var span = delta.LengthSqrd;
            double fraction = span == 0 ? 0 : Math.Max(0, Math.Min(1, (point - start).DotProduct(delta) / span));
            return point.DistanceTo(start + delta * fraction);
        }

        internal static Polyline CreateVerified(PolylinePath original, List<int> kept)
        {
            if (kept.Count < 2)
                throw new InvalidOperationException("简化后曲线退化");

            var draft = new PolylinePath
            {
                Closed = original.Closed,
                Normal = original.Normal,
                Plinegen = original.Plinegen,
                Thickness = original.Thickness
            };
            draft.Points.AddRange(kept.Select(i => original.Points[i]));
            for (int i = 0; i < kept.Count - (original.Closed ? 0 : 1); i++)
            {
                int start = kept[i], end = i + 1 == kept.Count ? original.Points.Count : kept[i + 1];
                draft.Pieces.Add(end == start + 1 ? original.Pieces[start] : new PolylinePiece
                {
                    Start = original.Points[start],
                    End = original.Points[end % original.Points.Count],
                    Normal = original.Normal ?? Vector3d.ZAxis
                });
            }

            if (!LineToPolylineService.TryPlane(original, original.Normal, out var normal))
                throw new InvalidOperationException("路径不共面");
            var toPlane = Matrix3d.WorldToPlane(normal);
            var basis = original.Points[0].TransformBy(toPlane);
            bool loop = FormsLoop(original);
            using (var source = CreateForValidation(original, toPlane, basis, loop))
            using (var result = CreateForValidation(draft, toPlane, basis, loop))
            {
                int minimum = loop && draft.Pieces.All(piece => piece.Bulge == 0) ? 3 : 2;
                if (result.NumberOfVertices < minimum)
                    throw new InvalidOperationException("简化后曲线退化");
                if (loop && (Math.Abs(result.Area) <= PointTolerance * PointTolerance ||
                    Math.Sign(SignedArea(source)) != Math.Sign(SignedArea(result))))
                    throw new InvalidOperationException("简化会使闭合轮廓退化或反向");
                if (!IsSimple(source) || !IsSimple(result))
                    throw new InvalidOperationException("路径含自交或重叠，简化结果未应用");
            }
            return (Polyline)LineToPolylineService.Create(draft, normal);
        }

        private static Polyline CreateForValidation(PolylinePath path, Matrix3d toPlane, Point3d basis, bool loop)
        {
            // Some imports encode closure by repeating the first point on an open PL.
            // Treat that seam as adjacent during validation and retain the original Closed flag.
            var result = new Polyline(path.Points.Count) { Closed = loop };
            var normal = Vector3d.ZAxis.TransformBy(toPlane.Inverse());
            foreach (var piece in path.Pieces.Where(piece => piece.Bulge != 0 || piece.Start.DistanceTo(piece.End) > PointTolerance))
            {
                var start = piece.Start.TransformBy(toPlane) - basis;
                double bulge = piece.Normal.DotProduct(normal) < 0 ? -piece.Bulge : piece.Bulge;
                result.AddVertexAt(result.NumberOfVertices, new Point2d(start.X, start.Y), bulge, 0, 0);
            }
            if (!loop)
            {
                var end = path.Points.Last().TransformBy(toPlane) - basis;
                result.AddVertexAt(result.NumberOfVertices, new Point2d(end.X, end.Y), 0, 0, 0);
            }
            return result;
        }

        private static double SignedArea(Polyline path)
        {
            double area = 0;
            for (int i = 0; i < path.NumberOfVertices; i++)
            {
                var start = path.GetPoint2dAt(i);
                var end = path.GetPoint2dAt((i + 1) % path.NumberOfVertices);
                area += (start.X * end.Y - start.Y * end.X) / 2;
                double bulge = path.GetBulgeAt(i);
                if (bulge == 0) continue;

                double sweep = 4 * Math.Atan(bulge);
                using (var arc = path.GetArcSegment2dAt(i))
                    area += arc.Radius * arc.Radius * (sweep - Math.Sin(sweep)) / 2;
            }
            return area;
        }

        private struct Bounds
        {
            internal int Index;
            internal double MinX, MaxX, MinY, MaxY;
        }

        private static bool IsSimple(Polyline polyline)
        {
            int vertices = polyline.NumberOfVertices;
            int count = vertices - (polyline.Closed ? 0 : 1);
            var edges = new List<Bounds>(count);
            for (int i = 0; i < count; i++)
            {
                var start = polyline.GetPoint2dAt(i);
                var end = polyline.GetPoint2dAt((i + 1) % vertices);
                var bounds = new Bounds
                {
                    Index = i,
                    MinX = Math.Min(start.X, end.X), MaxX = Math.Max(start.X, end.X),
                    MinY = Math.Min(start.Y, end.Y), MaxY = Math.Max(start.Y, end.Y)
                };
                if (polyline.GetBulgeAt(i) != 0)
                    using (var arc = polyline.GetArcSegment2dAt(i))
                    {
                        bounds.MinX = arc.Center.X - arc.Radius;
                        bounds.MaxX = arc.Center.X + arc.Radius;
                        bounds.MinY = arc.Center.Y - arc.Radius;
                        bounds.MaxY = arc.Center.Y + arc.Radius;
                    }
                edges.Add(bounds);
            }

            // Sweep along the wider axis to avoid testing all pairs on dense straight runs.
            bool sweepX = edges.Max(edge => edge.MaxX) - edges.Min(edge => edge.MinX) >=
                edges.Max(edge => edge.MaxY) - edges.Min(edge => edge.MinY);
            var sorted = edges.OrderBy(edge => sweepX ? edge.MinX : edge.MinY).ToArray();
            int checkedPairs = 0;
            for (int i = 0; i < count; i++)
                for (int j = i + 1; j < count; j++)
                {
                    var a = sorted[i];
                    var b = sorted[j];
                    if (sweepX ? b.MinX > a.MaxX + PointTolerance : b.MinY > a.MaxY + PointTolerance) break;
                    if (++checkedPairs > MaxIntersectionCandidates)
                        throw new InvalidOperationException("曲线过于复杂，无法安全检查交点");
                    if (a.MinX > b.MaxX + PointTolerance || b.MinX > a.MaxX + PointTolerance ||
                        a.MinY > b.MaxY + PointTolerance || b.MinY > a.MaxY + PointTolerance) continue;

                    bool firstJoinsSecond = (a.Index + 1) % vertices == b.Index;
                    bool secondJoinsFirst = (b.Index + 1) % vertices == a.Index;
                    using (var first = Segment(polyline, a.Index))
                    using (var second = Segment(polyline, b.Index))
                    using (var intersection = new CurveCurveIntersector2d(first, second))
                    {
                        if (intersection.OverlapCount != 0) return false;
                        for (int k = 0; k < intersection.NumberOfIntersectionPoints; k++)
                        {
                            var point = intersection.GetIntersectionPoint(k);
                            if (firstJoinsSecond && (polyline.GetPoint2dAt(b.Index) - point).Length <= PointTolerance) continue;
                            if (secondJoinsFirst && (polyline.GetPoint2dAt(a.Index) - point).Length <= PointTolerance) continue;
                            return false;
                        }
                    }
                }
            return true;
        }

        private static Curve2d Segment(Polyline path, int index) => path.GetBulgeAt(index) == 0
            ? (Curve2d)path.GetLineSegment2dAt(index)
            : path.GetArcSegment2dAt(index);
    }
}
