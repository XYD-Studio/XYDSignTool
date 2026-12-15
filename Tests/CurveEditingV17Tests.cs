using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.Geometry;
using Autodesk.AutoCAD.Runtime;
using Application = Autodesk.AutoCAD.ApplicationServices.Application;

namespace XYDSignTool.Tests
{
    public partial class CurvePolylineTests
    {
        private static readonly List<ObjectId> V17Source = new List<ObjectId>();
        private static ObjectId v17Layer;
        private static ObjectId v17Locked;
        private static ObjectId v17Open;
        private static ObjectId v17Closed;
        private static ObjectId v17Mixed;

        private static ObjectId FixtureLayer(Database db, Transaction tr, string name)
        {
            var table = (LayerTable)tr.GetObject(db.LayerTableId, OpenMode.ForWrite);
            var layer = new LayerTableRecord { Name = name };
            var id = table.Add(layer);
            tr.AddNewlyCreatedDBObject(layer, true);
            return id;
        }

        private static ObjectId AddFixture(Database db, Transaction tr, Entity source, short color, ObjectId? layer = null)
        {
            Add(db, tr, source);
            source.LayerId = layer ?? v17Layer;
            source.ColorIndex = color;
            V17Source.Add(source.ObjectId);
            return source.ObjectId;
        }

        private static Polyline Stroke(double x, double y, double width, double finish, double bulge = 0)
        {
            var line = new Polyline();
            line.AddVertexAt(0, new Point2d(x, y), bulge, width, finish);
            line.AddVertexAt(1, new Point2d(x + 10, y), 0, 0, 0);
            return line;
        }

        private static List<Entity> FixtureEntities(Database db, Transaction tr)
        {
            var table = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
            var space = (BlockTableRecord)tr.GetObject(table[BlockTableRecord.ModelSpace], OpenMode.ForRead);
            return space.Cast<ObjectId>().Select(id => (Entity)tr.GetObject(id, OpenMode.ForRead))
                .Where(entity => entity.LayerId == v17Layer).ToList();
        }

        [CommandMethod("XYD_V17_FILL_FIXTURE")]
        public void FillFixture()
        {
            var doc = Application.DocumentManager.MdiActiveDocument;
            var db = doc.Database;
            V17Source.Clear();
            using (var tr = db.TransactionManager.StartTransaction())
            {
                v17Layer = FixtureLayer(db, tr, "XYD_V17_FILL");
                var locked = FixtureLayer(db, tr, "XYD_V17_FILL_LOCKED");
                var first = Stroke(0, 130, 4, 4);
                AddFixture(db, tr, first, 1);
                Data(db, tr, first, "FILL");
                AddFixture(db, tr, Stroke(20, 130, 0, 6), 2);
                AddFixture(db, tr, Stroke(40, 130, 2, 2, -Math.Tan(Math.PI / 8)), 3);
                AddFixture(db, tr, Stroke(60, 130, 0, 4, Math.Tan(Math.PI / 8)), 4);

                var ring = new Polyline { Closed = true };
                foreach (var point in new[] { new Point2d(80, 130), new Point2d(90, 130), new Point2d(90, 140), new Point2d(80, 140) })
                    ring.AddVertexAt(ring.NumberOfVertices, point, 0, 2, 2);
                v17Closed = AddFixture(db, tr, ring, 5);

                var split = Stroke(100, 130, 2, 2);
                split.AddVertexAt(2, new Point2d(112, 130), 0, 2, 2);
                split.AddVertexAt(3, new Point2d(122, 130), 0, 0, 0);
                AddFixture(db, tr, split, 6);
                var tilted = Stroke(130, 130, 4, 4);
                tilted.Normal = new Vector3d(1, 2, 3).GetNormal();
                tilted.Elevation = 17;
                AddFixture(db, tr, tilted, 7);
                AddFixture(db, tr, Stroke(150, 130, 0, 0), 8);
                var legacy = new Polyline2d(Poly2dType.SimplePoly,
                    new Point3dCollection(new[] { new Point3d(190, 130, 0), new Point3d(200, 130, 0) }),
                    14, false, 2, 4, new DoubleCollection(new[] { 0.0, 0 }));
                AddFixture(db, tr, legacy, 10);
                var circular = Stroke(210, 130, 4, 4, 1);
                circular.Closed = true;
                circular.SetBulgeAt(1, 1);
                circular.SetStartWidthAt(1, 4);
                circular.SetEndWidthAt(1, 4);
                AddFixture(db, tr, circular, 11);
                // Rounded L with nearly, but not exactly, tangent straight segments.
                var rounded = new Polyline();
                rounded.AddVertexAt(0, new Point2d(42414.263021285966, 32250.659446233796), 0, 450, 450);
                rounded.AddVertexAt(1, new Point2d(42414.263153846696, 19042.401028627442), -0.4142135657142744, 450, 450);
                rounded.AddVertexAt(2, new Point2d(41614.263153965905, 18242.401019567536), 0, 450, 450);
                rounded.AddVertexAt(3, new Point2d(25414.263136799767, 18242.40101575284), 0, 0, 0);
                AddFixture(db, tr, rounded, 12);
                v17Locked = AddFixture(db, tr, Stroke(170, 130, 2, 2), 9, locked);
                ((LayerTableRecord)tr.GetObject(locked, OpenMode.ForWrite)).IsLocked = true;
                tr.Commit();
            }
            doc.Editor.SetImpliedSelection(V17Source.ToArray());
        }

