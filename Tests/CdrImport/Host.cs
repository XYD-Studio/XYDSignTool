using System;
using System.IO;
using System.Linq;
using System.Diagnostics;
using System.Collections.Generic;
using System.Threading;
using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.Geometry;
using Autodesk.AutoCAD.Runtime;
using XYDSignTool.CdrImport;
using Exception=System.Exception;

public partial class CdrTests
{
    static string FileIn(string name) => Path.Combine(Environment.GetEnvironmentVariable("XYD_CDR_TEST"),name);
    static void Log(string s) => File.AppendAllText(FileIn(Environment.GetEnvironmentVariable("XYD_CDR_LOG")??"results.txt"),s+Environment.NewLine);
    static void Check(bool ok,string msg) { if (!ok) throw new Exception(msg); Log("PASS "+msg); }
    static int before;
    static List<Entity> Entities(Transaction tr, ObjectId owner)
    {
        var list=new List<Entity>();
        foreach (ObjectId id in (BlockTableRecord)tr.GetObject(owner,OpenMode.ForRead))
        {
            var e=(Entity)tr.GetObject(id,OpenMode.ForRead);
            if (e is BlockReference r) list.AddRange(Entities(tr,r.BlockTableRecord));
            else list.Add(e);
        }
        return list;
    }
    static void Verify(string name)
    {
        using (var db=new Database(false,true))
        {
            db.ReadDwgFile(FileIn(name+".dwg"),FileOpenMode.OpenForReadAndAllShare,true,"");
            db.CloseInput(true);
            using(var tr=db.TransactionManager.StartTransaction())
            {
                var entities=Entities(tr,((BlockTable)tr.GetObject(db.BlockTableId,OpenMode.ForRead))[BlockTableRecord.ModelSpace]);
                var lines=entities.OfType<Polyline>().ToList();
                var hatches=entities.OfType<Hatch>().ToList();
                int nodes=lines.Sum(p=>p.NumberOfVertices)+entities.OfType<Line>().Count()*2;
                int controls=entities.OfType<Spline>().Sum(s=>s.NumControlPoints);
                int curves=0,hatchNodes=0;
                foreach (var h in hatches)
                for(int i=0;i<h.NumberOfLoops;i++)
                {
                    var loop=h.GetLoopAt(i);
                    if(loop.IsPolyline && (loop.Polyline[0].Vertex-loop.Polyline[loop.Polyline.Count-1].Vertex).Length>1e-8)
                        throw new Exception("hatch lacks explicit closing vertex");
                    hatchNodes+=loop.IsPolyline?loop.Polyline.Count:loop.Curves.Count;
                }
                foreach(var p in lines) for(int j=0;j<p.NumberOfVertices;j++) if(p.GetBulgeAt(j)!=0) curves++;
                Log(name+" "+entities.Count+" entities: "+string.Join(", ",entities.GroupBy(e=>e.GetType().Name).Select(g=>g.Key+"="+g.Count()))+
                    " nodes="+nodes+" splineControls="+controls+" bulges="+curves+" hatchNodes="+hatchNodes);
                if(name=="color" || name=="both" || name=="group" || name=="contour")
                {
                    Check(hatches.Any(h=>h.NumberOfLoops==2 && Math.Abs(h.Area-211)<4),name+" ring area and hole");
                    Check(hatches.Any(h=>h.Transparency.IsByAlpha && h.Transparency.Alpha==20),name+" alpha");
                    Check(entities.OfType<DBText>().Any(t=>t.TextString=="停车场") && entities.OfType<MText>().Any(),name+" editable text");
                    Check(entities.OfType<MText>().Count(t=>t.Attachment==AttachmentPoint.MiddleLeft)==2,
                        name+" both unaligned CDR notes start at the left");
                    Check(entities.OfType<DBText>().Where(t=>t.TextString.Any(ch=>ch>255)).All(t=>
                        !string.IsNullOrWhiteSpace(((TextStyleTableRecord)tr.GetObject(t.TextStyleId,OpenMode.ForRead)).FileName)),name+" Chinese font files bound");
                    Check(lines.Any(p=>Math.Abs(p.GetStartWidthAt(0)-.2)<.001),name+" line width");
                }
                if (name=="edges")
                {
                    Check(!hatches.Any() && curves>0,"editable boundaries");
                    var circles=lines.Where(p=>p.Closed && Math.Abs(p.GeometricExtents.MaxPoint.X+121.8541-15)<.02).ToList();
                    Check(circles.Any(p=>Math.Abs(p.Area-Math.PI*225)<.5),"outer circle within 0.5 mm2");
                }
                if (name=="outlined") Check(!entities.OfType<DBText>().Any() && !entities.OfType<MText>().Any(),"outlined text");
                if (name=="both" || name=="group" || name=="contour") Check(entities.OfType<Wipeout>().Any(),name+" wipeout");
                if(name=="railway-output")
                {
                    Check(entities.OfType<DBText>().Count()+entities.OfType<MText>().Count()==438,"all railway labels editable after reopen");
                    Check(entities.OfType<DBText>().Any(t=>t.TextString.Contains("出站口")) && entities.OfType<DBText>().Any(t=>t.TextString.Contains("XYD-")),"Chinese and named template captions");
                    Check(entities.OfType<MText>().Any(t=>t.Text.Contains("禁止攀爬") && t.Attachment==AttachmentPoint.MiddleCenter),
                        "railway centered bilingual caption");
                    Check(entities.OfType<MText>().Any(t=>t.Text.Contains("商务座候车区") && t.Attachment==AttachmentPoint.MiddleLeft &&
                        Math.Abs(Math.Sin(t.Rotation)+1)<1e-6),"railway rotated left-aligned caption");
                    Check(hatches.Count>2000 && !entities.OfType<RasterImage>().Any(),"native railway geometry");
                    Check(lines.Count(l=>l.Linetype.StartsWith("XYD_CDR_DASH"))==59,"59 dashed borders as native linetypes");
                }
                else if (hatches.Count!=0)
                {
                    var watch=Stopwatch.StartNew();
                    for(int i=0;i<30;i++) foreach(var h in hatches) { using(var clone=(Hatch)h.Clone()) clone.EvaluateHatch(true); }
                    Log(name+" re-evaluate "+hatches.Count+" hatches incl. clone "+(watch.Elapsed.TotalMilliseconds/30).ToString("F3")+"ms");
                }
            }
        }
    }

