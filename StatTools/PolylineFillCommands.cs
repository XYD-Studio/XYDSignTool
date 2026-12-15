using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.EditorInput;
using Autodesk.AutoCAD.Geometry;
using Autodesk.AutoCAD.Runtime;
using Application = Autodesk.AutoCAD.ApplicationServices.Application;

namespace XYDSignTool
{
    public class PolylineFillCommands
    {
        [CommandMethod("XYD_PL2HATCH", CommandFlags.UsePickSet | CommandFlags.NoBlockEditor)]
        public void ConvertToFill()
        {
            var doc = Application.DocumentManager.MdiActiveDocument;
            if (doc == null) return;
            var editor = doc.Editor;
            var selection = editor.SelectImplied();
            if (selection.Status != PromptStatus.OK)
                selection = editor.GetSelection(new PromptSelectionOptions { MessageForAdding = "\n选择带宽 PL（点选/框选，回车完成）：" });

            var ids = CurveEditSelection.Ids(selection);
            if (ids.Length == 0) return;

            var border = new PromptKeywordOptions("\n选择输出 [添加边线(B)/仅填充(N)] <仅填充>：") { AllowNone = true, AppendKeywordsToMessage = false };
            border.Keywords.Add("Border", "B", "添加边线(B)");
            border.Keywords.Add("None", "N", "仅填充(N)");
            border.Keywords.Default = "None";
            var result = editor.GetKeywords(border);
            if (result.Status != PromptStatus.OK && result.Status != PromptStatus.None) return;

            bool addBorder = result.StringResult == "Border";
            int converted = 0, hatches = 0, borders = 0;
            var skipped = new List<KeyValuePair<ObjectId, string>>();
            foreach (var id in ids)
            {
                try
                {
                    using (var tr = doc.Database.TransactionManager.StartTransaction())
                    {
                        var source = (Entity)tr.GetObject(id, OpenMode.ForRead);
                        var old = source as Polyline2d;
                        if (!(source is Polyline) && (old == null || old.PolyType != Poly2dType.SimplePoly))
                            throw new InvalidOperationException("只支持轻量或旧式简单二维 PL");
                        var owner = CurveEditSelection.RequireEditable(source, tr);
                        CurveEditSelection.RequireReplaceable(source);
                        var input = LineToPolylineService.Read((Curve)source, tr, PolylineFillGeometry.FitError, false);
                        if (input.Thickness != 0) throw new InvalidOperationException("PL 带三维厚度");
                        var shape = PolylineFillGeometry.Create(input);
                        var outputs = new ObjectIdCollection();
                        foreach (var outer in shape.Loops.Where(loop => loop.Depth % 2 == 0))
                        {
                            using (var hatch = new Hatch { Normal = shape.Normal, Elevation = shape.Elevation })
                            {
                                CurveEditSelection.Append(owner, tr, source, hatch, true);
                                hatch.SetHatchPattern(HatchPatternType.PreDefined, "SOLID");
                                hatch.HatchStyle = HatchStyle.Normal;
                                hatch.Associative = false;
                                shape.AppendLoop(hatch, outer, true);
                                foreach (var hole in shape.Loops.Where(loop => loop.Parent == outer))
                                    shape.AppendLoop(hatch, hole, false);
                                hatch.EvaluateHatch(true);
                                outputs.Add(hatch.ObjectId);
                            }
                        }
                        int fillCount = outputs.Count;
                        if (fillCount == 0) throw new InvalidOperationException("没有生成有效填充");

                        if (addBorder)
                            foreach (var loop in shape.Loops)
                                using (var outline = shape.CreateOutline(loop))
                                {
                                    CurveEditSelection.Append(owner, tr, source, outline, false);
                                    outputs.Add(outline.ObjectId);
                                }

                        CurveEditSelection.PlaceAtSource(owner, tr, source, outputs);
                        source.UpgradeOpen();
                        source.Erase();
                        tr.Commit();
                        converted++;
                        hatches += fillCount;
                        borders += outputs.Count - fillCount;
                    }
                }
                catch (System.Exception ex)
                {
                    skipped.Add(new KeyValuePair<ObjectId, string>(id, ex.Message));
                }
            }
            editor.WriteMessage("\n已转换 " + converted + " 条 PL，生成 " + hatches + " 个实心填充和 " + borders + " 条边线。");
            CurveEditSelection.ReportSkipped(editor, skipped);
        }
    }