        [CommandMethod("XYD_V17_FILL_VERIFY", CommandFlags.NoUndoMarker)]
        public void FillVerify()
        {
            var db = Application.DocumentManager.MdiActiveDocument.Database;
            using (var tr = db.TransactionManager.StartTransaction())
            {
                var entities = FixtureEntities(db, tr);
                var fills = entities.OfType<Hatch>().ToLookup(fill => fill.ColorIndex);
                Record("V1.7 fill exact constant straight width and XData", () =>
                {
                    var fill = fills[1].Single();
                    Near(fill.Area, 40, "constant width area");
                    CheckData(fill, "FILL");
                });
                Record("V1.7 fill taper to zero", () => Near(fills[2].Single().Area, 30, "tapered width area"));
                double arcLength = 10 / Math.Sqrt(2) * (Math.PI / 2);
                Record("V1.7 fill exact clockwise arc", () => Near(fills[3].Single().Area, 2 * arcLength, "arc width area"));
                Record("V1.7 fill tapered arc", () => Near(fills[4].Single().Area, 2 * arcLength, "tapered arc width area", .12));
                Record("V1.7 fill closed ring with hole", () =>
                {
                    var fill = fills[5].Single();
                    Check(fill.NumberOfLoops == 2, "ring has a hole");
                    Near(fill.Area, 78, "beveled ring area");
                });
                Record("V1.7 fill discontinuous widths produce two islands", () =>
                {
                    Check(fills[6].Count() == 2, "separate islands");
                    Near(fills[6].Sum(fill => fill.Area), 40, "islands total area");
                });
                Record("V1.7 fill tilted plane retains elevation", () =>
                {
                    var fill = fills[7].Single();
                    Near(fill.Area, 40, "tilted width area");
                    Near((fill.Normal - new Vector3d(1, 2, 3).GetNormal()).Length, 0, "tilted normal");
                    Near(fill.Elevation, 17, "tilted elevation");
                });
                Record("V1.7 legacy two-dimensional variable width", () =>
                {
                    var fill = fills[10].Single();
                    Near(fill.Area, 30, "legacy PL tapered width");
                    Near(fill.Elevation, 14, "legacy elevation");
                });
                Record("V1.7 closed circular stroke retains two exact circular loops", () =>
                {
                    var fill = fills[11].Single();
                    Check(fill.NumberOfLoops == 2, "annular loops");
                    Near(fill.Area, 40 * Math.PI, "annular stroke area");
                });
                Record("V1.7 rounded L fill preserves nearly tangent straight and arc joins", () =>
                {
                    var fill = fills[12].Single();
                    var sourceId = V17Source[V17Source.Count - 2];
                    var source = (Polyline)tr.GetObject(sourceId, OpenMode.ForRead, true);
                    Check(fill.NumberOfLoops == 1 && sourceId.IsErased, "rounded path creates a single contiguous boundary");
                    Near(fill.Area, source.Length * 450, "rounded path area", .01);
                });
                Record("V1.7 fill default has no extra entities and safely skips invalid sources", () =>
                {
                    var retained = entities.OfType<Polyline>().Single();
                    Check(retained.ColorIndex == 8 && !v17Locked.IsErased, "zero width and locked objects retained");
                    Check(entities.Count == 12 && V17Source.Count(id => id.IsErased) == 10, "no retained source or independent border");
                    Check(fills.SelectMany(group => group).All(fill => fill.PatternName == "SOLID" && !fill.Associative), "standalone solid HATCH");
                });
                Record("V1.7 fill persists without boundary objects after DWG roundtrip", () =>
                {
                    var path = Path.Combine(Path.GetDirectoryName(Results), "v17-fill.dwg");
                    var ids = new ObjectIdCollection(fills.SelectMany(group => group).Select(fill => fill.ObjectId).ToArray());
                    using (var isolated = db.Wblock(ids, Point3d.Origin)) isolated.SaveAs(path, DwgVersion.AC1032);
                    using (var reopened = new Database(false, true))
                    {
                        reopened.ReadDwgFile(path, FileOpenMode.OpenForReadAndAllShare, true, null);
                        using (var read = reopened.TransactionManager.StartTransaction())
                        {
                            var table = (BlockTable)read.GetObject(reopened.BlockTableId, OpenMode.ForRead);
                            var space = (BlockTableRecord)read.GetObject(table[BlockTableRecord.ModelSpace], OpenMode.ForRead);
                            var objects = space.Cast<ObjectId>().Select(id => read.GetObject(id, OpenMode.ForRead)).ToArray();
                            Check(objects.Length == 11 && objects.All(item => item is Hatch), "only hatches saved");
                            var ring = objects.OfType<Hatch>().Single(fill => fill.ColorIndex == 5);
                            Check(ring.NumberOfLoops == 2, "saved fill retains hole");
                            Near(ring.Area, 78, "saved fill area");
                        }
                    }
                });
            }
        }

