using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.Geometry;

namespace XYDSignTool
{
    // Draw only the isolated entities of the requested person. The dashed reference
    // is UI only and is never inserted into the user's drawing.
    internal static class FrameSignaturePreview
    {
        internal static DrawingImage Draw(PreparedSignature signature)
        {
            var result = new DrawingGroup();
            using (var dc = result.Open())
            {
                dc.DrawRectangle(Brushes.White, new Pen(Brushes.LightSteelBlue, .08) { DashStyle = DashStyles.Dash },
                    new Rect(-10, -4, 20, 8));
                foreach (var entity in signature.Geometry)
                {
                    var path = new StreamGeometry { FillRule = FillRule.EvenOdd };
                    bool solid = entity is Hatch || entity is Solid;
                    using (var g = path.Open())
                    {
                        void Trace(IEnumerable<Point> points, bool close)
                        {
                            bool first = true;
                            foreach (var p in points)
                            {
                                if (first) g.BeginFigure(p, solid, close);
                                else g.LineTo(p, true, true);
                                first = false;
                            }
                        }
                        if (entity is Hatch hatch)
                        {
                            for (int i = 0; i < hatch.NumberOfLoops; i++)
                                Trace(Outline(hatch.GetLoopAt(i)), true);
                        }
                        else if (entity is Polyline poly)
                        {
                            Trace(Enumerable.Range(0, poly.NumberOfVertices).Select(i =>
                            {
                                var p = poly.GetPoint2dAt(i);
                                return new Point(p.X, -p.Y);
                            }), poly.Closed);
                        }
                        else if (entity is Curve curve)
                        {
                            int n = curve is Line ? 1 : 160;
                            Trace(Enumerable.Range(0, n + 1).Select(i =>
                            {
                                var p = i == 0 ? curve.StartPoint : i == n ? curve.EndPoint :
                                    curve.GetPointAtParameter(curve.StartParam + (curve.EndParam - curve.StartParam) * ((double)i / n));
                                return new Point(p.X, -p.Y);
                            }), curve.Closed);
                        }
                        else if (entity is Solid fill)
                            Trace(new short[] { 0, 1, 3, 2 }.Select(i =>
                            {
                                var p = fill.GetPointAt(i);
                                return new Point(p.X, -p.Y);
                            }), true);
                        else throw new InvalidOperationException("预览不支持此类文字对象");
                    }
                    dc.DrawGeometry(solid ? Brushes.Black : null, solid ? null : new Pen(Brushes.Black, .12), path);
                }
            }
            var image = new DrawingImage(result);
            image.Freeze();
            return image;
        }

        static IEnumerable<Point> Outline(HatchLoop loop)
        {
            if (loop.IsPolyline)
            {
                foreach (BulgeVertex v in loop.Polyline)
                    yield return new Point(v.Vertex.X, -v.Vertex.Y);
                yield break;
            }
            foreach (Curve2d segment in loop.Curves)
            {
                var interval = segment.GetInterval();
                int n = segment is LineSegment2d ? 1 : 24;
                for (int j = 0; j <= n; ++j)
                {
                    var p = segment.EvaluatePoint(interval.LowerBound + (interval.UpperBound - interval.LowerBound) * j / n);
                    yield return new Point(p.X, -p.Y);
                }
            }
        }
    }
}