    internal static class PolylineFillGeometry
    {
        internal const double FitError = .01;
        private const double JoinTolerance = 1e-8;
        private const double RegionEdgeTolerance = FitError * .01;
        private const int MaxEdges = 100000;

        internal sealed class Loop
        {
            internal PolylinePath Path;
            internal Loop Parent;
            internal int Depth;
        }

        internal sealed class Shape
        {
            internal Vector3d Normal;
            internal double Elevation;
            internal Vector2d Offset;
            internal List<Loop> Loops;

            internal void AppendLoop(Hatch hatch, Loop loop, bool outer)
            {
                var points = new Point2dCollection();
                var bulges = new DoubleCollection();
                foreach (var piece in loop.Path.Pieces)
                {
                    points.Add(ToPoint2d(piece.Start) + Offset);
                    bulges.Add(piece.Bulge);
                }
                // Hatch stores an explicit closing point for a vertex/bulge loop.
                points.Add(points[0]);
                bulges.Add(0);
                var type = outer ? HatchLoopTypes.External : HatchLoopTypes.Default;
                hatch.AppendLoop(type, points, bulges);
            }

            internal Polyline CreateOutline(Loop loop)
            {
                var outline = new Polyline(loop.Path.Pieces.Count) { Closed = true, Normal = Normal, Elevation = Elevation };
                foreach (var piece in loop.Path.Pieces)
                    outline.AddVertexAt(outline.NumberOfVertices, ToPoint2d(piece.Start) + Offset, piece.Bulge, 0, 0);
                return outline;
            }
        }

        private sealed class StrokeSegment
        {
            internal Point2d Start;
            internal Point2d End;
            internal double Bulge;
            internal double StartHalf;
            internal double EndHalf;
            internal Vector2d? StartCapNormal;
            internal Vector2d? EndCapNormal;
            internal double Sweep => 4 * Math.Atan(Bulge);
            internal Vector2d Direction => (End - Start).GetNormal();
            internal Vector2d StartTangent => Direction.RotateBy(-Sweep / 2);
            internal Vector2d EndTangent => Direction.RotateBy(Sweep / 2);
            internal bool HasWidth => StartHalf > 0 || EndHalf > 0;
        }

        private static Point2d ToPoint2d(Point3d point) => new Point2d(point.X, point.Y);
        private static Vector2d Left(Vector2d direction) => new Vector2d(-direction.Y, direction.X);

        internal static Shape Create(LineSegmentInput input)
        {
            var normal = input.Normal.Value.GetNormal();
            var toPlane = Matrix3d.WorldToPlane(normal);
            var origin = input.Start.TransformBy(toPlane);
            var offset = new Vector2d(origin.X, origin.Y);
            var segments = input.Pieces.Select(piece => new StrokeSegment
            {
                Start = ToPoint2d(piece.Start.TransformBy(toPlane)) - offset,
                End = ToPoint2d(piece.End.TransformBy(toPlane)) - offset,
                Bulge = piece.Bulge,
                StartHalf = piece.StartWidth / 2,
                EndHalf = piece.EndWidth / 2
            }).Where(segment => (segment.Start - segment.End).Length > JoinTolerance).ToArray();
            if (!segments.Any(segment => segment.HasWidth))
                throw new InvalidOperationException("PL 没有有效的非零几何宽度");

            for (int i = 0; i < segments.Length - (input.Closed ? 0 : 1); i++)
                AlignTangentCaps(segments[i], segments[(i + 1) % segments.Length]);

            var regions = new List<Region>();
            try
            {
                int edgeCount = 0;
                foreach (var segment in segments.Where(segment => segment.HasWidth))
                    foreach (var strip in SegmentStrips(segment))
                    {
                        edgeCount += strip.Count;
                        if (edgeCount > MaxEdges) throw new InvalidOperationException("带宽轮廓的边数超过 100000");
                        regions.Add(CreateRegion(strip));
                    }

                for (int i = 0; i < segments.Length - (input.Closed ? 0 : 1); i++)
                {
                    var before = segments[i];
                    var after = segments[(i + 1) % segments.Length];
                    if (before.EndHalf == 0 || after.StartHalf == 0 || (before.End - after.Start).Length > JoinTolerance)
                        continue;
                    // AutoCAD uses a bevel at ordinary straight-segment corners.
                    // Non-tangent arcs and nearly reversing corners keep their end faces.
                    if (before.Bulge != 0 || after.Bulge != 0 || after.StartCapNormal.HasValue ||
                        before.Direction.DotProduct(after.Direction) < -.866025403784)
                        continue;
                    double turn = before.EndTangent.X * after.StartTangent.Y - before.EndTangent.Y * after.StartTangent.X;
                    if (Math.Abs(turn) <= JoinTolerance) continue;
                    double outside = -Math.Sign(turn);
                    edgeCount += 3;
                    if (edgeCount > MaxEdges) throw new InvalidOperationException("带宽轮廓的边数超过 100000");
                    regions.Add(CreateRegion(StraightLoop(
                        before.End, before.End + Left(before.EndTangent) * (outside * before.EndHalf),
                        after.Start + Left(after.StartTangent) * (outside * after.StartHalf))));
                }

                for (int stride = 1; stride < regions.Count; stride *= 2)
                    for (int i = 0; i + stride < regions.Count; i += 2 * stride)
                        regions[i].BooleanOperation(BooleanOperationType.BoolUnite, regions[i + stride]);

                return new Shape { Normal = normal, Elevation = origin.Z, Offset = offset, Loops = ReadLoops(regions[0]) };
            }
            finally
            {
                foreach (var region in regions) region.Dispose();
            }
        }