        [CommandMethod("XYD_V17_FILL_UNDO", CommandFlags.NoUndoMarker)]
        public void FillUndo()
        {
            var doc = Application.DocumentManager.MdiActiveDocument;
            Record("V1.7 fill batch undone in one U", () =>
            {
                using (var tr = doc.Database.TransactionManager.StartTransaction())
                    Check(V17Source.All(id => !id.IsErased) && FixtureEntities(doc.Database, tr).Count == 11, "one U restores all fill sources");
            });
            doc.Editor.SetImpliedSelection(new[] { v17Closed });
        }

        [CommandMethod("XYD_V17_BORDER_VERIFY", CommandFlags.NoUndoMarker)]
        public void VerifyBorder()
        {
            var db = Application.DocumentManager.MdiActiveDocument.Database;
            Record("V1.7 optional border creates closed external and internal outlines", () =>
            {
                using (var tr = db.TransactionManager.StartTransaction())
                {
                    var ring = FixtureEntities(db, tr).Where(entity => entity.ColorIndex == 5).ToArray();
                    Near(ring.OfType<Hatch>().Single().Area, 78, "bordered hatch area");
                    var boundaries = ring.OfType<Polyline>().OrderBy(line => line.Area).ToArray();
                    Check(v17Closed.IsErased && boundaries.Length == 2 && boundaries.All(line => line.Closed && line.ConstantWidth == 0),
                        "original replaced with two zero-width boundary polylines");
                    Near(boundaries[0].Area, 64, "hole outline area");
                    Near(boundaries[1].Area, 142, "external outline area");
                }
            });
        }

