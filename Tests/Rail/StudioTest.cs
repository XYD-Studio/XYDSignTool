using System;
using System.IO;
using System.Linq;
using Autodesk.AutoCAD.Runtime;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.Geometry;
using XYDSignTool.Rail;
using Ap=Autodesk.AutoCAD.ApplicationServices.Core.Application;

public class StudioTest
{
    static readonly string Root=Path.GetDirectoryName(typeof(StudioTest).Assembly.Location);
    static void Log(string line)=>File.AppendAllText(Path.Combine(Root,"studio.txt"),line+"\n");
    static void Test(bool ok,string msg){if(!ok)throw new System.Exception(msg);Log("PASS "+msg);}
    static Plate Sample(string name)=>new Plate{Name=name,W=5200,H=1200,A=400,Double=true,Parts={
        new Part{Type=PartType.Arrow,Rotate=true,W=100,H=100,Art={new InkPath{Paths={new double[]{-50,0,0,50,50,0,15,0,15,-50,-15,-50,-15,0}}}}},
        new Part{Type=PartType.Chinese,Value="出站口"},
        new Part{Type=PartType.English,Value="Exit"},
        new Part{Type=PartType.Number,Value="08",Group=1},
        new Part{Type=PartType.Number,Value="A1–A5",Row=1},
        new Part{Type=PartType.Chinese,Value="地铁换乘",Row=1},
        new Part{Type=PartType.English,Value="Metro",Row=1}
    }};
    static void Run(Database db,Action<Drawing> act){
        using(var tr=db.TransactionManager.StartTransaction()){act(new Drawing(db,tr));tr.Commit();}
    }
    static void View(System.Windows.Forms.Form f,string file,Action action=null){
        using(f)using(var panel=new System.Windows.Forms.Panel{Size=f.Size}){
            f.TopLevel=false;panel.Controls.Add(f);panel.CreateControl();f.Show();f.PerformLayout();
            action?.Invoke();
            using(var pic=new System.Drawing.Bitmap(f.Width,f.Height)){
                f.DrawToBitmap(pic,new System.Drawing.Rectangle(0,0,f.Width,f.Height));
                pic.Save(Path.Combine(Root,file+".png"));
            }
        }
    }
    [CommandMethod("XYDSTUDIOCDR")]
    public void ReadCdr(){
        File.WriteAllText(Path.Combine(Root,"studio.txt"),"");
        try{
            var file=Environment.GetEnvironmentVariable("XYD_TEST_CDR");
            var a=new XYDSignTool.CdrImport.CorelReader(System.Threading.CancellationToken.None,Log).Read(file,1);
            var groups=a.Items.Where(v=>v.Group!=0).GroupBy(v=>v.Group).OrderByDescending(g=>g.Count()).ToList();
            Log("Items "+a.Items.Count+" text "+a.Items.Count(i=>i.Text!=null)+" groups "+groups.Count+" report "+a.Report);
            foreach(var g in groups.Where(group=>group.Any(i=>i.Text!=null)).Take(10)){
                var plate=StudioArtwork.Convert(g,file,1,100);
                Log(g.Key+" "+plate.W+"x"+plate.H+" "+plate.Parts.Count+" "+string.Join(" ",plate.Parts.Where(v=>v.IsText).Take(4).Select(v=>v.Value+"("+v.Font+")")));
            }
            var batch=new StudioBatch(a,file,100);Log("candidate count "+batch.Items.Count);
            File.WriteAllBytes(Path.Combine(Root,"input-drafts.bin"),Studio.Bytes(batch.Items.Select(it=>it.Plate).ToList()));
            var form=new IntakeWindow(new StudioLibrary());
            View(form,"import",()=>form.Display(batch));
            // The inc.cdr fixture contains loose symbols as well as complete panels.
            var framed=batch.Items.Where(i=>i.Plate.Parts.Any(p=>p.Type==PartType.Background)).ToArray();
            IntakeItem Pick(string text,int width)=>framed.First(i=>Math.Abs(i.Plate.W-width)<.1&&i.Plate.Parts.Any(p=>p.Value==text));
            var chosen=new[]{Pick("出站口",1500),Pick("出站口",2000),Pick("出站口",2500),Pick("站台",1500)};
            var titles=new[]{"箭头指引","标准","带编号","站台编号"};
            Test(chosen.Distinct().Count()==4,"four CDR groups");
            for(int i=0;i<chosen.Length;i++){
                var it=chosen[i];it.Include=true;it.Plate.Name=titles[i];it.Target=i==3?"示例站台":"示例出站引导";
            }
            var arrow=chosen[0].Plate.Parts.Where(v=>v.Type==PartType.Fixed).OrderBy(p=>p.X).First();
            int arrows=batch.Mark(chosen[0],new[]{arrow},PartType.Arrow,"下行箭头",true,true);
            var symbol=chosen[0].Plate.Parts.Where(v=>v.Type==PartType.Fixed).ToArray();
            int icons=batch.Mark(chosen[0],symbol,PartType.Icon,"出站口图标",true,true);
            Log("auto reused arrows "+arrows+" icons "+icons);
            Test(arrows>0&&icons>0&&symbol.Length==3,"reuse CDR arrow and compound icon");
            var preview=new IntakeWindow(new StudioLibrary());
            View(preview,"selected",()=>{
                preview.Display(batch);
                preview.Controls.OfType<System.Windows.Forms.FlowLayoutPanel>().SelectMany(v=>v.Controls.OfType<System.Windows.Forms.CheckedListBox>()).First().SelectedIndex=chosen[0].Number-1;
            });
            var db=Ap.DocumentManager.MdiActiveDocument.Database;
            var library=batch.Prepare(new StudioLibrary(),out var report);Log(report);
            string path=Path.Combine(Root,"sample-"+Studio.Id()+".xydrail");library.Save(path);
            var saved=StudioLibrary.Open(path);Test(saved.Templates.Count==2&&saved.Assets.Count==2,"saved batch");
            Run(db,d=>{
                int index=0;
                foreach(var t in saved.Templates){
                    var m=new Sign(t.Snapshot()){Tint=true};
                    for(int k=0;k<m.Pages.Length;k++){
                        m.State=k;m.DefaultDimensions();m.Id=ObjectId.Null;
                        d.Place(m,d.Prepare(new[]{m})[m.Key],new Point3d(index++*3000,0,0),db.CurrentSpaceId);
                    }
                }
            });
            db.UpdateExt(true);
            Delivery.Copy(db,Path.Combine(Root,"cdr-live.dwg"),false);
            Delivery.Copy(db,Path.Combine(Root,"cdr-curves.dwg"),true);
            Delivery.Copy(db,Path.Combine(Root,"cdr-final.dwg"),true,null,null,true);
            using(var copy=new Database(false,true)){
                copy.ReadDwgFile(Path.Combine(Root,"cdr-curves.dwg"),FileOpenMode.OpenForReadAndAllShare,true,"");copy.CloseInput(true);
                Run(copy,d=>{
                    var list=d.All().Select(id=>d.Load(id)).ToList();
                    Test(list.Count==4&&list.All(m=>m.Mask==m.Full),"CDR outlined reopen");
                    foreach(var m in list)m.Restore();
                    d.Replace(list);
                    Test(list.All(m=>d.Load(m.Id).Mask.IsZero),"CDR restore all");
                });
            }
            Log("COMPLETE");
        }catch(System.Exception ex){Log(ex.ToString());}
    }
    [CommandMethod("XYDSTUDIOVIEWS")]
    public void SetSampleViews(){
        File.WriteAllText(Path.Combine(Root,"studio.txt"),"");
        try{
            foreach(var prefix in new[]{"studio","cdr"})foreach(var state in new[]{"live","curves","final"}){
                string name=prefix+"-"+state;
                var file=Path.Combine(Root,name+"-view.dwg");
                using(var db=new Database(false,true)){
                    db.ReadDwgFile(Path.Combine(Root,name+".dwg"),FileOpenMode.OpenForReadAndAllShare,true,"");db.CloseInput(true);
                    Run(db,d=>{
                        var vp=d.Get<ViewportTableRecord>(d.Get<ViewportTable>(db.ViewportTableId)["*Active"]);
                        Drawing.Write(vp);vp.GridEnabled=false;
                        vp.CenterPoint=new Point2d(prefix=="cdr"?4400:2700,0);vp.Width=13100;vp.Height=7400;
                    });
                    db.SaveAs(file,DwgVersion.AC1032);
                }
                using(var reopened=new Database(false,true)){
                    reopened.ReadDwgFile(file,FileOpenMode.OpenForReadAndAllShare,true,"");reopened.CloseInput(true);
                    Run(reopened,d=>{
                        var ids=d.All(true).ToList();
                        Test(ids.Count==(prefix=="cdr"?4:2)&&XYDSignTool.SignExtractor.ExtractFromDatabase(reopened,true).Count==0,name+" reference count and quantity");
                        foreach(var id in ids){
                            var br=d.Get<BlockReference>(id);
                            var s=br.IsDynamicBlock?d.Load(id):Recovery.Read(d.Tr,br);
                            Test(s!=null&&s.Ordinary==(state=="final")&&(state=="live"||s.Mask==s.Full),name+" metadata "+br.Handle);
                        }
                    });
                }
            }
            Log("COMPLETE");
        }catch(System.Exception e){Log(e.ToString());}
    }
    [CommandMethod("XYDSTUDIOBASE")]
    public void CheckAllBases(){
        File.WriteAllText(Path.Combine(Root,"studio.txt"),"");
        var db=Ap.DocumentManager.MdiActiveDocument.Database;
        foreach(int kind in Enumerable.Range(0,Sign.Names.Length).Where(Studio.Compatible)){
            try{
                var plate=Sample("新双层");
                var model=new Sign(new RailTemplate{Name=Sign.Names[kind],Base=kind,Plates={plate}}){Tint=true};
                model.State=model.Pages.Length-1;model.DefaultDimensions();
                using(var tr=db.TransactionManager.StartTransaction()){
                    var d=new Drawing(db,tr);
                    var br=d.Place(model,d.Prepare(new[]{model})[model.Key],Point3d.Origin,db.CurrentSpaceId);
                    var size=br.GeometricExtents;
                    var m=d.Load(br.ObjectId);
                    Test(m.State==model.State&&m.Pages.Length==model.Pages.Length&&Math.Abs(size.MaxPoint.X-size.MinPoint.X-m.Size[0])<.15,
                        kind+" "+model.Title+" "+size);
                }
            }catch(System.Exception ex){Log("FAIL "+kind+" "+ex.Message);}
        }
        Log("COMPLETE");
    }
    static void LayoutChecks(){
        bool Near(double a,double b)=>Math.Abs(a-b)<.001;
        var p=Sample("测量");p.Parts.Add(new StudioLibrary().Materials().First(a=>a.Type==PartType.Arrow).Copy());p.Parts.Last().Row=1;
        var s=new Sign(new RailTemplate{Plates={p}});
        StudioLayout At(double w)=>StudioLayout.Compute(s,p,w,p.H);
        foreach(double space in new[]{.20,.25,.30})foreach(double gap in new[]{.15,.20}){
            p.Space=space;p.Gap=gap;
            var a=At(p.W).Items;
            Test(Near(a[1].Y+a[1].H/2-a[2].Y+a[2].H/2,320)&&Near(a[1].X-a[1].W/2-a[0].X-p.A/2,400*gap)&&
                Near(a[3].X-a[3].W/2-Math.Max(a[1].X+a[1].W/2,a[2].X+a[2].W/2),400*space),"bilingual height and gaps "+gap+" "+space);
        }
        foreach(var value in new[]{"08","A","12","A12","1–3","A1–A5"}){
            s.Edit(2,value,false);
            Test(Near(At(p.W).Items[3].H,360),"number "+value);
        }
        s.Edit(2,"08",false);
        var original=At(p.W);s.Edit(0,"南广场出站口与车站联络通道",false);
        var measured=At(40000).Items;
        double required=measured[3].X+measured[3].W/2+20000+p.A*p.Margin;
        var reduced=At(required*.85);
        Test(Near(reduced.Factor,.85)&&Near(reduced.Items[0].H,340*.8)&&Near(reduced.Items.Last().H,272*.8)&&
            Near(reduced.Items[3].H,306)&&Near(reduced.Items[4].H,244.8),"both rows at 85 percent");
        s.Edit(0,"出站口",false);
        Test(Near(original.Items[3].X,At(p.W).Items[3].X),"reflow is repeatable");
        p.Right=true;var right=At(p.W).Items[0];
        Test(Near(right.X+p.A/2,p.W/2-p.Margin*p.A),"right alignment");
        var arrow=p.Parts.First();
        for(int i=0;i<8;i++){s.Angles[arrow.Id]=i*45;Test(Near(At(p.W).Items[0].Angle,-i*Math.PI/4),"direction "+i);}
        s.HiddenArrows.Add(arrow.Id);
        Test(At(p.W).Items.All(i=>i.Part!=arrow)&&s.Pages.Length==1,"hide without new state");
        var rotated=arrow.Copy();rotated.Type=PartType.Fixed;
        foreach(var path in rotated.Art[0].Paths)for(int i=0;i<path.Length;i+=2){double x=path[i];path[i]=-2*path[i+1];path[i+1]=2*x;}
        var similar=rotated.Copy();similar.Art[0].Paths[0][0]+=25;
        var dest=new Plate{Parts={rotated,similar}};
        Test(StudioArtwork.Reuse(dest,new[]{arrow},arrow)==1&&dest.Parts[0].Rotate&&dest.Parts[1].Type==PartType.Fixed,"reuse rotated scaled arrow only");
        var prior=new Plate{Original=true,W=9000,H=1000,Parts={
            new Part{Type=PartType.Chinese,Value="旅客止步",W=1800,H=400,X=-2250,Zone=1},
            new Part{Type=PartType.Chinese,Value="出站口",W=1200,H=400,X=1400,Zone=2},arrow.Copy()}};
        prior.Parts[2].Locked=true;prior.Parts[2].Zone=2;prior.Parts[2].X=3200;
        var model=new Sign(new RailTemplate{Plates={prior}});
        model.Edit(1,"南广场出站口",false);
        var positions=StudioLayout.Compute(model,prior,9000,1000).Items;
        Test(Near(positions[0].X,-2250)&&Near(positions[2].X,3200)&&positions[1].X-positions[1].W/2>=0&&
            positions[1].X+positions[1].W/2<=3150.001,"locked divider and independent zones");
        var update=Studio.Clone(prior);update.Parts.Reverse();
        foreach(var v in update.Parts)v.Id=Studio.Id();
        Test(StudioBatch.Match(prior,update)==0&&update.Parts.Last().Id==prior.Parts.First().Id,"reordered CDR fields");
    }
    static void ExternalChecks(){
        var folder=Environment.GetEnvironmentVariable("XYD_STUDIO_FIXTURES");
        if(string.IsNullOrEmpty(folder))return;
        var library=StudioLibrary.Open(Directory.GetFiles(Path.Combine(folder,"studio-cdr"),"sample-*.xydrail").OrderByDescending(File.GetLastWriteTimeUtc).First());
        var user=new StudioLibrary();
        var merged=user.Merge(library,out var report);
        Test(merged.Templates.Count==2&&merged.Assets.Count==2&&user.Templates.Count==0,"merge without overwriting");
        bool refused=false;
        try{merged.Merge(library,out _);}catch(InvalidOperationException){refused=true;}
        Test(refused,"duplicate library import");
        var exit=merged.Templates.Single(t=>t.Plates.Count==3);
        var old=exit.Plates.Single(p=>p.Name=="箭头指引");
        var drafts=Studio.Read<System.Collections.Generic.List<Plate>>(File.ReadAllBytes(Path.Combine(folder,"studio-cdr","input-drafts.bin")));
        var fresh=drafts.Single(q=>q.Parts.Any(f=>f.Value=="出站口")&&Math.Abs(q.W-1500)<.1&&q.Parts.Any(f=>f.Type==PartType.Background));
        Test(StudioBatch.Match(old,fresh)==0&&fresh.Parts.Count(p=>p.IsArt)==2,"update multi-path icon from raw CDR");
        var batch=new StudioBatch(new XYDSignTool.CdrImport.Artwork(),"",1);
        batch.Items.Add(new IntakeItem{Number=1,UpdateId=old.Id,Target=exit.Name,Plate=fresh,Include=true});
        var oldModel=new Sign(exit.Snapshot()){State=exit.Plates.IndexOf(old)};
        oldModel.Edit(oldModel.Index(oldModel.CurrentPlate.Parts.Single(p=>p.Type==PartType.Chinese)),"南广场出站口",false);
        var replacement=batch.Prepare(merged,out _);var changed=replacement.Templates.Single(t=>t.Id==exit.Id);
        var newModel=oldModel.Upgrade(changed.Snapshot());
        Test(changed.Version==exit.Version+1&&oldModel.Custom.Version==exit.Version&&newModel.Text.Contains("南广场出站口")&&
            newModel.CurrentPlate.Id==old.Id&&newModel.Custom.Plates.All(p=>p.Source==""),"manual upgrade retains values, original unchanged");
        using(var copy=new Database(false,true)){
            copy.ReadDwgFile(Path.Combine(folder,"native-smoke","native-grips.dwg"),FileOpenMode.OpenForReadAndAllShare,true,"");copy.CloseInput(true);
            Run(copy,d=>{
                d.Refresh(d.All().ToList(),true);
                var models=d.All().Select(id=>d.Load(id)).ToList();
                Test(models.Count==2&&models.All(m=>m.State==m.Pages.Length-1)&&models.Any(m=>m.Size[0]==3370&&m.Size[1]==920)&&
                    models.Any(m=>m.Size[0]==5570&&m.Size[1]==1320),"refresh after native grips without plugin");
            });
        }
    }
    static void Repeated(RailTemplate template){
        using(var db=new Database(true,true)){
            int i=0;
            foreach(int limit in new[]{1,100}){
                Run(db,d=>{
                    var sign=new Sign(template){Tint=true};
                    var def=d.Prepare(new[]{sign})[sign.Key];
                    for(;i<limit;i++){
                        sign.Id=ObjectId.Null;
                        d.Place(sign,def,new Point3d((i%10)*5500,i/10*1800,0),db.CurrentSpaceId);
                    }
                    int count=d.Get<BlockTable>(db.BlockTableId).Cast<ObjectId>().Count(id=>d.Get<BlockTableRecord>(id).Name.StartsWith("XYD_RAIL_DEF_"));
                    Test(count==1&&d.All().Count()==limit,"one shared template / "+limit+" instances");
                });
                string path=Path.Combine(Root,"repeat-"+limit+".dwg");
                Delivery.Copy(db,path,false);Log("size "+limit+" = "+new FileInfo(path).Length+" bytes");
            }
        }
    }
    [CommandMethod("XYDSTUDIOTEST")]
    public void Check(){
        File.WriteAllText(Path.Combine(Root,"studio.txt"),"");
        try{
            var db=Ap.DocumentManager.MdiActiveDocument.Database;
            LayoutChecks();ExternalChecks();
            var t=new RailTemplate{Plates={Sample("常规"),Sample("换乘")}};
            Repeated(t);
            var lib=new StudioLibrary{Templates={t}};
            var path=Path.Combine(Root,Studio.Id()+".xydrail");
            lib.Save(path);lib=StudioLibrary.Open(path);
            var other=lib.Target(Sign.Names[19],19);
            other.Plates.Add(Sample("右转"));other.Plates.Add(Sample("双层"));lib.Save(path);
            Test(StudioLibrary.Open(path+".bak").Templates.Count==1,"backup opens");
            var conflict=StudioLibrary.Open(path);var stale=StudioLibrary.Open(path);conflict.Templates[0].Version++;conflict.Save(path);
            bool blocked=false;
            try{stale.Save(path);}catch(IOException){blocked=true;}
            Test(blocked&&StudioLibrary.Open(path).Templates.Count==2,"concurrent write rejected");
            var duplicate=StudioLibrary.Open(path);duplicate.Templates[0].Plates.Add(Sample("常规"));
            blocked=false;
            try{duplicate.Save(path);}catch(ArgumentException){blocked=true;}
            Test(blocked&&StudioLibrary.Open(path).Templates[0].Plates.Count==2,"duplicate state rejected");
            var s=new Sign(lib.Templates[0]){Tint=true};
            var l=StudioLayout.Compute(s,s.CurrentPlate,5200,1200);
            Test(Math.Abs(l.Items[3].H-360)<.001&&Math.Abs(l.Items[4].H-288)<.001,"visible number height");
            View(new FreeEditor(lib,Sample("常规")),"editor");
            var form=new FreeEditor(lib);
            View(form,"editor-flow",()=>{
                System.Collections.Generic.IEnumerable<System.Windows.Forms.Control> ControlsOf(System.Windows.Forms.Control control){
                    foreach(System.Windows.Forms.Control child in control.Controls){
                        yield return child;
                        foreach(var nested in ControlsOf(child))yield return nested;
                    }
                }
                void Click(string label)=>ControlsOf(form).OfType<System.Windows.Forms.Button>().First(v=>v.Text==label).PerformClick();
                Click("＋ 新指引组");Click("＋ 大数字");Click("复制组");Click("整组前移");
                Test(form.Draft.Parts.Count==10&&form.Draft.Parts.First().Group==1,"editor duplicate and reorder");
                Test(form.Draft.Parts[1].Name=="出站口"&&form.Draft.Parts[2].Value=="出站口","default icon matches caption");
                Click("换层");
                Test(form.Draft.Double&&form.Draft.Parts.Count(v=>v.Row==1)==5,"editor switch layers");
                var selectors=ControlsOf(form).OfType<System.Windows.Forms.ListBox>().Single();
                selectors.SelectedIndex=1;
                foreach(string axis in new[]{"左右镜像","上下镜像"})
                    ControlsOf(form).OfType<System.Windows.Forms.CheckBox>().Single(v=>v.Text==axis).Checked=true;
                var gallery=ControlsOf(form).OfType<MaterialGrid>().Single();
                MaterialGrid.Tile[] Tiles()=>ControlsOf(gallery).OfType<MaterialGrid.Tile>().ToArray();
                var icons=Tiles();
                Test(gallery.Visible&&icons.Length>=35&&icons.All(tile=>tile.Asset.Type==PartType.Icon)&&
                    icons.Single(tile=>tile.Selected).Asset.Name=="出站口","show icon grid and highlight selected");
                var original=form.Draft.Parts[1];var neighbor=form.Draft.Parts[0];original.Angle=90;
                icons.Single(tile=>tile.Asset.Name=="母婴室").PerformClick();
                var replacement=form.Draft.Parts[1];
                Test(replacement.MirrorX&&replacement.MirrorY&&replacement.Name=="母婴室"&&replacement.Angle==90&&
                    replacement.Id==original.Id&&replacement.Group==original.Group&&replacement.Row==original.Row&&
                    replacement.Anchor==original.Anchor&&form.Draft.Parts[0]==neighbor&&form.Draft.Parts.Count==10,
                    "one click replaces only current icon and retains mirrors, angle, group and layer");
                icons.Single(tile=>tile.Asset.Name=="进站口").PerformClick();
                Test(icons.Single(tile=>tile.Selected).Asset.Name=="进站口"&&form.Draft.Parts[1].Name=="进站口","repeat choice without reopening");
                selectors.SelectedIndex=2;Test(!gallery.Visible,"no gallery for text");
                selectors.SelectedIndex=0;
                Test(gallery.Visible&&Tiles().All(tile=>tile.Asset.Type==PartType.Arrow),"arrow gallery");
                Tiles().Single(tile=>tile.Asset.Name=="右转箭头").PerformClick();
                Test(form.Draft.Parts[0].Name=="右转箭头","pick arrow");
                selectors.SelectedIndex=1;
                Click("收起");Test(!Tiles()[0].Visible,"collapse gallery");
                Click("展开");Test(Tiles()[0].Visible,"expand gallery");
                void SetRule(string text,decimal value){
                    var label=ControlsOf(form).OfType<System.Windows.Forms.Label>().Single(v=>v.Text==text);
                    label.Parent.Controls.OfType<System.Windows.Forms.NumericUpDown>().Single().Value=value;
                }
                SetRule("横线宽 mm",8);SetRule("横线长 mm",1600);
                Test(form.Draft.Divider==8&&form.Draft.DividerLength==1600,"set divider in editor");
            });
            var many=new RailTemplate();
            for(int i=0;i<33;i++)many.Plates.Add(new Plate{Name="状态"+i,Parts={new Part{Type=PartType.Number,Value="08"},new Part{Type=PartType.English,Value="Exit"}}});
            var big=new Sign(many);big.Sync(32,true);big.Edit(62,"A12",true);big.Edit(65,"Long",true);
            Test(big.Independent(32)&&!big.Independent(0)&&big.Outlined(62)&&big.Outlined(65)&&!big.Outlined(1)&&big.Text[0]=="08","wide flags");
            Run(db,d=>{
                var baseSign=new Sign(19);var p=StudioCopy.Current(d,baseSign,true);
                Log("parts "+string.Join(",",p.Parts));
                Test(p.Parts.Any(q=>q.Type==PartType.Arrow)&&p.Parts.Any(q=>q.Value=="Exit"),"copy built-in");
                View(new FreeEditor(lib,p),"copied");
                var screen=StudioCopy.Current(d,new Sign(2),true,1);
                Test(screen.W==2000&&screen.Parts.Any(q=>q.Value=="Exit")&&screen.Parts.Any(q=>q.IsArt),"copy right static panel only");
                var split=StudioCopy.Current(d,new Sign(23),false);
                Test(split.Parts.Count(q=>q.Type==PartType.Background)==2&&split.Parts.Any(q=>q.Zone==1)&&split.Parts.Any(q=>q.Zone==2),"split state backing and separate zones");
            });
            using(var temp=new Database(true,true)){
                Run(temp,d=>{
                    d.Place(big,d.Prepare(new[]{big})[big.Key],Point3d.Origin,temp.CurrentSpaceId);
                    var re=d.Load(big.Id);
                    Test(re.Independent(32)&&re.Outlined(65)&&!re.Outlined(1)&&re.Text[62]=="A12","large state drawing");
                });
            }
            using(var ext=new Database(true,true)){
                Run(ext,d=>{
                    var stock=new Sign(other){State=0};
                    d.Place(stock,d.Prepare(new[]{stock})[stock.Key],Point3d.Origin,ext.CurrentSpaceId);
                });
                var output=Path.Combine(Root,"stock-final.dwg");
                Delivery.Copy(ext,output,true,null,null,true);
                using(var reopen=new Database(false,true)){
                    reopen.ReadDwgFile(output,FileOpenMode.OpenForReadAndAllShare,true,"");reopen.CloseInput(true);
                    Run(reopen,d=>{
                        var flat=Recovery.Read(d.Tr,d.Get<BlockReference>(d.All(true).Single()));
                        Test(flat.Custom==null&&flat.Ordinary&&!flat.Text.Contains("A1–A5"),"stock final omits added states");
                        flat.Restore();d.Replace(new[]{flat});
                        Test(!d.Get<BlockReference>(flat.Id).IsDynamicBlock,"restored stock remains ordinary");
                    });
                }
            }
            var b=new Sign(other){Tint=true,State=3};
            s.HiddenArrows.Add(s.Custom.Plates.Last().Parts[0].Id);s.Angles[s.CurrentPlate.Parts[0].Id]=90;
            Native.Build(s,"Sample",Path.Combine(Root,"self.dxf"));
            Native.Build(b,"Sample",Path.Combine(Root,"extended.dxf"));
            Log("DXF ready");
            Run(db,d=>{
                foreach(var m in new[]{s,b}){
                    var def=d.Prepare(new[]{m})[m.Key];
                    Log("imported "+m.Title);
                    var br=d.Place(m,def,new Point3d(m==s?0:6000,0,0),db.CurrentSpaceId);
                    var props=br.DynamicBlockReferencePropertyCollection.Cast<DynamicBlockReferenceProperty>();
                    var vis=props.Single(x=>x.PropertyName=="标识状态");
                    Test(vis.GetAllowedValues().Length==m.Pages.Length,"states "+m.Pages.Length);
                    foreach(var value in vis.GetAllowedValues()){vis.Value=value;Test(vis.Value.Equals(value),"select "+value);}
                    var w=props.Single(x=>x.PropertyName=="外框横向图长");
                    w.Value=(double)w.Value+150;
                    Test(d.Load(br.ObjectId).Size[0]==m.Size[0]+150,"stretch");
                }
            });
            Run(db,d=>{
                var signs=d.All().Select(id=>d.Load(id)).ToList();
                var model=signs[0];model.Edit(2,"South Exit",false);
                model.Sync(1,true);model.Edit(3,"A1–A5",true);model.Tint=false;model.Wipe=false;
                d.Replace(new[]{model});
                Test(d.Load(model.Id).Text[3]=="A1–A5","outlined edit");
            });
            using(var target=new Database(true,true)){
                var dest=SymbolUtilityServices.GetBlockModelSpaceId(target);
                Run(db,d=>{
                    var all=d.All().ToArray();
                    using(var map=new IdMapping())db.WblockCloneObjects(new ObjectIdCollection(all),dest,map,DuplicateRecordCloning.Ignore,false);
                });
                Run(target,d=>{
                    var items=d.All().Select(id=>d.Load(id)).ToArray();
                    Test(items.Length==2&&items.All(m=>m.Custom!=null&&m.Text.Contains("A1–A5")),"clipboard hard references");
                    foreach(var sign in items){
                        for(int i=0;i<4;i++){
                            sign.Tint=(i&1)!=0;sign.Wipe=(i&2)!=0;
                            d.Replace(new[]{sign});
                            var reloaded=d.Load(sign.Id);
                            Test(reloaded.Appearance==i&&reloaded.Pages.Length==sign.Pages.Length,"appearance "+i);
                        }
                    }
                });
            }
            string FileAt(string label)=>Path.Combine(Root,"studio-"+label+".dwg");
            Delivery.Copy(db,FileAt("live"),false);
            Delivery.Copy(db,FileAt("curves"),true);
            Delivery.Copy(db,FileAt("final"),true,null,null,true);
            foreach(var suffix in new[]{"live","curves","final"}){
                using(var copy=new Database(false,true)){
                    copy.ReadDwgFile(FileAt(suffix),FileOpenMode.OpenForReadAndAllShare,true,"");copy.CloseInput(true);
                    Run(copy,d=>{
                        var ids=d.All(true).ToList();Test(ids.Count==2,suffix+" reopen");
                        foreach(var id in ids){
                            var br=d.Get<BlockReference>(id);
                            var m=br.IsDynamicBlock?d.Load(id):Recovery.Read(d.Tr,br);
                            Test(m.Text.Contains("A1–A5"),"identifier "+m.Title);
                            if(m.Standalone&&m.Pages.Length==2)Test(m.HiddenArrows.Count==1&&m.Angles.Values.Contains(90),"instance arrow flags");
                            if(suffix=="live")continue;
                            m.Restore();d.Replace(new[]{m});
                            Test(m.Mask==0,"restore "+m.Title);
                        }
                    });
                }
            }
            Log("COMPLETE");
        }catch(System.Exception e){Log(e.ToString());}
    }
}