        private static void AlignTangentCaps(StrokeSegment before, StrokeSegment after)
        {
            if (before.Bulge != 0 && after.Bulge != 0 ||
                (before.End - after.Start).Length > JoinTolerance)
                return;

            double tangentDifference = (before.EndTangent - after.StartTangent).Length;
            double rimDisplacement = tangentDifference * Math.Max(before.EndHalf, after.StartHalf);
            if (tangentDifference > 1e-6 || rimDisplacement > RegionEdgeTolerance)
                return;

            // A minute tangent mismatch creates a sliver when ACIS unites the
            // two strips. Align the straight cap to the arc and keep the arc exact.
            if (after.Bulge != 0)
                before.EndCapNormal = Left(after.StartTangent);
            else
                after.StartCapNormal = Left(before.EndTangent);
        }

        private static IEnumerable<List<BulgeVertex>> SegmentStrips(StrokeSegment segment)
        {
            if (segment.Bulge == 0)
            {
                var perpendicular = Left(segment.Direction);
                var startOffset = (segment.StartCapNormal ?? perpendicular) * segment.StartHalf;
                var endOffset = (segment.EndCapNormal ?? perpendicular) * segment.EndHalf;
                yield return StraightLoop(segment.Start + startOffset, segment.End + endOffset,
                    segment.End - endOffset, segment.Start - startOffset);
                yield break;
            }

            var chord = segment.End - segment.Start;
            double bulge = segment.Bulge;
            var center = segment.Start + chord * .5 + Left(segment.Direction) * (chord.Length * (1 / bulge - bulge) / 4);
            var radial = segment.Start - center;
            double radius = radial.Length;
            double sweep = segment.Sweep;
            double startInner = radius - segment.StartHalf, endInner = radius - segment.EndHalf;
            var breaks = new List<double> { 0, 1 };
            if ((startInner < 0 && endInner > 0) || (startInner > 0 && endInner < 0))
                breaks.Insert(1, startInner / (startInner - endInner));

            for (int part = 1; part < breaks.Count; part++)
            {
                double a = breaks[part - 1], b = breaks[part];
                double h0 = segment.StartHalf + (segment.EndHalf - segment.StartHalf) * a;
                double h1 = segment.StartHalf + (segment.EndHalf - segment.StartHalf) * b;
                var direction = radial.GetNormal().RotateBy(a * sweep);
                double span = (b - a) * sweep;
                yield return PolarStrip(center, direction, span, radius + h0, radius + h1,
                    Math.Max(0, radius - h0), Math.Max(0, radius - h1));
                if (h0 - radius > JoinTolerance || h1 - radius > JoinTolerance)
                    yield return PolarStrip(center, -direction, span, Math.Max(0, h0 - radius), Math.Max(0, h1 - radius), 0, 0);
            }
        }