        [CommandMethod("XYD_V17_CDR_FIXTURE")]
        public void CdrFixture()
        {
            var doc = Application.DocumentManager.MdiActiveDocument;
            var db = doc.Database;
            V17Source.Clear();
            using (var tr = db.TransactionManager.StartTransaction())
            {
                v17Layer = FixtureLayer(db, tr, "XYD_V17_SIMPLIFY");
                var locked = FixtureLayer(db, tr, "XYD_V17_SIMPLIFY_LOCKED");

                var open = new Polyline { Elevation = 12 };
                for (int i = 0; i <= 1000; i++)
                    open.AddVertexAt(i, new Point2d(i / 10.0, 230 + .003 * Math.Sin(i / 10.0)), 0, 0, 0);
                v17Open = AddFixture(db, tr, open, 1);
                Data(db, tr, open, "IN-PLACE");

                var closed = new Polyline { Closed = true };
                for (int i = 0; i < 100; i++) closed.AddVertexAt(closed.NumberOfVertices, new Point2d(i / 10.0, 250), 0, 0, 0);
                for (int i = 0; i < 100; i++) closed.AddVertexAt(closed.NumberOfVertices, new Point2d(10, 250 + i / 10.0), 0, 0, 0);
                for (int i = 0; i < 100; i++) closed.AddVertexAt(closed.NumberOfVertices, new Point2d(10 - i / 10.0, 260), 0, 0, 0);
                for (int i = 0; i < 100; i++) closed.AddVertexAt(closed.NumberOfVertices, new Point2d(0, 260 - i / 10.0), 0, 0, 0);
                v17Closed = AddFixture(db, tr, closed, 2);
                var openSeam = (Polyline)closed.Clone();
                openSeam.Closed = false;
                openSeam.AddVertexAt(openSeam.NumberOfVertices, openSeam.GetPoint2dAt(0), 0, 0, 0);
                openSeam.TransformBy(Matrix3d.Displacement(new Vector3d(20, 0, 0)));
                AddFixture(db, tr, openSeam, 11);

                for (int i = 0; i < 10; i++)
                    AddFixture(db, tr, new Line(new Point3d(i, 270, 10), new Point3d(i + 1, 270, 10)), 3);
                AddFixture(db, tr, new Line(new Point3d(5, 270, 10), new Point3d(5, 280, 10)), 4);
                AddFixture(db, tr, new Line(new Point3d(10.001, 270, 10), new Point3d(11, 270, 10)), 3);

                var spline = new Spline(new Point3dCollection(Enumerable.Range(0, 101)
                    .Select(i => new Point3d(i / 5.0, 290 + .15 * Math.Sin(i / 15.0), 7)).ToArray()), 3, 1e-8);
                AddFixture(db, tr, spline, 5);
                Data(db, tr, spline, "SPLINE");

                var mixed = new Polyline();
                mixed.AddVertexAt(0, new Point2d(0, 320), .2, 1, 3);
                for (int i = 1; i <= 21; i++) mixed.AddVertexAt(i, new Point2d(i, 320), 0, 0, 0);
                v17Mixed = AddFixture(db, tr, mixed, 6);

                var protectedSource = Stroke(170, 330, 0, 0);
                protectedSource.AddVertexAt(1, new Point2d(175, 330), 0, 0, 0);
                v17Locked = AddFixture(db, tr, protectedSource, 9, locked);
                var legacy = new Polyline2d(Poly2dType.SimplePoly,
                    new Point3dCollection(Enumerable.Range(0, 31).Select(i => new Point3d(i, 340, 0)).ToArray()),
                    11, false, 0, 0, new DoubleCollection(new double[31]));
                AddFixture(db, tr, legacy, 10);
                ((LayerTableRecord)tr.GetObject(locked, OpenMode.ForWrite)).IsLocked = true;
                tr.Commit();
            }
            doc.Editor.SetImpliedSelection(V17Source.ToArray());
        }

        [CommandMethod("XYD_V17_CDR_VERIFY", CommandFlags.NoUndoMarker)]
        public void CdrVerify()
        {
            var db = Application.DocumentManager.MdiActiveDocument.Database;
            using (var tr = db.TransactionManager.StartTransaction())
            {
                var entities = FixtureEntities(db, tr);
                Record("V1.7 CDR dense open path keeps handle ends plane and data", () =>
                {
                    var line = (Polyline)tr.GetObject(v17Open, OpenMode.ForRead);
                    Check(line.NumberOfVertices == 2 && !line.Closed, "1001 vertices simplified to 2");
                    Near(line.StartPoint.DistanceTo(new Point3d(0, 230, 12)), 0, "start");
                    Near(line.EndPoint.DistanceTo(new Point3d(100, 230 + .003 * Math.Sin(100), 12)), 0, "end");
                    double worst = Enumerable.Range(0, 1001).Select(i => new Point3d(i / 10.0, 230 + .003 * Math.Sin(i / 10.0), 12))
                        .Max(point => point.DistanceTo(line.GetClosestPointTo(point, false)));
                    Check(worst <= .01, "dense path deviation " + worst);
                    CheckData(line, "IN-PLACE");
                });
                Record("V1.7 CDR dense closed path retains area and four corners", () =>
                {
                    var line = (Polyline)tr.GetObject(v17Closed, OpenMode.ForRead);
                    Check(line.Closed && line.NumberOfVertices == 4, "rectangle closes with four corners");
                    Near(line.Area, 100, "closed area");
                });
                Record("V1.7 CDR reduces an open flag path with an exact repeated seam", () =>
                {
                    var line = entities.OfType<Polyline>().Single(curve => curve.ColorIndex == 11);
                    Check(!line.Closed && line.NumberOfVertices == 5, "four corners with duplicated end point retained");
                    Near(line.StartPoint.DistanceTo(line.EndPoint), 0, "open seam still coincides");
                    Near(line.Area, 100, "open seam area");
                });
                Record("V1.7 CDR short lines stop at property-crossing branch and leave gaps", () =>
                {
                    var chains = entities.OfType<Polyline>().Where(curve => curve.ColorIndex == 3).ToArray();
                    Check(chains.Length == 2 && chains.All(curve => curve.NumberOfVertices == 2), "two simplified chains");
                    Check(chains.All(curve => new[] { curve.StartPoint, curve.EndPoint }.Contains(new Point3d(5, 270, 10))),
                        "branch point retained on both sides");
                    Near(entities.OfType<Line>().Single(line => line.ColorIndex == 3).StartPoint.X, 10.001, "gap remains");
                    Check(entities.OfType<Line>().Any(line => line.ColorIndex == 4), "branch remains");
                });
                Record("V1.7 CDR planar spline reduces grips within deviation", () =>
                {
                    var line = entities.OfType<Polyline>().Single(curve => curve.ColorIndex == 5);
                    var id = V17Source.Single(source => source.IsErased && tr.GetObject(source, OpenMode.ForRead, true) is Spline);
                    var spline = (Spline)tr.GetObject(id, OpenMode.ForRead, true);
                    Check(line.NumberOfVertices < 101, "fewer grips than fit points");
                    Fit(spline, line, .01);
                    Near(line.Elevation, 7, "original elevation");
                    CheckData(line, "SPLINE");
                });
                Record("V1.7 CDR preserves original bulge and variable widths", () =>
                {
                    var line = (Polyline)tr.GetObject(v17Mixed, OpenMode.ForRead);
                    Check(line.NumberOfVertices == 3, "straight tail simplified");
                    Near(line.GetBulgeAt(0), .2, "original bulge");
                    Near(line.GetStartWidthAt(0), 1, "start width");
                    Near(line.GetEndWidthAt(0), 3, "end width");
                });
                Record("V1.7 CDR simplifies a legacy plane without flattening", () =>
                {
                    var line = entities.OfType<Polyline>().Single(curve => curve.ColorIndex == 10);
                    Check(line.NumberOfVertices == 2, "legacy point count");
                    Near(line.Elevation, 11, "legacy plane");
                });
                Record("V1.7 CDR skips locked source", () =>
                    Check(((Polyline)tr.GetObject(v17Locked, OpenMode.ForRead)).NumberOfVertices == 3, "locked vertices unchanged"));
            }
        }

