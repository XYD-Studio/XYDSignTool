using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.Geometry;
using Autodesk.AutoCAD.Runtime;
using Ap=Autodesk.AutoCAD.ApplicationServices.Core.Application;
using XYDSignTool.Rail;

public class RailAdjust
{
    static readonly string Dir=Path.GetDirectoryName(typeof(RailAdjust).Assembly.Location);
    static void Check(bool ok,string note){if(!ok)throw new InvalidDataException(note);}
    [CommandMethod("XYDTRAINCACHE")]
    public static void TrainCache(){
        var db=Ap.DocumentManager.MdiActiveDocument.Database;
        using(var t=db.TransactionManager.StartTransaction()){
            var d=new Drawing(db,t);
            var train=new Sign(57);
            foreach(bool wipe in new[]{true,false})
            foreach(bool tint in new[]{true,false}){
                train.Tint=tint;train.Wipe=wipe;
                var def=d.Prepare(new[]{train})[train.Key];
                for(int i=0;i<82;i++){
                    train.Id=ObjectId.Null;train.State=i;
                    d.Place(train,def,new Point3d(400*i,(wipe?0:600)+(tint?0:300),0),db.CurrentSpaceId);
                }
            }
            t.Commit();
        }
        db.SaveAs(Path.Combine(Dir,"Coaches.dwg"),DwgVersion.AC1032);
    }
    static void Run(Database db,Action<Drawing> action){
        using(var t=db.TransactionManager.StartTransaction()){
            action(new Drawing(db,t));t.Commit();
        }
    }
    [CommandMethod("XYDROWTEST")]
    public static void RowTest(){
        var db=Ap.DocumentManager.MdiActiveDocument.Database;
        var path=Path.Combine(Dir,"rows.txt");
        File.WriteAllText(path,"Row test\n");
        ObjectId a=ObjectId.Null,b=ObjectId.Null;
        Run(db,d=>{
            d.PlaceCoaches(new Sign(57),Point3d.Origin,new[]{4,5},35);
            var ms=d.Get<BlockTableRecord>(db.CurrentSpaceId);
            var rows=ms.Cast<ObjectId>().Select(id=>d.Get<BlockReference>(id)).ToList();
            Check(rows.Count==2&&rows[1].Position.Y==-235,"rows");
            var copy=new BlockReference(new Point3d(0,500,0),rows[0].BlockTableRecord);
            a=rows[0].ObjectId;
            b=ms.AppendEntity(copy);d.Tr.AddNewlyCreatedDBObject(copy,true);
        });
        Run(db,d=>{
            var ids=d.SelectedRows(new[]{a},false,true).ToArray();
            Check(ids.Length==8,"member count");
            var models=ids.Select(id=>d.Load(id)).ToArray();
            foreach(var s in models)s.Tint=true;
            d.Replace(models);
        });
        Run(db,d=>{
            var changed=d.Get<BlockReference>(a);
            Check(changed.BlockTableRecord!=d.Get<BlockReference>(b).BlockTableRecord,"isolated copy");
            var items=d.All().Select(id=>d.Load(id)).ToList();
            Check(items.Count==24&&items.Count(s=>s.Tint)==8,"isolated tints");
            Check(items.Where(s=>s.Tint).Select(s=>s.State).OrderBy(i=>i).SequenceEqual(Enumerable.Range(66,8)),"state");
            var remain=items.Where(s=>!s.Tint).ToList();
            foreach(var s in remain)s.Tint=true;
            d.Replace(remain);
        });
        Run(db,d=>Check(d.All().Count(id=>d.Load(id).Tint)==24,"all rows"));
        File.AppendAllText(path,"PASS three row references, isolated selected copy, whole drawing\n");
        Delivery.Copy(db,Path.Combine(Dir,"rows.dwg"),false);
        Delivery.Copy(db,Path.Combine(Dir,"rows-final.dwg"),true,null,true,true);
        File.AppendAllText(path,"PASS row delivery and final state\n");
    }
    [CommandMethod("XYDREFRESH1228")]
    public static void Upgrade(){
        var db=Ap.DocumentManager.MdiActiveDocument.Database;
        var path=Path.Combine(Dir,"upgrade.txt");
        File.WriteAllText(path,"Rail1228 refresh\n");
        Run(db,d=>{
            var s=d.All().Select(id=>d.Load(id,false)).First(sign=>sign.Kind==50);
            int word=Array.IndexOf(s.Text,"Bewareo Of Gap");
            Check(word>=0,"previous data");
            var br=d.Get<BlockReference>(s.Id);
            var attr=Sign.Attributes(d.Tr,br)[s.Map[word][1]];
            Drawing.Write(attr);attr.TextString="Custom Caption";
            d.Refresh(d.All().ToArray(),true);
        });
        Run(db,d=>{
            var ids=d.All().ToArray();
            Check(ids.Length==238,"upgrade count");
            var items=ids.Select(id=>d.Load(id,false)).ToList();
            Check(items.Where(s=>s.Kind==50).All(s=>s.Text.Contains("Custom Caption")),"custom");
            Check(items.Where(s=>s.Kind==30).All(s=>s.Text.Contains("Restrooms")&&!s.Text.Contains("Reatrooms")),"correction");
            d.Refresh(ids,true);
            Check(ids.SequenceEqual(d.All()),"second refresh");
        });
        File.AppendAllText(path,"PASS 238, correction, custom override and idempotence\n");
    }
    [CommandMethod("XYDGUIDEOLD")]
    public static void PreviousGuide(){
        var db=Ap.DocumentManager.MdiActiveDocument.Database;
        var path=Path.Combine(Dir,"guides.txt");
        File.WriteAllText(path,"Previous 238 signs\n");
        Run(db,d=>{
            var all=d.All().Select(id=>d.Load(id,false)).ToList();
            Check(all.Count==238,"initial count");
            var exit=all.First(s=>s.Kind==19);
            Check(exit.Legacy&&exit.Map.Length==16,"exit migration");
            var attrs=Sign.Attributes(d.Tr,d.Get<BlockReference>(exit.Id));
            var at=attrs["01主英文"];Drawing.Write(at);at.TextString="East Exit";
            var guide=all.Single(s=>s.Kind==22&&s.State==1);
            Check(guide.OldGuide&&guide.Pages.Length==4&&guide.Text.Length==32,"old template");
            var num=Sign.Attributes(d.Tr,d.Get<BlockReference>(guide.Id))["02左编号二"];
            Drawing.Write(num);num.TextString="12";
            d.Refresh(d.All().ToList(),true);
        });
        Run(db,d=>{
            var ids=d.All().ToArray();
            var signs=ids.Select(id=>d.Load(id)).ToList();
            var guides=signs.Where(s=>s.Kind==22).OrderBy(s=>s.State).ToList();
            Check(guides.Select(s=>s.State).SequenceEqual(new[]{0,1,2,3})&&guides.All(s=>s.OldGuide),"preserve guide variants");
            Check(guides[1].Text[Array.FindIndex(guides[1].Map,m=>m[1]=="02左编号二")]=="12","preserve edited second number");
            Check(signs.Single(s=>s.Kind==50).Text.Contains("Beware of Gap"),"correct gap");
            var exit=signs.Single(s=>s.Kind==19&&s.State==0);
            Check(exit.Text[15]=="East Exit"&&!exit.Legacy,"new exit linked caption");
            exit.State=7;var br=d.Get<BlockReference>(exit.Id);Drawing.Write(br);exit.Parameters(br,true);
            Check(d.Load(exit.Id,false).State==7,"new state in old block");
            d.Refresh(ids,true);Check(ids.SequenceEqual(d.All()),"refresh twice");
            var guide=new Sign(22);
            Check(!guide.OldGuide&&guide.Pages.Length==3&&guide.Map.Length==21,"new guide count");
            guide.Edit(Array.FindIndex(guide.Map,m=>m[1]=="01左编号"),"10",false);
            Check(guide.Indices.All(i=>!guide.Map[i][1].EndsWith("编号")||guide.Text[i]==(guide.Map[i][1].Contains("左")?"10":"1")),"independent sides");
            d.Place(guide,d.Prepare(new[]{guide})[guide.Key],new Point3d(90000,0,0),db.CurrentSpaceId);
            var solo=new Sign(58);solo.Edit(1,"15",false);
            Check(solo.Pages.Length==2&&solo.Text.Count(t=>t=="15")==2,"two number orders");
            d.Place(solo,d.Prepare(new[]{solo})[solo.Key],new Point3d(90000,-2000,0),db.CurrentSpaceId);
            foreach(var s in guides)s.Tint=true;
            d.Replace(guides);
        });
        File.AppendAllText(path,"PASS 238, revised captions, 8th linked exit, old/new guides coexist, 2nd number preserved, refresh twice\n");
        Delivery.Copy(db,Path.Combine(Dir,"mixed.dwg"),true);
        Delivery.Verify(Path.Combine(Dir,"mixed.dwg"),240);
        File.AppendAllText(path,"PASS mixed guide export, 240 dynamic instances\n");
    }

