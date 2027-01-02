using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.Geometry;
using Autodesk.AutoCAD.Runtime;
using Ap=Autodesk.AutoCAD.ApplicationServices.Core.Application;
using XYDSignTool.Rail;

// Run from an empty metric DWG. Every input below is a disposable copy.
public class RailRecoveryTests
{
    static string Folder=>Path.GetDirectoryName(typeof(RailRecoveryTests).Assembly.Location);
    static string FileOf(string name)=>Path.Combine(Folder,name+".dwg");
    static void Log(string name,string line)=>File.AppendAllText(Path.Combine(Folder,name+".txt"),line+"\n");
    static void Assert(bool flag,string message){if(!flag)throw new InvalidDataException(message);}
    static void Run(Database db,Action<Drawing> act){
        using(var tr=db.TransactionManager.StartTransaction()){act(new Drawing(db,tr));tr.Commit();}
    }
    static Database Open(string file){
        var db=new Database(false,true);
        db.ReadDwgFile(FileOf(file),FileOpenMode.OpenForReadAndAllShare,true,"");
        db.CloseInput(true);return db;
    }
    static ObjectId[] Model(Drawing d)=>d.Get<BlockTableRecord>(SymbolUtilityServices.GetBlockModelSpaceId(d.Db))
        .Cast<ObjectId>().Where(i=>d.Get<Entity>(i) is BlockReference).ToArray();
    static Sign Load(Drawing d,ObjectId id){
        var br=d.Get<BlockReference>(id);
        return br.IsDynamicBlock?d.Load(id):Recovery.Read(d.Tr,br);
    }
    [CommandMethod("XYDREVALL")]
    public static void RestoreAll(){
        foreach(string file in new[]{"final-view","curves-view","AllFinal275_t3"}){
            if(!File.Exists(FileOf(file)))continue;
            var caption=file;
            try{
                using(var db=Open(file)){
                    var work=new List<Sign>();
                    Run(db,d=>{
                        foreach(var id in Model(d)){
                            var s=Load(d,id);
                            if(s==null||s.Text.Length==0)continue;
                            s.Restore();work.Add(s);
                        }
                        Assert(work.Count==187,"restore count");
                        d.Replace(work);
                    });
                    Run(db,d=>{
                        foreach(var s in work){
                            caption=file+" kind "+s.Kind+" state "+s.State;
                            var updated=Load(d,s.Id);
                            Assert(updated.State==s.State&&updated.Ordinary==s.Ordinary,"state");
                            Assert(updated.EditableSlots.All(i=>!updated.Outlined(i)&&s.Text[i]==updated.Text[i]),"restore");
                        }
                    });
                    db.SaveAs(FileOf(file+"-restored"),DwgVersion.AC1032);
                }
                using(var saved=Open(file+"-restored"))Run(saved,d=>{
                    var work=Model(d).Select(id=>Load(d,id)).Where(s=>s!=null&&s.Text.Length>0).ToList();
                    Assert(work.Count==187&&work.All(s=>s.EditableSlots.All(i=>!s.Outlined(i))),"restore reopen");
                    Log("restoreAll","PASS "+file+" 187 restored, state and text read back, saved and reopened");
                });
            }catch(System.Exception e){Log("restoreAll","FAIL "+caption+" "+e);}
        }
    }
    [CommandMethod("XYDROUTEUI")]
    public static void Controls(){
        var method=typeof(RailDialog).GetMethod("DirectionRows",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic);
        foreach(int kind in new[]{19,22,49,60}){
            var s=new Sign(kind);
            if(kind==60)s.ChangeState(1);
            using(var form=new RailDialog(Sign.Names[kind]+" · 方向选项","应用修改")){
                foreach(string key in s.ForPage(s.State))method.Invoke(form,new object[]{s,key});
                System.Collections.Generic.IEnumerable<System.Windows.Forms.Control> Children(System.Windows.Forms.Control c){
                    foreach(System.Windows.Forms.Control item in c.Controls){
                        yield return item;
                        foreach(var child in Children(item))yield return child;
                    }
                }
                var boxes=Children(form).OfType<System.Windows.Forms.ComboBox>().ToDictionary(x=>x.AccessibleName);
                var arrow=boxes.First(x=>x.Key.EndsWith("箭头方向")).Value;
                Assert(arrow.Items.Count==9,"eight + hidden");
                var peer=s.ForPage(s.State).Last();string old=s.Routes[peer];
                arrow.SelectedIndex=3;
                if(kind==19){
                    Assert(s.Routes["01M"]=="3322","link "+s.Routes["01M"]);
                    boxes["主牌图标朝向"].SelectedIndex=3;
                    boxes["主牌箭头位置"].SelectedIndex=0;
                    Assert(s.Routes["01M"]=="3712","independent");
                    arrow.SelectedIndex=0;
                    Assert(!boxes["主牌箭头位置"].Enabled&&s.Routes["01M"]=="0712","none");
                }else if(kind!=49)Assert(old==s.Routes[peer],"peer changed");
                Log("ui","PASS "+kind+" direction controls, "+boxes.Count+" options");
            }
        }
    }
    [CommandMethod("XYDBASE243")]
    public static void Base(){
        Run(Ap.DocumentManager.MdiActiveDocument.Database,d=>{
            var ids=d.All().ToArray();Assert(ids.Length==243,"old count");
            var prior=ids.Select(id=>d.Load(id)).ToArray();
            Assert(prior.Count(s=>s.Kind==19&&s.Previous&&s.Pages.Length==8)==8,"exit");
            Assert(prior.Count(s=>s.Kind==58&&s.Previous&&s.Pages.Length==5)==5,"guide");
            Assert(prior.Count(s=>s.Kind==22&&!s.OldGuide&&s.Map.Length==21)==3,"screen");
            string[] Snapshot()=>d.All().Select(id=>d.Load(id)).Select(s=>s.State+"/"+s.Key+"/"+s.Separate).OrderBy(k=>k).ToArray();
            var old=Snapshot();d.Refresh(ids,true);var first=d.All().ToArray();
            d.Refresh(first,true);Assert(d.All().SequenceEqual(first)&&old.SequenceEqual(Snapshot()),"old changed");
            var exit=prior.Single(s=>s.Kind==19&&s.State==6);
            exit.Restore();exit.Edit(12,"东出站口",false);d.Replace(new[]{exit});
            Assert(d.Load(exit.Id).Text[12]=="东出站口","legacy edit");
            Log("base243","PASS Rail1229B 243 states, old captions/masks, repeated refresh, restore + edit");
        });
    }
    static void TestFile(string name){
        string tag="rev"+name;
        try{
            bool flat=name.StartsWith("final")||name.EndsWith("_t3");
            using(var db=Open(name)){
                int count=0,withText=0,styles=0;
                ObjectId example=ObjectId.Null;
                Run(db,d=>{
                    foreach(ObjectId id in Model(d)){
                        var br=d.Get<BlockReference>(id);
                        Assert(flat!=br.IsDynamicBlock,"type");
                        var s=Load(d,id);count++;
                        if(s==null){
                            Assert(flat&&Recovery.Find(d.Tr,br).IsNull,"missing metadata");continue;
                        }
                        if(s.Text.Length==0)continue;
                        Assert(!Recovery.Find(d.Tr,br).IsNull&&s.Mask==s.Full,"missing record");
                        Assert(s.Styles.Count==s.EditableSlots.Count(),"missing styles "+s.Kind+"/"+s.State+" "+s.Styles.Count);
                        styles+=s.Styles.Count;
                        withText++;
                        if(s.Kind==19&&s.State==0&&example.IsNull)example=id;
                        Assert(!d.Get<BlockTableRecord>(br.BlockTableRecord).Explodable,"explode");
                    }
                    Assert(count==275&&withText==187||count==279&&withText==191,"coverage "+count+"/"+withText);
                    Log(tag,"PASS reopen "+count+" instances, "+withText+" records, "+styles+" styles");
                });
                int index=-1;
                Run(db,d=>{
                    var a=Load(d,example);
                    index=a.EditableSlots.First(i=>a.Page(i)==a.State&&a.Map[i][1].Contains("中文"));
                    var refs=new IdMapping();db.DeepCloneObjects(new ObjectIdCollection(new[]{example}),
                        SymbolUtilityServices.GetBlockModelSpaceId(db),refs,false);
                    var clone=Load(d,refs[example].Value);
                    Assert(clone.Text[index]==a.Text[index],"clone payload");
                    clone.Edit(index,"南出站口",false,true);d.Replace(new[]{clone});
                    Assert(Load(d,clone.Id).Outlined(index)&&Load(d,clone.Id).Text[index]=="南出站口"&&
                        Load(d,example).Text[index]!="南出站口","clone leaked");
                    a.Restore();d.Replace(new[]{a});
                    var br=d.Get<BlockReference>(a.Id);
                    Assert(!flat==br.IsDynamicBlock,"restored type");
                    var attr=Sign.Attributes(d.Tr,br)[a.Map[index][1]];
                    Drawing.Write(attr);attr.TextString="北出站口";
                    Log(tag,"PASS clone, edit while outlined, restore CAD attribute");
                });
                db.SaveAs(FileOf(tag+"live"),DwgVersion.AC1032);
            }
            using(var db=Open(tag+"live")){
                Run(db,d=>{
                    var a=Model(d).Select(id=>Load(d,id)).First(s=>s!=null&&s.Kind==19&&s.Text.Contains("北出站口"));
                    a.Mask=a.Full;d.Replace(new[]{a});
                    var again=Load(d,a.Id);
                    Assert(again.Text.Contains("北出站口")&&again.Mask==again.Full,"second outline");
                });
                db.SaveAs(FileOf(tag+"done"),DwgVersion.AC1032);
            }
            using(var db=Open(tag+"done")){
                Run(db,d=>Assert(Model(d).Select(id=>Load(d,id)).Count(s=>s!=null&&s.Text.Contains("北出站口")&&s.Mask==s.Full)==1,"reopen"));
            }
            Log(tag,"PASS CAD attribute edit, save/reopen, outline, save/reopen");
        }catch(System.Exception ex){Log(tag,"FAIL "+ex);}
    }
    [CommandMethod("XYDREVFILES")]
    public static void Files(){foreach(string f in new[]{"final-view","curves-view","AllFinal275_t3"})if(File.Exists(FileOf(f)))TestFile(f);}
    [CommandMethod("XYDREVOUT")]
    public static void ExportRestored(){
        foreach(string file in new[]{"revfinal-viewlive","revAllFinal275_t3live","revcurves-viewlive"}){
            using(var db=Open(file)){
                bool flat=!file.Contains("curves");
                var result="out"+file;
                Delivery.Copy(db,FileOf(result),true,null,null,flat);
                using(var saved=Open(result))Run(saved,d=>{
                    var signs=Model(d).Select(id=>Load(d,id)).Where(s=>s!=null&&s.Text.Length>0).ToList();
                    Assert(signs.Count==188&&signs.All(s=>s.Ordinary==flat&&s.Mask==s.Full),"export coverage");
                    Assert(signs.Count(s=>s.Text.Contains("北出站口"))==1,"lost edit");
                    Log("export","PASS "+file+" full copy and re-outline, 188 records, custom CAD text");
                });
            }
        }
    }
    [CommandMethod("XYDREVT3")]
    public static void T3()=>TestFile("AllFinal275_t3");
    [CommandMethod("XYDREVTEST")]
    public static void Exercise(){
        var db=Ap.DocumentManager.MdiActiveDocument.Database;
        try{
            Run(db,d=>{
                var samples=Sign.Samples().ToArray();
                Assert(samples.Length==279&&Sign.States.Sum(t=>t.Length)==243,"sample count");
                for(int n=0;n<9;n++){
                    var s=new Sign(19){Tint=true};
                    s.Routes["01M"]=n.ToString()+"711";
                    if(n==0)s.Cn="黑体";
                    d.Place(s,d.Prepare(new[]{s})[s.Key],new Point3d(n*4200,0,0),db.CurrentSpaceId);
                    s=d.Load(s.Id);s.Mask=s.Full;d.Replace(new[]{s});
                    Assert(d.Load(s.Id).Routes["01M"]==s.Routes["01M"],"direction");
                }
                var c=new Sign(22);
                c.Routes["01L"]="0911";c.Routes["01R"]="8921";
                d.Place(c,d.Prepare(new[]{c})[c.Key],new Point3d(0,-4000,0),db.CurrentSpaceId);
                c.Mask=c.Full;d.Replace(new[]{c});
                Assert(d.Load(c.Id).Routes["01R"]=="8921","dual");
                Log("reverse","PASS nine directions, independent sides");
            });
            using(var other=new Database(true,true)){
                var dest=SymbolUtilityServices.GetBlockModelSpaceId(other);
                Run(db,d=>{
                    var ids=d.All().ToArray();
                    using(var map=new IdMapping())db.WblockCloneObjects(new ObjectIdCollection(ids),dest,map,DuplicateRecordCloning.Ignore,false);
                });
                Run(other,d=>{
                    var ids=d.All().ToArray();Assert(ids.Length==10,"clone count");
                    var a=d.Load(ids.First());
                    Assert(a.Cn=="黑体"&&a.Styles.Count==4,"cross drawing style");
                    var styles=new ObjectIdCollection(d.Get<TextStyleTable>(other.TextStyleTableId).Cast<ObjectId>().ToArray());
                    other.Purge(styles);
                    foreach(ObjectId id in styles)d.Tr.GetObject(id,OpenMode.ForWrite).Erase();
                    Log("reverse","PASS cross DWG, purge "+styles.Count+" unused text styles");
                });
                other.SaveAs(FileOf("reverse2004"),DwgVersion.AC1800);
            }
            using(var copy=Open("reverse2004")){
                Run(copy,d=>{
                    var all=Model(d);Assert(all.Length==10,"2004 count");
                    var sign=Load(d,all[0]);Assert(sign.Cn=="黑体","low version");
                    sign.Restore();d.Replace(new[]{sign});
                    Assert(Load(d,sign.Id).Mask==0,"low restore");
                    Log("reverse","PASS 2004 recovery");
                });
            }
        }catch(System.Exception e){Log("reverse","FAIL "+e);}
    }
}