        [CommandMethod("XYD_V17_CDR_UNDO", CommandFlags.NoUndoMarker)]
        public void CdrUndo()
        {
            var db = Application.DocumentManager.MdiActiveDocument.Database;
            Record("V1.7 CDR batch undone in one U", () =>
            {
                using (var tr = db.TransactionManager.StartTransaction())
                {
                    Check(V17Source.All(id => !id.IsErased), "all source handles alive");
                    Check(FixtureEntities(db, tr).Count == V17Source.Count - 1, "no replacement remains");
                    Check(((Polyline)tr.GetObject(v17Open, OpenMode.ForRead)).NumberOfVertices == 1001, "open restored");
                    Check(((Polyline)tr.GetObject(v17Closed, OpenMode.ForRead)).NumberOfVertices == 400, "closed restored");
                }
            });
        }

        [CommandMethod("XYD_V17_TOL_FIXTURE")]
        public void CdrToleranceFixture()
        {
            var db = Application.DocumentManager.MdiActiveDocument.Database;
            V17Source.Clear();
            using (var tr = db.TransactionManager.StartTransaction())
            {
                v17Layer = FixtureLayer(db, tr, "XYD_V17_TOL");
                var path = Stroke(1000, 1020, 0, 0);
                path.AddVertexAt(1, new Point2d(1005, 1020.05), 0, 0, 0);
                v17Open = AddFixture(db, tr, path, 1);
                tr.Commit();
            }
        }

        [CommandMethod("XYD_V17_TOL_VERIFY", CommandFlags.NoUndoMarker)]
        public void CdrToleranceVerify() => CheckTolerance(2, "V1.7 CDR selection keyword applies custom tolerance");

        [CommandMethod("XYD_V17_TOL_UNDO", CommandFlags.NoUndoMarker)]
        public void CdrToleranceUndo() => CheckTolerance(3, "V1.7 CDR cancel and default leave custom tolerance fixture unchanged");

        [CommandMethod("XYD_V17_REPEAT", CommandFlags.NoUndoMarker)]
        public void CheckRepeatedTolerance() => CheckTolerance(2, "V1.7 CDR rerun leaves simplified line unchanged");

        private static void CheckTolerance(int count, string name)
        {
            var db = Application.DocumentManager.MdiActiveDocument.Database;
            Record(name, () =>
            {
                using (var tr = db.TransactionManager.StartTransaction())
                    Check(((Polyline)tr.GetObject(v17Open, OpenMode.ForRead)).NumberOfVertices == count, "expected " + count + " vertices");
            });
        }
    }
}