    [CommandMethod("XYDGUIDECURVES")]
    public static void PreviousCurves(){
        var db=Ap.DocumentManager.MdiActiveDocument.Database;
        Run(db,d=>{
            d.Refresh(d.All().ToList(),true);
            var signs=d.All().Select(id=>d.Load(id,false)).ToList();
            Check(signs.Count==238&&signs.All(s=>s.Mask==s.Full),"outlines");
            Check(signs.Single(s=>s.Kind==50).Text.Contains("Mind the Gap"),"frozen caption");
            Check(signs.Where(s=>s.Kind==19).All(s=>s.Text.Length==16&&s.Outlined(15)),"frozen exit");
        });
        File.WriteAllText(Path.Combine(Dir,"guidecurves.txt"),"PASS 238 outlines and frozen fonts preserved\n");
    }
    [CommandMethod("XYDLONGTEST")]
    public static void LongTest(){
        var db=Ap.DocumentManager.MdiActiveDocument.Database;
        Run(db,d=>{
            foreach(var row in new[]{0,1}){
                var s=new Sign(row==0?35:31){Tint=true};
                d.Place(s,d.Prepare(new[]{s})[s.Key],new Point3d(0,-row*300,0),db.CurrentSpaceId);
                s.Id=ObjectId.Null;
                int index=Array.FindIndex(s.Map,m=>m[1].EndsWith(row==0?"中文":"英文"));
                s.Edit(index,row==0?"为确保安全请勿翻越栏杆":"Caution, Slippery Surface When Wet",false);
                d.Place(s,d.Prepare(new[]{s})[s.Key],new Point3d(750,-row*300,0),db.CurrentSpaceId);
            }
        });
        db.UpdateExt(true);Delivery.Copy(db,Path.Combine(Dir,"long.dwg"),false);
    }
    [CommandMethod("XYDBGTEST")]
    public static void Measure(){
        var path=Path.Combine(Dir,"timing.txt");
        var doc=Ap.DocumentManager.MdiActiveDocument;
        var db=doc.Database;
        File.WriteAllText(path,"238 signs, elapsed ms including commit and regen\n");
        var cmd=new Commands();
        foreach(int step in new[]{1,0,1,1,0}){
            var timer=Stopwatch.StartNew();
            if(step==1)cmd.AddAll();else cmd.RemoveAll();
            timer.Stop();
            File.AppendAllText(path,step+" "+timer.ElapsedMilliseconds+"\n");
            using(var t=db.TransactionManager.StartTransaction()){
                var d=new Drawing(db,t);
                var list=d.All().Select(id=>d.Load(id,false)).ToList();
                Check(list.Count==238&&list.All(s=>s.Tint==(step==1)&&s.Wipe),"appearance");
                Check(list.Select(s=>s.Kind+"/"+s.State).Distinct().Count()==238,"state lost");
                t.Commit();
            }
        }
        File.AppendAllText(path,"PASS\n");
    }
}