        private static List<BulgeVertex> PolarStrip(Point2d center, Vector2d direction, double sweep,
            double outerStart, double outerEnd, double innerStart, double innerEnd)
        {
            var finish = direction.RotateBy(sweep);
            if (outerStart == outerEnd && innerStart == innerEnd)
            {
                double bulge = Math.Tan(sweep / 4);
                return new List<BulgeVertex>
                {
                    new BulgeVertex(center + direction * outerStart, bulge),
                    new BulgeVertex(center + finish * outerEnd, 0),
                    new BulgeVertex(center + finish * innerEnd, innerEnd == 0 ? 0 : -bulge),
                    new BulgeVertex(center + direction * innerStart, 0)
                };
            }

            // A radial edge is r(t) times a rotating unit vector, with r linear in t.
            // Bound its second derivative to limit the error of chord interpolation.
            double maxRadius = Math.Max(outerStart, outerEnd);
            double radiusChange = Math.Max(Math.Abs(outerEnd - outerStart), Math.Abs(innerEnd - innerStart));
            double derivative = sweep * sweep * maxRadius + 2 * Math.Abs(sweep) * radiusChange;
            double required = Math.Ceiling(Math.Sqrt(derivative / (8 * FitError)));
            if (double.IsNaN(required) || required > MaxEdges / 2 - 1)
                throw new InvalidOperationException("变宽圆弧需要过多边界点");
            int count = Math.Max(2, (int)required);
            var vertices = new List<BulgeVertex>(2 * (count + 1));
            for (int i = 0; i <= count; i++)
            {
                double t = (double)i / count;
                vertices.Add(new BulgeVertex(center + direction.RotateBy(t * sweep) * (outerStart + t * (outerEnd - outerStart)), 0));
            }
            for (int i = count; i >= 0; i--)
            {
                double t = (double)i / count;
                vertices.Add(new BulgeVertex(center + direction.RotateBy(t * sweep) * (innerStart + t * (innerEnd - innerStart)), 0));
            }
            return vertices;
        }

        private struct BulgeVertex
        {
            internal readonly Point2d Point;
            internal readonly double Bulge;

            internal BulgeVertex(Point2d point, double bulge)
            {
                Point = point;
                Bulge = bulge;
            }
        }

        private static List<BulgeVertex> StraightLoop(params Point2d[] points) =>
            points.Select(point => new BulgeVertex(point, 0)).ToList();

        private static Region CreateRegion(List<BulgeVertex> loop)
        {
            using (var polyline = new Polyline(loop.Count) { Closed = true })
            {
                for (int i = 0; i < loop.Count; i++)
                    if ((loop[i].Point - loop[(i + 1) % loop.Count].Point).Length > JoinTolerance)
                        polyline.AddVertexAt(polyline.NumberOfVertices, loop[i].Point, loop[i].Bulge, 0, 0);
                return CreateRegion(polyline);
            }
        }

        private static Region CreateRegion(Polyline polyline)
        {
            var regions = Region.CreateFromCurves(new DBObjectCollection { polyline });
            if (regions.Count == 1 && regions[0] is Region result)
                return result;

            foreach (DBObject region in regions) region.Dispose();
            throw new InvalidOperationException("无法构造有效的带宽轮廓");
        }

        private static void ReadEdges(Region region, List<LineSegmentInput> input)
        {
            var edges = new DBObjectCollection();
            try
            {
                region.Explode(edges);
                foreach (DBObject edge in edges)
                {
                    if (edge is Region subregion)
                        ReadEdges(subregion, input);
                    else if (edge is Curve curve && (curve is Line || curve is Arc || curve is Circle || curve is Polyline))
                    {
                        var piece = LineToPolylineService.Read(curve, null, FitError, false);
                        foreach (var arc in piece.Pieces)
                        {
                            if (arc.Normal.Z < 0) arc.Bulge = -arc.Bulge;
                            arc.Normal = Vector3d.ZAxis;
                        }
                        input.Add(piece);
                    }
                    else
                        throw new InvalidOperationException("面域含未支持的边界：" + edge.GetType().Name);
                }
            }
            finally { foreach (DBObject edge in edges) edge.Dispose(); }
        }