    static void Run(Artwork art,string name,Settings opt)
    {
        var old=HostApplicationServices.WorkingDatabase;
        try
        {
            using(var db=new Database(true,true))
            {
                HostApplicationServices.WorkingDatabase=db;
                try
                {
                    var drawing=new Drawing(db,opt);
                    var watch=Stopwatch.StartNew();
                    var center=Artwork.Bounds(art.Items).Anchor(4);
                    drawing.Insert(art.Items, Matrix3d.Displacement(new Vector3d(center.X-210,center.Y-148.5,0)));
                    Log(name+" "+watch.ElapsedMilliseconds+"ms "+drawing.Report);
                    db.UpdateExt(true);
                    using(var tr=db.TransactionManager.StartTransaction())
                    {
                        var table=(ViewportTable)tr.GetObject(db.ViewportTableId,OpenMode.ForRead);
                        var view=(ViewportTableRecord)tr.GetObject(table["*Active"],OpenMode.ForWrite);
                        view.CenterPoint=new Point2d(center.X-210,center.Y-148.5);
                        view.Width=Math.Max(400,Artwork.Bounds(art.Items).W*1.2);
                        view.Height=Math.Max(310,Artwork.Bounds(art.Items).H*1.2);
                        tr.Commit();
                    }
                    db.SaveAs(FileIn(name+".dwg"),DwgVersion.Current);
                }
                finally { HostApplicationServices.WorkingDatabase=old; }
            }
            Verify(name);
        }
        catch(Exception ex) { Log("FAIL "+name+" "+ex); }
    }
    static int Count(Database db)
    {
        using(var tr=db.TransactionManager.StartTransaction()) return ((BlockTableRecord)tr.GetObject(db.CurrentSpaceId,OpenMode.ForRead)).Cast<ObjectId>().Count();
    }
    [CommandMethod("XYD_CDR_LARGE")]
    public void CheckLarge()
    {
        try
        {
            var timer=Stopwatch.StartNew();
            var stop=new CancellationTokenSource();
            var page=new CorelReader(stop.Token,s=>{
                if(s.Contains("逐项")) {Log(s);stop.Cancel();}
            }).Read(FileIn("railway.cdr"),1);
            Log("railway read "+timer.Elapsed+" objects "+page.Items.Count+" "+page.Report);
            Check(page.Fast && page.Items.Count(i=>i.Text!=null)==438,"fast page and text count");
            Check(page.Items.Count(i=>i.Text?.Alignment==LabelAlignment.Left)==424 &&
                page.Items.Count(i=>i.Text?.Alignment==LabelAlignment.Center)==14,"railway CDR alignment counts");
            var sample=page.Items.Where(i=>i.Hit(new Box(new V(450,1620),new V(540,1645)),false)).ToList();
            Log("window objects "+sample.Count);
            Check(sample.Count>1 && sample.Count<page.Items.Count,"railway partial selection");
            Run(page,"railway-output",new Settings());
        }
        catch(Exception ex){Log("FAIL large "+ex);}
        Log("DONE");
    }
    [CommandMethod("XYD_CDR_CHECK")]
    public void CheckAll()
    {
        try
        {
            var timer=Stopwatch.StartNew();
            var art=new CorelReader(CancellationToken.None,s=>{}).Read(FileIn("parking.cdr"),1);
            Log("COM "+timer.Elapsed+" objects "+art.Items.Count+" "+art.Report);
            Check(art.Items.Count==76 && art.Items.Count(i=>i.Text!=null)==18,"sample objects");
            var ring=art.Items.Single(i=>i.Group==2 && i.Paths.Count==2 && Math.Abs(i.Bounds.W-30)<.05);
            var hole=new Box(new V(87,206),new V(89,207));
            var edge=new Box(new V(72,204),new V(76,207));
            Check(!ring.Hit(hole,true) && !ring.Hit(edge,false) && ring.Hit(edge,true) && ring.Hit(ring.Bounds,false),"window, crossing and empty hole");
            Check(ring.Paths.Sum(p=>CadPath.Fit(p,1).Points.Count)<=10,"compact arcs");
            Check(art.Items.Count(s=>s.Group==2)==5 && art.Items.Where(s=>s.Group!=0).Select(s=>s.Group).Distinct().Count()==2,"outermost groups only");
            VerifyPlacement(ring);
            Run(art,"color",new Settings());
            Run(art,"edges",new Settings{Fill=FillMode.Edges});
            Run(art,"both",new Settings{Fill=FillMode.Both,Mask=MaskMode.All,Blocks=BlockMode.All});
            Run(art,"group",new Settings{Mask=MaskMode.Groups,Blocks=BlockMode.Groups});
            Run(art,"contour",new Settings{Mask=MaskMode.Contour});
            Run(art,"outlined",new Settings{Editable=false});
            if (File.Exists(FileIn("original/baseline.dwg"))) Verify("original/baseline");
            else if (File.Exists(FileIn("baseline.dwg"))) Verify("baseline");
            var db=Application.DocumentManager.MdiActiveDocument.Database;
            before=Count(db);
            var fake=new Item{Text=new LabelData{Value="no outline"}};
            bool rejected=false;
            try { new Drawing(db,new Settings{Editable=false}).Insert(new List<Item>{ring,fake},Matrix3d.Identity); }
            catch (InvalidOperationException) { rejected=true; }
            Log("Drawing rollback before="+before+" after="+Count(db)+" undo="+db.UndoRecording);
            Check(rejected && Count(db)==before,"write error rolls back earlier entities in the active drawing");
            new Drawing(db,new Settings{Blocks=BlockMode.All,Mask=MaskMode.All,Scale=100,Anchor=6}).Insert(art.Items,Matrix3d.Identity);
            Check(Count(db)==before+1,"one whole block");
        }
        catch(Exception ex){Log("FAIL host "+ex);}
    }

