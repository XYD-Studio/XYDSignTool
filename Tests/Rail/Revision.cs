using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.Geometry;
using Autodesk.AutoCAD.Runtime;
using XYDSignTool;
using XYDSignTool.Rail;
using Ap=Autodesk.AutoCAD.ApplicationServices.Core.Application;
public static partial class RailRevision
{
    static string Dir=>Path.GetDirectoryName(typeof(RailRevision).Assembly.Location);
    static void Note(string message)=>File.AppendAllText(Path.Combine(Dir,"revision.txt"),message+"\n");
    static void Check(bool ok,string msg){if(!ok)throw new InvalidDataException(msg);}
    [CommandMethod("XYDREVEXPORT")]
    public static void ExportTrial(){
        foreach(var key in new[]{"C","T","F","B","C"}){
            var result=XYDSignTool.Rail.Commands.ChooseExport();
            Note("EXPORT "+key+" => "+result);
            if(result!=key){Note("FAIL export option");return;}
        }
    }
    [CommandMethod("XYDFRAMETRIAL")]
    public static void FrameTrial(){
        string file=Environment.GetEnvironmentVariable("XYD_FRAME_COPY");
        string block=Environment.GetEnvironmentVariable("XYD_FRAME_NAME");
        if(string.IsNullOrEmpty(file)||!File.Exists(file))return;
        Note("frame begin "+block);
        BlockManager.InsertBlockFromLibrary(block,file,true);
        var db=Ap.DocumentManager.MdiActiveDocument.Database;
        using(var tr=db.TransactionManager.StartTransaction()){
            var d=new Drawing(db,tr);
            var refs=d.Get<BlockTableRecord>(db.CurrentSpaceId).Cast<ObjectId>().Select(d.Get<Entity>).OfType<BlockReference>()
                .Where(r=>d.Get<BlockTableRecord>(r.DynamicBlockTableRecord).Name==block).ToArray();
            Note("frame "+block+" count="+refs.Length+" attributes="+refs.Last().AttributeCollection.Count);
            tr.Commit();
        }
    }
    static void Run(Database db,Action<Drawing> task){
        using(var tr=db.TransactionManager.StartTransaction()){task(new Drawing(db,tr));tr.Commit();}
    }
    static BlockReference Insert(Drawing d,Sign s,int x=0){
        return d.Place(s,d.Prepare(new[]{s})[s.Key],new Point3d(x,0,0),d.Db.CurrentSpaceId);
    }
    static void Render(System.Windows.Forms.Control control,string name){
        control.CreateControl();control.PerformLayout();
        using(var pic=new System.Drawing.Bitmap(control.Width,control.Height)){
            control.DrawToBitmap(pic,new System.Drawing.Rectangle(0,0,pic.Width,pic.Height));
            pic.Save(Path.Combine(Dir,name+".png"));
        }
    }
    static void Preview(Sign s,string name){
        using(var view=new PlateView{Width=1040,Height=500}){
            RailPreview.Draw(view,s);Check(view.LayoutResult.Items.Count>0,"empty "+name);
            Render(view,name);
        }
    }
    static Sign Example(List<Part> assets){
        var p=new Plate{W=4800,H=1200,A=420,Double=true,Ratio=1,RowGap=.42,Margin=.2,
            LowerColor=0xffffff,Divider=14,DividerLength=3600,Gap=.15,Space=.3};
        void Group(int group,int row,bool right,string icon,string cn,string en,string number=null){
            var arrow=assets[0].Copy();arrow.Angle=row==1?180:-90;
            arrow.MirrorX=right;arrow.MirrorY=row==1;
            var items=new List<Part>{arrow,assets.First(q=>q.IsArt&&q.Name.StartsWith(icon)).Copy()};
            items[1].MirrorX=group==1;
            if(number!=null)items.Add(new Part{Type=PartType.Number,Value=number});
            items.Add(new Part{Type=PartType.Chinese,Value=cn});
            items.Add(new Part{Type=PartType.English,Value=en});
            foreach(var item in items){item.Group=group;item.Anchor=right?2:1;item.Row=row;p.Parts.Add(item);}
        }
        Group(0,0,false,"母婴室","母婴室","Baby Care Room");
        Group(1,0,true,"手机充电区","手机充电区","Charging Area");
        Group(2,1,false,"站台 · 列车","站台","Platform","12A");
        Group(3,1,true,"出站口","出站口","Exit");
        var project=new StudioLibrary();
        foreach(var group in p.Parts.GroupBy(q=>q.Group)){
            var saved=Studio.Clone(p);
            saved.Id=Studio.Id();saved.Name=group.First(q=>q.Type==PartType.Chinese).Value;
            saved.Parts.RemoveAll(q=>q.Group!=group.Key);
            project.Groups.Add(saved);
        }
        var template=new RailTemplate{Name="双层指引",Plates={p}};
        project.Templates.Add(template);
        project.Save(Path.Combine(Dir,"example.xydrail"));
        var reopened=StudioLibrary.Open(project.Location);
        Check(reopened.Groups[1].Parts[1].MirrorX&&reopened.Groups[2].Parts[0].MirrorY,"saved mirrors");
        Check(reopened.Materials().Count==assets.Count,"repeat icons after project save");
        var example=new Sign(reopened.Templates.Single().Snapshot()){Tint=true};
        var layout=StudioLayout.Compute(example,example.CurrentPlate,p.W,p.H);
        foreach(var item in layout.Items.Where(v=>v.Part.Type==PartType.Arrow)){
            double side=p.A*layout.Factor;
            Check(Math.Abs(item.Rise-side)<.001&&Math.Abs(item.Span-side)<.001,"square arrow box");
        }
        var symbol=layout.Items.Single(v=>v.Part.Name=="手机充电区");
        symbol.Point(10,20,out double x,out double y);
        Check(x<symbol.X&&y>symbol.Y,"horizontal mirror");
        var down=layout.Items.Last(v=>v.Part.Type==PartType.Arrow);
        down.Point(0,20,out _,out double up);
        Check(up>down.Y,"vertical mirror after rotation");
        Check(p.RuleLength(2000)==2000&&p.RuleLength(4800)==3600&&new Plate().RuleLength(4800)==4800,"rule bounds");
        Note("PASS catalogue deduplication, square arrow boxes, mirror axes, group reload");
        Preview(example,"example");
        Gallery(reopened,Studio.Clone(example.CurrentPlate));
        return example;
    }
    static void Gallery(StudioLibrary lib,Plate plate){
        IEnumerable<System.Windows.Forms.Control> All(System.Windows.Forms.Control root){
            foreach(System.Windows.Forms.Control child in root.Controls){
                yield return child;foreach(var sub in All(child))yield return sub;
            }
        }
        using(var f=new FreeEditor(lib,plate))
        using(var parent=new System.Windows.Forms.Panel{Size=f.Size}){
            f.TopLevel=false;parent.Controls.Add(f);parent.CreateControl();f.Show();f.PerformLayout();
            var view=All(f).OfType<PlateView>().Single();
            var grid=All(f).OfType<MaterialGrid>().Single();
            var active=plate.Parts.Single(q=>q.Name=="手机充电区");
            view.Pick(new List<Part>{active});
            f.PerformLayout();
            var tiles=All(grid).OfType<MaterialGrid.Tile>().ToArray();
            var viewport=(System.Windows.Forms.Panel)tiles[0].Parent;
            Check(tiles.Length==lib.Materials().Count(q=>q.Type==PartType.Icon),"custom icon count");
            Check(tiles.Single(t=>t.Selected).Asset.Name==active.Name,"select in preview");
            Check(tiles.Take(35).All(t=>viewport.ClientRectangle.Contains(t.Bounds)),"built-in grid not visible");
            Render(view.Parent,"selector");
            Note("PASS full grid "+tiles.Length+" icons, "+tiles.Select(t=>t.Top).Distinct().Count()+" rows");
            var normal=f.Size;
            f.Size=f.MinimumSize;f.PerformLayout();
            var last=tiles.Last();viewport.ScrollControlIntoView(last);
            Check(view.Height>=95&&viewport.ClientRectangle.Contains(last.Bounds),"compact icon grid "+last.Bounds+" in "+viewport.ClientSize);
            last.PerformClick();
            Check(last.Selected&&plate.Parts[5].Name==last.Asset.Name&&plate.Parts[5].MirrorX,"last tile click");
            Render(view.Parent,"selector-small");
            f.Size=normal;f.PerformLayout();
            Check(tiles.Take(35).All(t=>viewport.ClientRectangle.Contains(t.Bounds)),"resize grid after scroll");
            Note("PASS compact grid, last tile, expand after scroll");
        }
    }
    [CommandMethod("XYDREVSTART")]
    public static void StartCurve(){
        Run(Ap.DocumentManager.MdiActiveDocument.Database,d=>{
            var board=Insert(d,new Sign(48));Insert(d,new Sign(19),5000);
            var style=Sign.Attributes(d.Tr,board)["01主中文"].TextStyleId;
            var t=new DBText{TextStyleId=style,TextString="边线",Height=50,Position=new Point3d(0,1500,0)};
            var space=d.Get<BlockTableRecord>(d.Db.CurrentSpaceId);Drawing.Write(space);
            space.AppendEntity(t);d.Tr.AddNewlyCreatedDBObject(t,true);
        });
    }
    [CommandMethod("XYDREVEND")]
    public static void EndCurve(){
        Run(Ap.DocumentManager.MdiActiveDocument.Database,d=>{
            var m=d.Get<BlockTableRecord>(d.Db.CurrentSpaceId).Cast<ObjectId>().Select(d.Get<Entity>).ToList();
            var signs=d.All().Select(id=>d.Load(id)).ToArray();
            Note("BATCH signs="+signs.Count(s=>s.Mask==s.Full)+" edges="+m.OfType<Polyline>().Count()+" hatch="+m.OfType<Hatch>().Count());
        });
    }
    static void Forms(Sign s,Sign sample){
        IEnumerable<System.Windows.Forms.Control> All(System.Windows.Forms.Control root){
            foreach(System.Windows.Forms.Control c in root.Controls){
                yield return c;foreach(var sub in All(c))yield return sub;
            }
        }
        foreach(bool insert in new[]{true,false})
        using(var f=RailDialog.Editor(insert?s:sample,insert))
        using(var parent=new System.Windows.Forms.Panel{Size=f.Size}){
            f.TopLevel=false;parent.Controls.Add(f);parent.CreateControl();f.Show();f.PerformLayout();
            var wait=System.Diagnostics.Stopwatch.StartNew();
            while(wait.ElapsedMilliseconds<550){System.Windows.Forms.Application.DoEvents();System.Threading.Thread.Sleep(20);}
            Render(f,insert?"editor":"edit");
            var view=All(f).OfType<PlateView>().Single();
            Check(view.Plate!=null&&view.EdgeFit&&view.Width>500&&view.Height>450,"large preview "+view.Size+" "+view.Error);
            double edge=Math.Min(view.Width-view.FitScale*view.Plate.W,view.Height-view.FitScale*view.Plate.H);
            Check(Math.Abs(edge-16)<.01,"preview fit");
            int width=view.Width;
            f.Width+=160;f.PerformLayout();
            Check(view.Width>width+100,"preview expands");
            Note("PASS "+(insert?"insert":"edit")+" preview "+width+" x "+view.Height+" margin "+Math.Round(edge/2,2));
        }
        foreach(var k in new[]{1f,1.25f,1.5f}){
            using(var f=new IntakeWindow(new StudioLibrary()))
            using(var parent=new System.Windows.Forms.Panel{Size=new System.Drawing.Size(2200,1500)}){
                f.TopLevel=false;parent.Controls.Add(f);parent.CreateControl();f.Show();
                if(k!=1){f.Scale(new System.Drawing.SizeF(k,k));f.Font=new System.Drawing.Font(f.Font.FontFamily,9*k);}
                f.PerformLayout();Render(f,"intake-"+(int)(100*k));
                void CheckLabels(System.Windows.Forms.Control root){
                    foreach(System.Windows.Forms.Control child in root.Controls){
                        if(child is System.Windows.Forms.Label label&&label.Visible&&!string.IsNullOrEmpty(label.Text)){
                            var need=label.GetPreferredSize(new System.Drawing.Size(label.Width,0));
                            if(label.Height+1<need.Height)Note("CLIP "+k+" "+label.Text+" "+label.Size+" vs "+need);
                        }
                        CheckLabels(child);
                    }
                }
                CheckLabels(f);
            }
        }
    }
    [CommandMethod("XYDREVISION")]
    public static void Verify(){
        try{
            var lib=new StudioLibrary();
            var assets=lib.Materials();Note("materials "+assets.Count);
            Check(assets.Count(q=>q.Type==PartType.Arrow)>=2&&assets.Count(q=>q.Type==PartType.Icon)>=35,"icons");
            Check(assets.Count(q=>q.Name=="出站口")==1&&!assets.Any(q=>q.Name.Contains("车厢位置标")),"filtered icons");
            var p=new Plate{W=5800,H=1300,A=420,Double=true,LowerColor=0xffffff,Divider=6,Gap=.112,Space=.35,Margin=.27};
            for(int n=0;n<3;n++){
                var icon=assets.First(q=>q.Type==PartType.Icon&&q.Name.Contains("母婴室")).Copy();
                foreach(var q in new[]{assets[0].Copy(),icon,new Part{Type=PartType.Chinese,Value="候车室"},
                    new Part{Type=PartType.English,Value="Waiting Room"},new Part{Type=PartType.Number,Value="12A"}}){
                    q.Group=n;q.Anchor=n==1?2:1;q.Row=n==2?1:0;p.Parts.Add(q);
                }
            }
            var free=new Sign(new RailTemplate{Plates={p}}){Tint=true};
            double baseline=double.NaN;
            foreach(string word in new[]{"ABC","Agjpqy","jumping"}){
                free.Text[1]=word;
                var l=StudioLayout.Compute(free,p,p.W,p.H);
                var cn=l.Items[2];var en=l.Items[3];
                en.Point(0,0,out _,out double baseY);
                Note(word+" cap "+en.Cap+" baseline "+baseY+" factor "+l.Factor);
                if(double.IsNaN(baseline))baseline=baseY;
                Check(Math.Abs(baseY-baseline)<.00001&&Math.Abs(cn.H-193.2)<.001&&Math.Abs(en.H-96.6)<.001,"cap or baseline");
                Check(Math.Abs(l.Items[5].X+l.Items[0].X)<.0001,"mixed anchors");
                Check(l.Items[12].Foreground==0&&l.Items[4].Composed,"white and suffix");
            }
            var arrow=p.Parts[0];
            double angle=arrow.Angle;
            foreach(var turn in new[]{0,45,90,135}){
                arrow.Angle=turn;
                var layout=StudioLayout.Compute(free,p,p.W,p.H);
                var a=layout.Items[0];
                Check(Math.Abs(Math.Max(a.W,a.H)-.8*p.A*layout.Factor)<.001,"rotated arrow");
                Check(Math.Abs(a.Span-layout.Items[1].H)<.001&&a.Span==a.Rise,"arrow footprint");
            }
            arrow.Angle=angle;
            Preview(free,"dual");
            lib.Groups.Add(Studio.Clone(p));lib.Save(Path.Combine(Dir,"project.xydrail"));
            Check(StudioLibrary.Open(lib.Location).Groups[0].Divider==6,"project save");
            var path=Environment.GetEnvironmentVariable("XYD_PROJECT_COPY");
            if(!string.IsNullOrEmpty(path)){
                var source=StudioLibrary.Open(path);
                foreach(var t in source.Templates){
                    var s=new Sign(t.Snapshot()){Tint=true};var plate=s.CurrentPlate;
                    Preview(s,t.Name+"-original");
                    plate.Standard=true;Preview(s,t.Name+"-standard");
                    var layout=StudioLayout.Compute(s,plate,plate.W,plate.H);
                    Check(layout.Items.Count==3&&t.Plates[0].Standard==false,"original untouched");
                }
            }
            using(var f=new FreeEditor(lib,p)){f.TopLevel=false;f.Show();Render(f,"free");}
            using(var f=new IntakeWindow(lib)){f.TopLevel=false;f.Show();Render(f,"intake");}
            Note("PASS project, typography, layout, UI");
            var example=Example(assets);
            var db=Ap.DocumentManager.MdiActiveDocument.Database;
            var board=new Sign(48){Tint=true};board.Edit(0,"补票须知",false);
            Preview(board,"header");Preview(new Sign(22){Tint=true},"screen");
            var guide=new Sign(58){Tint=true};guide.Edit(1,"12A",false);guide.Ratios.English=.2;
            Preview(guide,"number");Forms(guide,example);
            Run(db,d=>{
                var br=Insert(d,board);
                var attr=Sign.Attributes(d.Tr,br)[board.Map[0][1]];
                double cy=(attr.GeometricExtents.MinPoint.Y+attr.GeometricExtents.MaxPoint.Y)*.5;
                Note("header cy "+cy);Check(cy>960&&cy<1165,"title outside header");
                var placed=Insert(d,example,5000);Insert(d,guide,-5000);
                var contents=d.Get<BlockTableRecord>(placed.BlockTableRecord).Cast<ObjectId>().Select(d.Get<Entity>).Where(e=>e.Visible).ToList();
                var ext=contents.OfType<Solid>().Select(e=>e.GeometricExtents).Single(b=>Math.Abs(b.MaxPoint.Y-b.MinPoint.Y-14)<.001);
                Check(Math.Abs(ext.MinPoint.X+1800)<.001&&Math.Abs(ext.MaxPoint.X-1800)<.001,"CAD rule mismatch "+ext);
                Note("PASS DWG divider "+ext);
                var current=d.Load(example.Id);
                Check(current.CurrentPlate.DividerLength==3600&&current.CurrentPlate.Parts[5].MirrorX,"DWG mirrors and length");
                var changed=StudioCopy.Current(d,current,false);
                changed.Parts[3].Value="Baby Care";
                var update=current.RevisePlate(changed);d.Replace(new[]{update});
                Check(d.Load(update.Id).Text[1]=="Baby Care"&&d.Get<BlockReference>(update.Id).Position.X==5000,"edit in place");
                Check(d.Load(update.Id).CurrentPlate.Parts[5].MirrorX,"in-place mirror retention");
                Check(d.Load(guide.Id).Ratios.English==.2,"ratio round trip");
                Note("PASS placement, in-place edit");
            });
            using(var dest=new Database(true,true)){
                Run(dest,d=>Insert(d,new Sign(48)));
                using(var map=new IdMapping())db.WblockCloneObjects(new ObjectIdCollection(new[]{board.Id}),
                    SymbolUtilityServices.GetBlockModelSpaceId(dest),map,DuplicateRecordCloning.Ignore,false);
                Run(dest,d=>{
                    var signs=d.All().Select(id=>d.Load(id)).ToArray();Check(signs.Length==2&&signs.Any(s=>s.Text[0]=="补票须知"),"clipboard collision");
                    var pasted=signs.Single(s=>s.Text[0]=="补票须知");pasted.Mask=pasted.Full;d.Replace(new[]{pasted});
                    pasted=d.Load(pasted.Id);pasted.Restore();d.Replace(new[]{pasted});Check(d.Load(pasted.Id).Text[0]=="补票须知","restore pasted");
                });
            }
            Note("PASS clipboard + recovery");
            Delivery.Copy(db,Path.Combine(Dir,"editable.dwg"),false);
            Delivery.Copy(db,Path.Combine(Dir,"curves.dwg"),true);
            Delivery.Copy(db,Path.Combine(Dir,"final.dwg"),true,null,null,true);
            Note("PASS editable + curves + final");
            Run(db,d=>{
                var space=d.Get<BlockTableRecord>(db.CurrentSpaceId);Drawing.Write(space);
                foreach(bool edges in new[]{false,true}){
                    var t=new DBText{TextString="Agjpqy",Height=80,Position=Point3d.Origin,
                        TextStyleId=d.Get<AttributeReference>(d.Get<BlockReference>(board.Id).AttributeCollection[0]).TextStyleId};
                    if(t.TextStyleId.IsNull)throw new InvalidDataException("style");
                    space.AppendEntity(t);d.Tr.AddNewlyCreatedDBObject(t,true);
                    int old=space.Cast<ObjectId>().Count(i=>d.Get<Entity>(i) is Polyline);
                    TextOutline.Convert(d,t,edges);
                    int count=space.Cast<ObjectId>().Count(i=>d.Get<Entity>(i) is Polyline);
                    Check(edges?count>old:count==old,"edges");
                }
            });
            Note("COMPLETE");
        }catch(System.Exception ex){Note("FAIL "+ex);}
    }
    // Use the IDs of reviewed pictograms, independent of plate order or caption names.
    // Fail the catalogue build if artwork changes, so a whole sign cannot silently become an icon.
    static IEnumerable<Part> Extras(){
            yield return StudioArtwork.Polygon("右转箭头",PartType.Arrow,new double[]{-48,-50,-48,20,16,20,-1,37,12,50,50,11,12,-27,-1,-14,16,2,-30,2,-30,-50});
            yield return StudioArtwork.Polygon("站台 · 列车",PartType.Icon,new double[]{-38,-25,-38,36,-28,46,28,46,38,36,38,-25,26,-33,38,-48,24,-48,14,-34,-14,-34,-24,-48,-38,-48,-26,-33},
                new double[]{-28,24,28,24,28,0,-28,0},new double[]{-24,-10,-14,-10,-14,-20,-24,-20},
                new double[]{14,-10,24,-10,24,-20,14,-20},new double[]{-14,32,14,32,14,37,-14,37});
    }
    static List<Part> Catalogue(List<Part> extracted){
        var selected=new List<Part>();
        Part Add(string prefix,string name){
            var icon=extracted.Single(q=>q.Id.StartsWith(prefix,StringComparison.Ordinal));
            icon.Name=name;selected.Add(icon);return icon;
        }
        Add("953BC120","直行箭头");
        var extras=Extras().ToList();
        foreach(var p in extras){
            p.Id=Studio.Hash(System.Text.Encoding.UTF8.GetBytes(p.Type+StudioArtwork.ShapeKey(p))).Substring(0,32);
            p.Rotate=true;
        }
        selected.Add(extras[0]);
        var entry=Add("4CD7552F","进站口");
        Add("3F1F4C58","出站口");
        Add("5C1D3D6C","售票处");
        Add("8724016C","自动售票");
        Add("2679EE2A","检票口");
        Add("4B02480D","安检");
        Add("68D3A16A","便捷换乘");
        void Frame(Part symbol){
            double side=Math.Max(symbol.W,symbol.H)/.8;
            var frame=Studio.Clone(entry.Art.Single(a=>a.Paths.Count==2));
            foreach(var path in frame.Paths)for(int i=0;i<path.Length;i++)path[i]*=side/entry.H;
            symbol.Art.Add(frame);symbol.W=symbol.H=side;
        }
        Frame(extras[1]);selected.Add(extras[1]);
        Add("C7633450","无障碍电梯");
        Frame(Add("0F9C3EC9","无障碍柜台"));
        Add("A04353FE","卫生间");
        Add("F1E9D08E","男卫生间");
        Add("CADF3D6E","女卫生间");
        Add("991DDB82","第三卫生间");
        Add("20B2DFBF","无障碍卫生间");
        Add("7D54AA8A","母婴室");
        Add("919B39F2","公安值班室");
        Add("5946F2E8","客运值班室");
        Add("6F2AFD14","行李寄存");
        Add("A5D3D840","手机充电区");
        Add("0E37623B","商务候车");
        Add("7DF92639","综合服务中心");
        Add("19EA4BA0","旅客止步");
        Add("743D1C29","当心滑倒");
        Add("DFFE3B18","请勿躺卧");
        Add("1F027FF5","禁止吸烟");
        Add("60281288","请勿乱扔废弃物");
        Add("1D9C252D","请勿翻越栏杆");
        Add("3307C0A3","禁止抛物");
        Add("31A9B72B","非饮用水");
        Add("57504E91","当心高温");
        Add("DF581B27","当心烫伤");
        Add("1AA0C356","禁止停留");
        Add("F996F3A8","禁止通行");
        Add("BF3CDD92","禁止攀爬");
        return selected;
    }
    // Generate the embedded icon catalogue from an evaluated colour sample (XYDALLTEST).
    [CommandMethod("XYDRAILICONS")]
    public static void Icons(){
        try{
            var pieces=new List<Part>();var seen=new HashSet<string>();int n=0;
            using(var db=new Database(false,true)){
                db.ReadDwgFile(Path.Combine(Dir,"color.dwg"),FileOpenMode.OpenForReadAndAllShare,true,"");db.CloseInput(true);
                using(var tr=db.TransactionManager.StartTransaction()){
                    var d=new Drawing(db,tr);
                    foreach(var id in d.All()){
                        n++;
                        var br=d.Get<BlockReference>(id);var s=d.Load(id,false);
                        var arrows=Native.Arrows(s.TemplateIndex);
                        var components=new List<Part>();
                        foreach(ObjectId sub in d.Get<BlockTableRecord>(br.BlockTableRecord)){
                            if(!(d.Get<Entity>(sub) is BlockReference child)||!child.Visible||child.Name.StartsWith("XYD_RAIL_INK_"))continue;
                            var item=StudioCopy.ReadIcon(d,child,arrows.Contains(child.Name));
                            if(item!=null&&item.H>0&&item.W>0)components.Add(item);
                        }
                        while(components.Count>0){
                            var main=components.OrderByDescending(v=>v.W*v.H).First();
                            var group=components.Where(v=>v.Type==main.Type&&Math.Abs(v.X-main.X)<(v.W+main.W)/2&&
                                Math.Abs(v.Y-main.Y)<(v.H+main.H)/2).ToList();
                            foreach(var v in group)components.Remove(v);
                            var icon=StudioArtwork.Combine(group);icon.Type=main.Type;
                            icon.Name=s.Title.Replace("XYD-","").Replace("标识","")+" · "+s.Pages[s.State];
                            icon.Rotate=true;icon.X=icon.Y=0;
                            string key=icon.Type+StudioArtwork.ShapeKey(icon)+string.Join(",",icon.Art.Select(i=>i.Color));
                            if(!seen.Add(key))continue;
                            icon.Id=Studio.Hash(System.Text.Encoding.UTF8.GetBytes(key)).Substring(0,32);
                            pieces.Add(icon);
                        }
                    }
                }
            }
            Check(n==275&&pieces.Count>25,"缺少全套样本或素材");
            Note("Candidates "+pieces.Count);pieces=Catalogue(pieces);
            File.WriteAllBytes(Path.Combine(Dir,"Icons.bin"),Studio.Bytes(pieces));
            Note("Icons "+pieces.Count+" from "+n+" samples\n"+string.Join("\n",pieces.Select(x=>x.Name+" "+x.Type)));
        }catch(System.Exception ex){Note("FAIL "+ex);}
    }
}