        private static List<Loop> ReadLoops(Region region)
        {
            var input = new List<LineSegmentInput>();
            ReadEdges(region, input);
            var paths = LineToPolylineService.Build(input, JoinTolerance);
            var openPaths = paths.Where(path => !path.Closed).ToArray();
            if (openPaths.Length != 0)
            {
                // ACIS can emit the two ends of a shared vertex a few microunits
                // apart after a Boolean union. Join only the remaining open ends,
                // preserving the loops that were already closed at full precision.
                var fragments = new List<LineSegmentInput>();
                foreach (var path in openPaths)
                {
                    var start = path.Pieces[0].Start;
                    var end = path.Pieces.Last().End;
                    var fragment = new LineSegmentInput
                    {
                        Start = start,
                        End = end,
                        Closed = start.DistanceTo(end) <= RegionEdgeTolerance
                    };
                    fragment.Pieces.AddRange(path.Pieces);
                    fragments.Add(fragment);
                }

                paths.RemoveAll(path => !path.Closed);
                var repaired = LineToPolylineService.Build(fragments, RegionEdgeTolerance);
                // Remove the short straight bridges introduced by stitching. Keeping them
                // as edges can make the reconstructed loop invalid near a tangent.
                foreach (var path in repaired)
                    path.Pieces.RemoveAll(piece => piece.Bulge == 0 && piece.Start.DistanceTo(piece.End) <= RegionEdgeTolerance);
                paths.AddRange(repaired);
            }
            var loops = new List<Loop>();
            var containers = new List<Region>();
            var extents = new List<Extents3d>();
            var areas = new List<double>();
            try
            {
                foreach (var path in paths)
                {
                    if (!path.Closed) throw new InvalidOperationException("填充边界没有闭合");
                    path.Pieces.RemoveAll(piece => piece.Start.DistanceTo(piece.End) <= JoinTolerance && piece.Bulge == 0);
                    using (var polyline = new Polyline(path.Pieces.Count) { Closed = true })
                    {
                        foreach (var piece in path.Pieces)
                            polyline.AddVertexAt(polyline.NumberOfVertices, ToPoint2d(piece.Start), piece.Bulge, 0, 0);
                        extents.Add(polyline.GeometricExtents);
                        var container = CreateRegion(polyline);
                        containers.Add(container);
                        areas.Add(container.Area);
                    }
                    loops.Add(new Loop { Path = path });
                }

                foreach (int index in Enumerable.Range(0, loops.Count).OrderByDescending(i => areas[i]))
                {
                    foreach (int other in Enumerable.Range(0, loops.Count)
                        .Where(i => areas[i] > areas[index] && Contains(extents[i], extents[index])).OrderBy(i => areas[i]))
                    {
                        using (var overlap = (Region)containers[other].Clone())
                        using (var child = (Region)containers[index].Clone())
                        {
                            overlap.BooleanOperation(BooleanOperationType.BoolIntersect, child);
                            if (overlap.IsNull || Math.Abs(overlap.Area - areas[index]) > areas[index] * 1e-7) continue;
                            loops[index].Parent = loops[other];
                            loops[index].Depth = loops[other].Depth + 1;
                            break;
                        }
                    }
                }
                double expectedArea = region.Area;
                double loopArea = Enumerable.Range(0, loops.Count).Sum(i => loops[i].Depth % 2 == 0 ? areas[i] : -areas[i]);
                if (expectedArea <= 0 || double.IsNaN(loopArea) ||
                    Math.Abs(expectedArea - loopArea) > Math.Max(1e-12, expectedArea * 1e-7))
                    throw new InvalidOperationException("内外轮廓与面域面积不一致");
                return loops;
            }
            finally { foreach (var container in containers) container.Dispose(); }
        }

        private static bool Contains(Extents3d parent, Extents3d child) =>
            child.MinPoint.X >= parent.MinPoint.X - JoinTolerance && child.MinPoint.Y >= parent.MinPoint.Y - JoinTolerance &&
            child.MaxPoint.X <= parent.MaxPoint.X + JoinTolerance && child.MaxPoint.Y <= parent.MaxPoint.Y + JoinTolerance;
    }
}
