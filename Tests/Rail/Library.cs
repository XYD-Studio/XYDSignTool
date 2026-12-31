using System;
using System.IO;
using System.Linq;
using System.Diagnostics;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.Geometry;
using Autodesk.AutoCAD.Runtime;
using Ap=Autodesk.AutoCAD.ApplicationServices.Core.Application;
using XYDSignTool.Rail;
public class RailAll
{
    static readonly string Dir=Path.GetDirectoryName(typeof(RailAll).Assembly.Location);
    static string PathOf(string n)=>Path.Combine(Dir,n+".dwg");
    static void SetOpeningView(string name){
        using(var db=new Database(false,true)){
            db.ReadDwgFile(PathOf(name),FileOpenMode.OpenForReadAndAllShare,true,"");db.CloseInput(true);
            Run(db,d=>{
                var vp=d.Get<ViewportTableRecord>(d.Get<ViewportTable>(db.ViewportTableId)["*Active"]);
                Drawing.Write(vp);vp.GridEnabled=false;vp.CenterPoint=new Point2d(38200,-52700);vp.Width=202000;vp.Height=113000;
            });
            db.SaveAs(PathOf(name+"-view"),DwgVersion.AC1032);
        }
    }
    [CommandMethod("XYDRAILSETVIEW")]
    public static void SetOpeningViews(){
        foreach(var name in new[]{"lib","color","curves","final"})SetOpeningView(name);
    }
    static void Log(string m){File.AppendAllText(Path.Combine(Dir,"all.txt"),m+"\n");}
    static void Check(bool flag,string detail){if(!flag)throw new System.Exception(detail);}
    static void Run(Database db,Action<Drawing> f){
        using(var tr=db.TransactionManager.StartTransaction()){f(new Drawing(db,tr));tr.Commit();}
    }
    static void CheckMasks(Drawing d,BlockReference br,bool enabled){
        int count=0;bool seen=false;
        var frames=new System.Collections.Generic.List<Extents3d>();
        var masks=new System.Collections.Generic.List<Extents3d>();
        foreach(ObjectId id in d.Get<BlockTableRecord>(br.BlockTableRecord)){
            var e=d.Get<Entity>(id);if(!e.Visible)continue;
            if(e is Wipeout){count++;masks.Add(e.GeometricExtents);Check(!seen,"mask order "+br.Handle);}
            else {seen=true;if(e is Polyline)frames.Add(e.GeometricExtents);}
            Check(!(e is ProxyEntity),"proxy");
        }
        Check(enabled==(count>0),"mask "+br.Handle+" "+count);
        if(count==0)return;
        var sign=d.Load(br.ObjectId,false);
        if(sign.Kind>=27&&sign.Kind<59){
            var m=masks.Single();
            Check(Math.Abs(m.MaxPoint.X-m.MinPoint.X-sign.Size[0])<.2&&Math.Abs(m.MaxPoint.Y-m.MinPoint.Y-sign.Size[1])<.2,"mask size "+br.Handle);
            return;
        }
        var bounds=frames[0];foreach(var e in frames.Skip(1))bounds.AddExtents(e);
        var total=masks[0];foreach(var e in masks.Skip(1))total.AddExtents(e);
        Check(total.MinPoint.DistanceTo(bounds.MinPoint)<.15&&total.MaxPoint.DistanceTo(bounds.MaxPoint)<.15,"mask extent "+br.Handle+" "+total+" vs "+bounds);
        if(count>1)foreach(var e in masks)Check(frames.Any(b=>b.MinPoint.DistanceTo(e.MinPoint)<.1&&b.MaxPoint.DistanceTo(e.MaxPoint)<.1),"panel mask");
    }
    static void CheckLib(Database db){
        using(var tr=db.TransactionManager.StartTransaction()){
            var d=new Drawing(db,tr);
            var ids=d.All().ToList();
            Check(ids.Count==275,"instances "+ids.Count);
            foreach(var id in ids){
                var br=d.Get<BlockReference>(id);
                var s=d.Load(id,false);Drawing.Write(br);
                Log("test "+s.Kind+" "+s.State+" "+br.Handle);
                var def=d.Get<BlockTableRecord>(br.DynamicBlockTableRecord);
                Check(!def.Explodable&&def.BlockScaling==BlockScaling.Uniform,"protection");
                CheckMasks(d,br,true);
                int page=s.State;
                var sizes=(double[])s.Size.Clone();
                if(s.Screen){
                    var gs=new GripDataCollection();br.GetGripPoints(gs,1,6,Vector3d.ZAxis,(GetGripPointsFlags)0);
                    bool hasL=false,hasR=false;
                    foreach(GripData g in gs){
                        double x=g.GripPoint.X-br.Position.X;
                        if(x<-s.Size[2]*.5-.1)hasL=true;
                        if(x>s.Size[2]*.5+.1)hasR=true;
                    }
                    Check(s.Kind==21&&page>=3&&page<=5?hasL&&hasR:hasL==s.Indices.Any(i=>s.Page(i)==page&&s.Map[i][0].EndsWith("L"))&&hasR==s.Indices.Any(i=>s.Page(i)==page&&s.Map[i][0].EndsWith("R")),"grip side");
                }
                if(!s.Fixed)foreach(int i in s.Dims.Where(i=>i<4))s.Size[i]*=i%2==0?.68:.84;
                s.Parameters(br,true);
                var read=d.Load(id,false);
                Check(s.Dims.All(i=>Math.Abs(read.Size[i]-s.Size[i])<.01),"size "+string.Join(",",read.Size));
                CheckMasks(d,br,true);
                s.State=(page+1)%Sign.States[s.Kind].Length;
                s.Parameters(br,true);CheckMasks(d,br,true);
                s.State=page;s.Size=sizes;s.Parameters(br,true);CheckMasks(d,br,true);
            }
            tr.Abort();
        }
        Log("PASS 275");
    }
    // Rebuild only the uncoloured sample after an ink-only change.
    [CommandMethod("XYDINKTEST")]
    public static void InkTest(){
        var db=Ap.DocumentManager.MdiActiveDocument.Database;
        File.WriteAllText(Path.Combine(Dir,"all.txt"),"Ink test\n");
        try{
            Run(db,d=>Check(d.PlaceLibrary(Point3d.Origin)==275,"instance count"));
            db.UpdateExt(true);
            Delivery.Copy(db,PathOf("lib"),false);
            SetOpeningView("lib");
            CheckLib(db);
        }catch(System.Exception ex){Log(ex.ToString());}
    }
    [CommandMethod("XYDALLTEST")]
    public static void Test(){
        File.WriteAllText(Path.Combine(Dir,"all.txt"),"Start\n");
        var db=Ap.DocumentManager.MdiActiveDocument.Database;
        try{
            var watch=Stopwatch.StartNew();
            Run(db,d=>{int n=d.PlaceLibrary(Point3d.Origin);Log("placed "+n+" "+watch.ElapsedMilliseconds);});
            db.UpdateExt(true);
            Delivery.Copy(db,PathOf("lib"),false);Log("Editable");
            Delivery.Copy(db,PathOf("color"),false,null,true);Log("Color");
            Delivery.Copy(db,PathOf("curves"),true,null,true);Log("Curves");
            Delivery.Copy(db,PathOf("final"),true,null,true,true);Log("Final");
            SetOpeningViews();
            CheckLib(db);
            using(var copy=db.Wblock()){
                Run(copy,d=>{
                    var list=d.All().Select(id=>d.Load(id)).ToList();
                    foreach(var sign in list){sign.Tint=true;sign.Wipe=false;}
                    d.Replace(list);
                });
                Run(copy,d=>{
                    foreach(var id in d.All()){var s=d.Load(id);Check(!s.Wipe&&s.Tint,"color only");CheckMasks(d,d.Get<BlockReference>(id),false);}
                });
                Log("PASS color only");
            }
        }catch(System.Exception ex){Log(ex.ToString());}
    }
}
