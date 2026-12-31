using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.Geometry;
using Autodesk.AutoCAD.Runtime;
using Ap=Autodesk.AutoCAD.ApplicationServices.Core.Application;
using XYDSignTool.Rail;

public class RailFonts
{
    static readonly string Dir=Path.GetDirectoryName(typeof(RailFonts).Assembly.Location);
    static readonly string LogPath=Path.Combine(Dir,"fonts.txt");
    static void Log(string s)=>File.AppendAllText(LogPath,s+"\n");
    static void Assert(bool success,string name){if(!success)throw new InvalidDataException(name);}
    static void Run(Database db,Action<Drawing> f){
        using(var t=db.TransactionManager.StartTransaction()){f(new Drawing(db,t));t.Commit();}
    }
    static Sign Put(Drawing d,int kind,int x,bool paper=false){
        var s=new Sign(kind);
        d.CurrentFonts(s);
        d.Place(s,d.Prepare(new[]{s})[s.Key],new Point3d(x*5000,0,0),
            paper?SymbolUtilityServices.GetBlockPaperSpaceId(d.Db):SymbolUtilityServices.GetBlockModelSpaceId(d.Db));
        return s;
    }
    static Sign At(Drawing d,int x)=>d.Load(d.All().Single(id=>d.Get<BlockReference>(id).Position.X==5000*x));
    static void Font(Drawing d,Sign s,string cn,string en){
        Assert(s.Cn==cn&&s.En==en,"metadata "+s.Cn+" / "+s.En);
        var attrs=Sign.Attributes(d.Tr,d.Get<BlockReference>(s.Id));
        foreach(int i in s.Indices.Where(i=>!s.Outlined(i))){
            var a=attrs[s.Map[i][1]];
            string expected=s.Map[i][2].EndsWith("1")?en:cn;
            var st=d.Get<TextStyleTableRecord>(a.TextStyleId);
            string family=Sign.Family(st.Font.TypeFace);
            Assert(family==expected||expected=="宋体"&&family=="SimSun"||expected=="黑体"&&family=="SimHei",
                a.Tag+" expected "+expected+" actual "+family+" ("+st.Name+", "+st.FileName+")");
        }
    }
    internal static bool Red(Drawing d,Sign s){
        var b=d.Get<BlockReference>(s.Id);
        return d.Get<BlockTableRecord>(b.BlockTableRecord).Cast<ObjectId>().Select(id=>d.Get<Entity>(id))
            .Any(e=>e.Visible&&e.Color.IsByColor&&e.Color.Red>180&&e.Color.Green<60&&e.Color.Blue<65);
    }
    static void CategoryDialog(){
        using(var ui=new RailDialog("插入铁路标识","下一步")){
            var selected=ui.SignRows();
            ui.TopLevel=false;
            using(var host=new System.Windows.Forms.Panel{Size=ui.Size}){
                host.Controls.Add(ui);host.CreateControl();ui.Show();ui.PerformLayout();
                var boxes=ui.Controls.OfType<System.Windows.Forms.FlowLayoutPanel>()
                    .SelectMany(panel=>panel.Controls.OfType<System.Windows.Forms.FlowLayoutPanel>())
                    .SelectMany(row=>row.Controls.OfType<System.Windows.Forms.ComboBox>()).ToArray();
                Assert(boxes.Length==2&&boxes[0].Items.Count==2&&boxes[1].Items.Count==34,"category list");
                foreach(int group in new[]{1,0,1}){
                    boxes[0].SelectedIndex=group;
                    var ids=Sign.Kinds(group);
                    Assert(selected()==ids[0]&&boxes[1].Items.Count==ids.Length,"category reset");
                    for(int i=0;i<ids.Length;i++){
                        boxes[1].SelectedIndex=i;
                        Assert(selected()==ids[i]&&boxes[1].Text==Sign.Names[ids[i]],"category item");
                    }
                }
                using(var pic=new System.Drawing.Bitmap(ui.Width,ui.Height)){
                    ui.DrawToBitmap(pic,new System.Drawing.Rectangle(0,0,ui.Width,ui.Height));
                    pic.Save(Path.Combine(Dir,"categories.png"));
                }
            }
        }
        Log("PASS insertion dialog switches categories, all 62 choices map to their original IDs");
    }
    [CommandMethod("XYDFONTS")]
    public static void Test(){
        File.WriteAllText(LogPath,"Start\n");
        var db=Ap.DocumentManager.MdiActiveDocument.Database;
        try{
            CategoryDialog();
            Assert(Sign.Kinds(0).SequenceEqual(Enumerable.Range(0,30).Concat(new[]{58,59,60,61}))&&Sign.Kinds(1).SequenceEqual(Enumerable.Range(30,28)),"classification");
            Run(db,d=>{
                Put(d,24,0);Put(d,24,1);Put(d,17,2);Put(d,17,3,true);
                var partly=Put(d,1,4);partly.Mask=1;d.Replace(new[]{partly});
            });
            Run(db,d=>{
                Font(d,At(d,0),Sign.DefaultCn,"Arial");Font(d,At(d,2),"幼圆","Arial");
                Assert(Red(d,At(d,0)),"red on new");
                d.ApplyFonts(new[]{At(d,0)},"黑体","Arial",null,false);
            });
            Run(db,d=>{
                Font(d,At(d,0),"黑体","Arial");Font(d,At(d,1),Sign.DefaultCn,"Arial");
                Log("PASS isolated same-name references, actual text styles, red, YouYuan");
                d.ApplyFonts(new[]{At(d,0),At(d,1),At(d,2)},"宋体","宋体",Sign.DefaultCn,false);
            });
            Run(db,d=>{
                Font(d,At(d,0),"黑体","Arial");Font(d,At(d,1),"宋体","Arial");Font(d,At(d,2),"幼圆","Arial");
                d.ApplyFonts(new[]{At(d,0),At(d,1)},"宋体","Times New Roman",null,false);
            });
            Run(db,d=>{
                Font(d,At(d,0),"宋体","Times New Roman");Font(d,At(d,2),"幼圆","Arial");
                Font(d,Put(d,17,5),"幼圆","Arial");
                Assert(d.ApplyFonts(d.All().Select(id=>d.Load(id)),"黑体","黑体","幼圆",false)==3,"replace all including paper");
            });
            Run(db,d=>{
                Font(d,At(d,3),"黑体","Arial");Font(d,At(d,0),"宋体","Times New Roman");
                Log("PASS selected replace, selected unify, drawing replace including paper, unchanged third family");
                d.ApplyFonts(d.All().Select(id=>d.Load(id)),"宋体","Times New Roman",null,true);
            });
            Run(db,d=>{
                Font(d,Put(d,17,6),"宋体","Times New Roman");
                Assert(At(d,4).Frozen[0]==Sign.DefaultCn,"preserve outline");
            });
            string copy=Path.Combine(Dir,"font-reopen.dwg");
            db.SaveAs(copy,DwgVersion.AC1032);
            using(var loaded=new Database(false,true)){
                loaded.ReadDwgFile(copy,FileOpenMode.OpenForReadAndAllShare,true,"");loaded.CloseInput(true);
                Run(loaded,d=>{
                    foreach(var id in d.All())Font(d,d.Load(id),"宋体","Times New Roman");
                    Font(d,Put(d,17,7),"宋体","Times New Roman");
                });
            }
            Log("PASS drawing defaults after reopen and partially outlined sign");
            try{
                Run(db,d=>d.ApplyFonts(d.All().Select(id=>d.Load(id)),"黑体","Arial",null,true,()=>{throw new OperationCanceledException();}));
                throw new InvalidDataException("cancel missed");
            }catch(OperationCanceledException){Run(db,d=>Font(d,At(d,0),"宋体","Times New Roman"));}
            Run(db,d=>{
                var s=Put(d,31,8);s.Radius=0;s.Tint=true;d.Replace(new[]{s});
                s=At(d,8);Assert(s.Radius==0,"square corners");
                var wall=Put(d,56,10);wall.WallColor=0x005577;wall.Tint=true;wall.Size[0]=6800;
                wall.Edit(0,"注意安全",false);d.Replace(new[]{wall});
                Assert(At(d,10).Text.All(t=>t=="注意安全"),"wall edit");
                var train=new Sign(57);
                Assert(d.PlaceCoaches(train,new Point3d(0,4000,0),new[]{5,0,2},40)==40,"rows");
                var rows=d.Get<BlockTableRecord>(db.CurrentSpaceId).Cast<ObjectId>().Select(id=>d.Get<Entity>(id))
                    .OfType<BlockReference>().Where(b=>Drawing.IsCoachRow(d.Get<BlockTableRecord>(b.BlockTableRecord))).ToArray();
                Assert(rows.Length==3&&d.All().Count(id=>d.Load(id).Kind==57)==40,"three independent row blocks");
                var items=rows.SelectMany(b=>d.Get<BlockTableRecord>(b.BlockTableRecord).Cast<ObjectId>()
                    .Select(id=>d.Get<BlockReference>(id).Position.TransformBy(b.BlockTransform))).ToList();
                Assert(items.GroupBy(p=>p.Y).Select(g=>g.Count()).SequenceEqual(new[]{16,16,8})&&items[1].X==340&&items.Last().Y==3520,"row spacing");
            });
            Log("PASS rollback, radius=0, wall spacing and caption, 3 selected train rows");
        }catch(System.Exception e){Log(e.ToString());}
    }
    [CommandMethod("XYDOLD")]
    public static void Old(){
        var db=Ap.DocumentManager.MdiActiveDocument.Database;
        try{
            string[] Snapshot(Drawing d)=>d.All().Select(id=>d.Load(id,false)).Select(s=>s.Key+"|"+s.State+"|"+string.Join(",",s.Size)).OrderBy(x=>x).ToArray();
            string[] before=null;
            Run(db,d=>{before=Snapshot(d);Assert(before.Length==74,"old count");d.Refresh(d.All().ToList(),true);});
            Run(db,d=>{
                Assert(before.SequenceEqual(Snapshot(d)),"old data changed");
                var red=d.All().Select(id=>d.Load(id)).Where(s=>s.RedUpgrade).ToList();
                Assert(red.Count==3&&red.All(s=>Red(d,s)),"red upgrade");
                var s17=d.All().Select(id=>d.Load(id)).Single(s=>s.Kind==17);
                Font(d,s17,Sign.DefaultCn,"Arial");
                Font(d,Put(d,17,25),"幼圆","Arial");
                var ids=d.All().ToArray();d.Refresh(ids,true);Assert(ids.SequenceEqual(d.All()),"repeat refresh");
            });
            Log("PASS old 74 preserved, red x3, old/new business styles coexist, refresh twice");
        }catch(System.Exception e){Log(e.ToString());}
    }
}
