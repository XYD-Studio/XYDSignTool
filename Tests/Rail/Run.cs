using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.Geometry;
using Autodesk.AutoCAD.Runtime;
using Ap=Autodesk.AutoCAD.ApplicationServices.Core.Application;
using XYDSignTool.Rail;

public class RailTest
{
    static string dir=Path.GetDirectoryName(typeof(RailTest).Assembly.Location);
    public static void Log(string s){File.AppendAllText(Path.Combine(dir,"report.txt"),s+"\n");}
    static void Test(bool cond,string msg){if(!cond)throw new System.Exception(msg);Log("OK "+msg);}
    static void Run(Database db,Action<Drawing> fn){
        using(var t=db.TransactionManager.StartTransaction()){fn(new Drawing(db,t));t.Commit();}
    }
    static void Add(Database db,int tint){
        Run(db,d=>{
            var models=Enumerable.Range(0,3).Select(k=>new Sign(k){Tint=tint>0}).ToArray();
            var defs=d.Prepare(models);
            foreach(var s in models){
                var id=defs[s.Key];
                for(int i=0;i<Sign.States[s.Kind].Length;i++){
                    s.Id=ObjectId.Null;s.State=i;
                    if(s.Kind==0&&i>=6)s.Size[0]=1500;
                    double x=new double[]{0,5900,14500}[s.Kind];
                    double y=-i*(s.Kind==0?1000:s.Kind==1?2300:1400);
                    var br=d.Place(s,id,new Point3d(x,y,0),db.CurrentSpaceId);
                    var ats=Sign.Attributes(d.Tr,br);
                    Log(br.Handle+" "+s.State+" "+string.Join(" ",ats.Values.Where(a=>a.Visible&&!a.Invisible).Select(a=>a.Tag+"="+a.TextString)));
                }
            }
            foreach(string name in new[]{Sign.Chinese,Sign.English}){
                var st=d.Get<TextStyleTableRecord>(d.Get<TextStyleTable>(db.TextStyleTableId)[name]);
                Log(st.Name+" "+st.Font.TypeFace+" "+st.FileName);
            }
        });
    }
    static void Check(Database db){
        Run(db,d=>{
            var ids=d.All().ToArray();
            Test(ids.Length==18,"18 signs");
            int i=0;
            foreach(var id in ids){
                var s=d.Load(id,false);
                var br=d.Get<BlockReference>(id);
                var visible=Sign.Attributes(d.Tr,br).Values.Where(a=>a.Visible&&!a.Invisible);
                Log(i+" "+s.State+" "+string.Join(",",visible.Select(a=>a.Tag)));
                i++;
            }
        });
    }
    [CommandMethod("XYDRAILTEST")]
    public static void MainRun(){
        var db=Ap.DocumentManager.MdiActiveDocument.Database;
        File.WriteAllText(Path.Combine(dir,"report.txt"),"start\n");
        try{
            Add(db,0);Check(db);
            Log("SAMPLES");
            Extra(db);
            TextTest(db);
            LayoutTest(db);
            Log("DONE");
        }catch(System.Exception e){Log(e.ToString());}
    }
    static string Target(string p)=>Path.Combine(dir,p+".dwg");
    static void Extra(Database db){
        db.UpdateExt(true);
        Delivery.Copy(db,Target("outline"),true);Log("OUTLINE");
        Delivery.Copy(db,Target("color"),false,null,true);Log("COLOR");
        Delivery.Copy(db,Target("both"),true,null,true);Log("BOTH");
        Check(db);
        using(var copy=db.Wblock())Edit(copy);
    }
    static void Edit(Database db){
        ObjectId first=ObjectId.Null;
        Run(db,d=>{
            first=d.All().First();
            var br=d.Get<BlockReference>(first);Drawing.Write(br);
            var s=d.Load(first);s.Size[0]=1000;s.Parameters(br,true);
        });
        Run(db,d=>d.Refresh(new[]{first}));
        Run(db,d=>{
            var br=d.Get<BlockReference>(first);Drawing.Write(br);
            br.TransformBy(Matrix3d.Scaling(2,br.Position));
        });
        Run(db,d=>d.Refresh(new[]{first}));
        Run(db,d=>{
            var br=d.Get<BlockReference>(first);
            var attrs=Sign.Attributes(d.Tr,br);
            Test(attrs["标识宽度"].TextString=="1000"&&attrs["标识高度"].TextString=="600","local size 1000 x 600");
            var ex=br.GeometricExtents;
            Log("world "+(ex.MaxPoint-ex.MinPoint));
            var width=attrs["标识宽度"];Drawing.Write(width);width.TextString="1150";
        });
        Run(db,d=>d.Refresh(new[]{first}));
        Run(db,d=>{
            var s=d.Load(first,false);Test(s.Size[0]==1150,"reverse width");
            var attrs=Sign.Attributes(d.Tr,d.Get<BlockReference>(first));
            var cn=attrs["01主中文"];Drawing.Write(cn);cn.TextString="无障碍卫生间";
            var en=attrs["01主英文"];Drawing.Write(en);en.TextString="Accessible Restroom";
        });
        Run(db,d=>d.Refresh(new[]{first}));
        Run(db,d=>{
            var list=d.All().Select(id=>d.Load(id,false)).ToList();
            var changed=list.Single(s=>s.Text[0]=="无障碍卫生间");
            Test(changed.Text[2]==changed.Text[0]&&changed.Text[3]==changed.Text[1],"long shared text");
            var s1=list.First(s=>s.Kind==1);
            s1.Sync(3,true);s1.Edit(16,"候车厅入口",false);
            s1.Edit(0,"东进站口",true);
            Test(s1.Mask==((1<<0)|(1<<6)|(1<<12))&&s1.Text[16]=="候车厅入口"&&s1.Text[12]=="东进站口","partial curve");
            d.Replace(new[]{s1});
        });
        db.SaveAs(Target("edit"),DwgVersion.AC1032);
        Delivery.Copy(db,Target("edited-out"),true);
    }
    static void TextTest(Database source){
        using(var db=source.Wblock()){
            Run(db,d=>{
                var space=d.Get<BlockTableRecord>(db.CurrentSpaceId);Drawing.Write(space);
                var styles=d.Get<TextStyleTable>(db.TextStyleTableId);
                var a=new DBText{TextStyleId=styles[Sign.English],Height=330,Position=new Point3d(0,2500,0),
                    TextString="B8O 2026",Rotation=.10,Oblique=.12,WidthFactor=.85};
                space.AppendEntity(a);d.Tr.AddNewlyCreatedDBObject(a,true);
                var m=new MText{TextStyleId=styles[Sign.Chinese],TextHeight=310,Location=new Point3d(7000,3700,0),
                    Contents=@"进站口\P卫生间 808",Rotation=-.08,Width=4200};
                space.AppendEntity(m);d.Tr.AddNewlyCreatedDBObject(m,true);
            });
            db.SaveAs(Target("text"),DwgVersion.AC1032);
            Run(db,d=>{
                var space=d.Get<BlockTableRecord>(db.CurrentSpaceId);
                foreach(var id in space.Cast<ObjectId>().ToList()){
                    var obj=d.Get<Entity>(id);
                    if(obj is DBText||obj is MText)TextOutline.Convert(d,obj);
                }
            });
            db.SaveAs(Target("textout"),DwgVersion.AC1032);
            Log("TEXT OK");
        }
    }
    static void LayoutTest(Database source){
        using(var db=source.Wblock()){
            Run(db,d=>{
                var s=new Sign(0);
                d.Place(s,d.Prepare(new[]{s})[s.Key],new Point3d(20,40,0),SymbolUtilityServices.GetBlockPaperSpaceId(db));
            });
            Run(db,d=>{
                var batch=d.All().Select(id=>d.Load(id)).ToList();
                Test(batch.Count==19,"model + layout");
                foreach(var s in batch){s.Tint=true;s.Cn="宋体";s.En="Times New Roman";}
                d.Replace(batch);
            });
            Run(db,d=>{
                var batch=d.All().Select(id=>d.Load(id)).ToList();
                Test(batch.All(s=>s.Tint&&s.Cn=="宋体"),"font + color");
                foreach(var s in batch)s.Tint=false;
                d.Replace(batch);
            });
            Run(db,d=>Test(d.All().Select(id=>d.Load(id)).All(s=>!s.Tint),"remove color"));
            int tick=0;
            try{Delivery.Copy(db,Target("cancel"),true,()=>{if(++tick>23)throw new OperationCanceledException();});}
            catch(OperationCanceledException){Test(!File.Exists(Target("cancel")),"cancel no output");}
            Run(db,d=>Test(d.All().All(id=>d.Load(id).Mask==0),"cancel snapshot unchanged"));
        }
    }
    static ObjectId firstId;
    [CommandMethod("XYDGRIP")]
    public static void Grip(){
        Run(Ap.DocumentManager.MdiActiveDocument.Database,d=>{
            firstId=d.All().First();
            var br=d.Get<BlockReference>(firstId);Drawing.Write(br);
            var s=d.Load(firstId);s.Size[0]=1000;s.Parameters(br,true);
        });
    }
    [CommandMethod("XYDGRIPCHECK")]
    public static void GripCheck(){
        Run(Ap.DocumentManager.MdiActiveDocument.Database,d=>{
            var br=d.Get<BlockReference>(firstId);
            Log("AUTO WIDTH "+Sign.Attributes(d.Tr,br)["标识宽度"].TextString);
            var at=Sign.Attributes(d.Tr,br)["01主中文"];
            Drawing.Write(at);at.TextString="无障碍卫生间";
        });
    }
    [CommandMethod("XYDGRIPFINAL")]
    public static void GripFinal(){
        Run(Ap.DocumentManager.MdiActiveDocument.Database,d=>{
            Log("AUTO TEXT "+d.All().Select(id=>d.Load(id,false)).Count(s=>s.Text[2]=="无障碍卫生间"));
        });
    }
    [CommandMethod("XYDRAILPERF")]
    public static void Perf(){
        foreach(int size in new[]{100,1000}){
            using(var db=new Database(true,true)){
                var watch=Stopwatch.StartNew();
                Run(db,d=>{
                    var models=Enumerable.Range(0,6).Select(j=>new Sign(0)).ToArray();
                    for(int j=1;j<models.Length;j++)models[j].Edit(0,"卫生间"+j,false);
                    var defs=d.Prepare(models);
                    for(int i=0;i<size;i++){
                        var s=models[i%6];s.Id=ObjectId.Null;
                        d.Place(s,defs[s.Key],new Point3d(i%25*3000,-i/25*900,0),db.CurrentSpaceId);
                    }
                });
                Log("perf "+size+" place "+watch.ElapsedMilliseconds);
                for(int n=0;n<2;n++){
                    watch.Restart();
                    var filename=Target("perf"+size);
                    int count=Delivery.Copy(db,filename,true);
                    Log("perf "+count+" curves "+watch.ElapsedMilliseconds+" ms "+new FileInfo(filename).Length+" bytes "+Process.GetCurrentProcess().PeakWorkingSet64/1048576+" MiB");
                }
            }
        }
    }
}
