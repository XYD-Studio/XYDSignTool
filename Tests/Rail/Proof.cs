using System;
using System.Linq;
using System.IO;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.Geometry;
using Autodesk.AutoCAD.Runtime;
using Ap=Autodesk.AutoCAD.ApplicationServices.Core.Application;
using XYDSignTool.Rail;
public class Proof
{
    static readonly string Dir=Path.GetDirectoryName(typeof(Proof).Assembly.Location);
    static void Log(string m){File.AppendAllText(Path.Combine(Dir,"compare.txt"),m+"\n");}
    static void Ensure(bool pass,string note){if(!pass)throw new InvalidDataException(note);}
    [CommandMethod("XYDRAILPROOFALL")]
    public static void Check(){
        File.WriteAllText(Path.Combine(Dir,"compare.txt"),"Proof\n");
        foreach(string name in new[]{"lib","color","curves","final","AllFinal275_t3"}){
            string path=Path.Combine(Dir,name+".dwg");
            if(File.Exists(Path.Combine(Dir,name+"-view.dwg")))path=Path.Combine(Dir,name+"-view.dwg");
            Ensure(File.Exists(path),"missing delivery "+name);
            try{
                bool plain=name=="final"||name.EndsWith("_t3");
                if(plain)FinalState.Verify(path,275,187);
                else if(name=="curves")Delivery.Verify(path,275);
                using(var db=new Database(false,true)){
                    db.ReadDwgFile(path,FileOpenMode.OpenForReadAndAllShare,true,"");db.CloseInput(true);
                    int qty=XYDSignTool.SignExtractor.ExtractFromDatabase(db,true).Count;
                    using(var t=db.TransactionManager.StartTransaction()){
                        var d=new Drawing(db,t);
                        var vp=d.Get<ViewportTableRecord>(d.Get<ViewportTable>(db.ViewportTableId)["*Active"]);
                        int masters=d.Get<BlockTable>(db.BlockTableId).Cast<ObjectId>().Count(id=>d.Get<BlockTableRecord>(id).IsDynamicBlock);
                        int masks=0,count=0;
                        var space=d.Get<BlockTableRecord>(SymbolUtilityServices.GetBlockModelSpaceId(db));
                        foreach(ObjectId id in space){
                            if(!(d.Get<Entity>(id) is BlockReference br))continue;
                            count++;
                            var def=d.Get<BlockTableRecord>(br.BlockTableRecord);
                            int k=0;
                            foreach(ObjectId child in def){
                                var e=d.Get<Entity>(child);if(!e.Visible)continue;
                                if(e is Wipeout)k++;
                                Ensure(!(e is ProxyEntity),"proxy");
                            }
                            Ensure(k>0,"missing wipeout");
                            masks+=k;
                            if(!plain){
                                var s=d.Load(id,false);
                                Ensure(s.Wipe&&s.Tint==(name!="lib"),"appearance");
                                Drawing.Write(br);
                                s.State=(s.State+1)%s.Pages.Length;
                                if(!s.Fixed)s.Size[0]*=.8;
                                s.Parameters(br,true);
                                var reloaded=d.Load(id,false);
                                Ensure(s.State==reloaded.State&&Math.Abs(reloaded.Size[0]-s.Size[0])<.01,"dynamic");
                            }
                        }
                        Log(name+" "+db.OriginalFileVersion+" "+vp.CenterPoint+" "+vp.Width+" "+vp.Height+" qty "+qty+" count "+count+" masks "+masks+" dyn masters "+masters);
                        Ensure(count==275&&qty==0,"scope");
                        t.Abort();
                    }
                }
            }catch(System.Exception ex){Log(name+" "+ex);}
        }
        try{
            var db=Ap.DocumentManager.MdiActiveDocument.Database;
            using(var t=db.TransactionManager.StartTransaction()){
                var d=new Drawing(db,t);var space=d.Get<BlockTableRecord>(db.CurrentSpaceId);Drawing.Write(space);
                for(int i=-2;i<=2;i++){
                    var l=new Line(new Point3d(-1700,100*i,0),new Point3d(1700,100*i,0)){ColorIndex=1};
                    space.AppendEntity(l);t.AddNewlyCreatedDBObject(l,true);
                }
                var s=new Sign(0);
                d.Place(s,d.Prepare(new[]{s})[s.Key],Point3d.Origin,space.ObjectId);
                t.Commit();
            }
            Delivery.Copy(db,Path.Combine(Dir,"line.dwg"),false);
            using(var t=db.TransactionManager.StartTransaction()){
                var d=new Drawing(db,t);var s=d.Load(d.All().Single());
                s.Wipe=false;d.Replace(new[]{s});t.Commit();
            }
            Delivery.Copy(db,Path.Combine(Dir,"noLineMask.dwg"),false);
            Log("Line test drawings created");
            using(var t=db.TransactionManager.StartTransaction()){
                var d=new Drawing(db,t);
                var variants=new[]{new Sign(4),new Sign(4),new Sign(5),new Sign(6),new Sign(8)};
                for(int n=0;n<variants.Length;n++){
                    var s=variants[n];var tag=n==1?"编号":s.Kind==4?"括号":"编号";
                    s.Edit(s.Indices.First(i=>s.Map[i][1].EndsWith(tag)),"",false);
                    var refId=d.Prepare(new[]{s})[s.Key];var br=d.Place(s,refId,Point3d.Origin,db.CurrentSpaceId);
                    var reloaded=d.Load(br.ObjectId);
                    Ensure(s.Text.SequenceEqual(reloaded.Text),"number missing");
                    s.Mask=s.Full;d.Replace(new[]{s});
                }
                t.Abort();
                Log("PASS optional number and floor suffix with and without outlines");
            }
        }catch(System.Exception ex){Log(ex.ToString());}
        try{
            using(var ui=new RailDialog("XYD-进站口标识  ·  选中文字转曲","转为填充")){
                var s=new Sign(1){State=1};
                var fields=ui.CurveRows(s,out var group);
                Ensure(fields.Count==6,"checkbox count");
                ui.TopLevel=false;
                using(var host=new System.Windows.Forms.Panel{Size=ui.Size}){
                  host.Controls.Add(ui);host.CreateControl();ui.Show();ui.PerformLayout();
                  using(var pic=new System.Drawing.Bitmap(ui.Width,ui.Height)){
                    ui.DrawToBitmap(pic,new System.Drawing.Rectangle(0,0,ui.Width,ui.Height));
                    pic.Save(Path.Combine(Dir,"dialog.png"));
                  }
                }
                Log("Dialog rendered");
            }
        }catch(System.Exception ex){Log(ex.ToString());}
    }
}