    static void VerifyPlacement(Item ring)
    {
        using (var db=new Database(true,true))
        {
            for(int i=0;i<9;i++)
            {
                var options=new Settings{Anchor=i,Scale=10,Fill=FillMode.Edges};
                var move=Matrix3d.Displacement(new Vector3d(30,40,0));
                new Drawing(db,options).Insert(new List<Item>{ring},move);
                using (var tr=db.TransactionManager.StartTransaction())
                {
                    var lines=Entities(tr,db.CurrentSpaceId).OfType<Polyline>().ToList();
                    var ext=lines[lines.Count-2].GeometricExtents;
                    var bounds=new Box(new V(ext.MinPoint.X,ext.MinPoint.Y),new V(ext.MaxPoint.X,ext.MaxPoint.Y));
                    if ((bounds.Anchor(i)-new V(30,40)).Length>.03 || Math.Abs(bounds.W-300)>.03)
                        throw new Exception("bad anchor "+i+" width "+bounds.W);
                }
            }
            Check(Count(db)==18,"nine anchors, scale 10 and insertion at (30,40)");
            Check(!db.UndoRecording,"side database recording remains disabled after successful insert");
            var fake=new Item{Text=new LabelData{Value="no outline"}};
            bool rejected=false;
            try { new Drawing(db,new Settings{Editable=false}).Insert(new List<Item>{ring,fake},Matrix3d.Identity); }
            catch (InvalidOperationException) { rejected=true; }
            Log("Side rollback before=18 after="+Count(db)+" undo="+db.UndoRecording);
            Check(rejected && Count(db)==18 && !db.UndoRecording,"write error rolls back and restores disabled undo");
        }
    }

    [CommandMethod("XYD_CDR_UNDO")]
    public void CheckUndo()
    {
        try { Check(Count(Application.DocumentManager.MdiActiveDocument.Database)==before,"one U"); }
        catch(Exception ex){Log("FAIL "+ex);}
        Log("DONE");
    }
}
