using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.Geometry;
using Autodesk.AutoCAD.Runtime;
using XYDSignTool.Rail;
using Ap=Autodesk.AutoCAD.ApplicationServices.Core.Application;
using WF=System.Windows.Forms;

public static partial class RailRevision
{
    [CommandMethod("XYDFREESELECT",CommandFlags.UsePickSet|CommandFlags.NoBlockEditor)]
    public static void PickFirst(){
        try{
            var doc=Ap.DocumentManager.MdiActiveDocument;
            var db=doc.Database;
            ObjectId regular=ObjectId.Null,free=ObjectId.Null,other=ObjectId.Null;
            Run(db,d=>{
                var assets=new StudioLibrary().Materials();
                regular=Insert(d,new Sign(19){Tint=true}).ObjectId;
                free=Insert(d,new Sign(new RailTemplate{Plates={Demo(assets,PlateFlow.ChineseRight,1)}}){Tint=true},6000).ObjectId;
                var line=new Line(Point3d.Origin,new Point3d(100,0,0));
                var space=d.Get<BlockTableRecord>(db.CurrentSpaceId);Drawing.Write(space);
                space.AppendEntity(line);d.Tr.AddNewlyCreatedDBObject(line,true);other=line.ObjectId;
            });
            Run(db,d=>{
                foreach(var id in new[]{regular,free}){
                    doc.Editor.SetImpliedSelection(new[]{other,id});
                    var sign=Commands.ReadPreselection(d);
                    Check(sign!=null&&sign.Id==id,"PICKFIRST "+id);
                    var draft=StudioCopy.ForEdit(d,sign);
                    Check(draft.Parts.Count>=4,"preselection conversion");
                    Check(Commands.ReadPreselection(d)==null,"cleared");
                    Note("PASS PICKFIRST "+sign.Title);
                }
                doc.Editor.SetImpliedSelection(new[]{other});
                Check(Commands.ReadPreselection(d)==null,"ignore line");
            });
            Run(db,d=>{
                var imported=new Plate{W=2500,H=600,A=400,Original=true,Parts={
                    new Part{Type=PartType.Chinese,Value="售票处",W=500,H=180,X=100,Y=100},
                    new Part{Type=PartType.English,Value="Ticket Office",W=900,H=100,X=100,Y=-100}}};
                var br=Insert(d,new Sign(new RailTemplate{Name="项目标识",Plates={imported}}){Tint=true},-6300);
                var model=Commands.SelectedForFree(d,new[]{br.ObjectId});
                var draft=StudioCopy.ForEdit(d,model);
                Check(draft.Sections!=null&&draft.Parts.First().Type==PartType.Chinese,"import language pair");
                draft.Sections.Mode=Arrangement.Whole;draft.Flow=PlateFlow.ChineseLeft;draft.W=600;draft.H=2500;
                var next=model.ApplyFree(draft);
                d.Replace(new[]{next});
                Check(d.Load(next.Id).CurrentPlate.Sections.Mode==Arrangement.Whole,"import write");
                Note("PASS project template -> vertical");
                foreach(int kind in new[]{23,59}){
                    var split=StudioCopy.ForEdit(d,new Sign(kind){Tint=true});
                    Check(split.Sections.Areas.Count==2&&split.Parts.Any(q=>q.Zone==1),"split "+kind);
                    Note("PASS split "+kind+" "+split.Color+" "+split.Paper(1));
                }
                var station=StudioCopy.ForEdit(d,new Sign(18){Tint=true});
                Check(station.Parts[0].Type==PartType.Chinese,"station language order");
                var numbered=new Sign(58){Tint=true};
                numbered.Text[numbered.Indices.First(k=>numbered.Map[k][1].Contains("编号"))]="12A";
                var combo=StudioCopy.ForEdit(d,numbered);
                Check(combo.Parts.Any(q=>q.Type==PartType.Number&&q.Value=="12A"),"suffix");
                Note("PASS station and number");
            });
            Note("COMPLETE");
        }catch(System.Exception e){Note("FAIL "+e);}
    }
    [CommandMethod("XYDALLFREE")]
    public static void ConvertAll(){
        var db=Ap.DocumentManager.MdiActiveDocument.Database;
        int passed=0;
        for(int i=0;i<Sign.Names.Length;i++)for(int page=0;page<Sign.States[i].Length;page++){
            string sample=i+"."+page+" "+Sign.Names[i];
            try{
                using(var tr=db.TransactionManager.StartTransaction()){
                    var d=new Drawing(db,tr);
                    var s=new Sign(i){Tint=page%2==0,State=page};s.DefaultDimensions();
                    var br=Insert(d,s);
                    var model=Commands.SelectedForFree(d,new[]{br.ObjectId});
                    var p=StudioCopy.ForEdit(d,model);
                    var expected=model.Indices.Where(k=>model.Page(k)==page&&model.Text[k].Length>0).ToList();
                    Check(p.Parts.Count(q=>q.IsText)==expected.Count,"missing fields");
                    var original=p.Parts.ToDictionary(q=>q.Id);
                    var positions=Sign.Attributes(tr,br).ToDictionary(a=>a.Key,a=>new{a.Value.Position,a.Value.Height,a.Value.Invisible});
                    var updated=model.ApplyFree(p);
                    var layout=StudioLayout.Compute(updated,updated.CurrentPlate,p.W,p.H);
                    Check(layout.Items.Count==p.Parts.Count,"missing parts");
                    foreach(var v in layout.Items){
                        var q=original[v.Part.Id];
                        Check(Math.Abs(v.X-q.X)+Math.Abs(v.Y-q.Y)+Math.Abs(v.W-q.W)+Math.Abs(v.H-q.H)<.01,"drift "+q);
                    }
                    d.Replace(new[]{updated});
                    var actual=d.Load(updated.Id);
                    Check(actual.CurrentPlate!=null&&actual.CurrentPlate.Parts.Count==p.Parts.Count,"converted plate");
                    Check(actual.Pages.Length==s.Pages.Length+1&&actual.Pages.Take(s.Pages.Length).SequenceEqual(s.Pages),"lost states");
                    var copy=d.Get<BlockReference>(updated.Id);
                    Check(copy.IsDynamicBlock,"lost native block");
                    var fields=Sign.Attributes(tr,copy);
                    foreach(var q in p.Parts.Where(q=>q.IsText)){
                        var tag=updated.Map[updated.Index(q)][1];
                        Check(fields.TryGetValue(tag,out var a)&&a.TextString==q.Value,"missing attribute "+tag);
                        var prev=positions[s.Map[q.SourceSlot-1][1]];
                        if(!prev.Invisible)Check(prev.Position.DistanceTo(a.Position)<.05&&Math.Abs(prev.Height-a.Height)<.05,"DWG drift "+tag+" "+prev.Position+" / "+a.Position);
                    }
                    actual.ChangeState(page);
                    actual.Parameters(copy,true);
                    actual.ChangeState(s.Pages.Length);
                    actual.Parameters(copy,true);
                    Check(actual.State==s.Pages.Length,"state round trip");
                }
                Note("PASS "+sample);passed++;
            }catch(System.Exception e){Note("FAIL "+sample+" "+e);}
        }
        Note("COMPLETE "+passed+"/"+Sign.States.Sum(x=>x.Length));
    }
    static Plate Demo(List<Part> assets,PlateFlow flow,int split){
        bool vertical=flow!=PlateFlow.Horizontal;
        int w=vertical?1120:3120,h=vertical?3000:800;
        var p=new Plate{W=split==2?w*2:w,H=split==1?h*2:h,A=500,Ratio=1,RowGap=.32,Margin=.18,
            Columns=split==2,Double=split!=0,Center=true,Flow=flow,LowerColor=0x125093,Divider=split==0?0:14,
            DividerLength=split==0?0:(split==2?h:w)*.80};
        for(int row=0;row<=(split==0?0:1);row++){
            var arrow=assets.First(q=>q.Type==PartType.Arrow).Copy();
            arrow.Angle=row==0?-90:90;
            var icon=assets.First(q=>q.Name.StartsWith(row==0?"出站口":"站台 · 列车")).Copy();
            foreach(var q in new[]{arrow,icon,
                new Part{Type=PartType.Chinese,Value=row==0?"出站口":"站台"},
                new Part{Type=PartType.English,Value=row==0?"Exit":"Platform"},
                new Part{Type=PartType.Number,Value=row==0?"12A":"08"}}){
                q.Row=q.Group=row;p.Parts.Add(q);
            }
        }
        return p;
    }
    static void ValidatePlate(Sign s){
        var p=s.CurrentPlate;
        var l=StudioLayout.Compute(s,p,p.W,p.H);
        Check(l.Items.Count==p.Parts.Count,"missing content");
        foreach(var v in l.Items){
            Check(Math.Abs(v.X)+v.Span/2<=p.W/2+.01&&Math.Abs(v.Y)+v.Rise/2<=p.H/2+.01,"outside frame");
            if(p.Double){
                double pos=p.Columns?v.X:-v.Y;
                double distance=pos-(p.Columns?1:-1)*l.DividerOffset;
                Check((v.Part.Row==0?-1:1)*distance>=(p.Columns?v.Span:v.Rise)*.5+p.Divider*.5-.01,"crosses rule");
            }
            foreach(var u in l.Items.Where(u=>u!=v))
                Check(Math.Abs(u.X-v.X)>=(u.Span+v.Span)*.5-.01||Math.Abs(u.Y-v.Y)>=(u.Rise+v.Rise)*.5-.01,"overlap");
        }
        var cn=l.Items[2];var en=l.Items[3];
        if(p.Vertical)Check(l.Items[0].Y>l.Items[1].Y&&l.Items[1].Y>cn.Y&&l.Items[4].Y<cn.Y,"stack");
        if(p.VerticalText)Check(cn.Composed&&en.Angle==-Math.PI/2&&(cn.X<en.X)==(p.Flow==PlateFlow.ChineseLeft),"language order");
        else Check(cn.Y>en.Y&&en.Angle==0,"horizontal pair");
    }
    static double AlignedEdge(double low,double high,PairAlignment mode,bool vertical){
        if(mode==PairAlignment.Center)return (low+high)*.5;
        return (mode==PairAlignment.Start)==vertical?high:low;
    }
    static void PairEdges(Sign s){
        var p=s.CurrentPlate;
        var layout=StudioLayout.Compute(s,p,p.W,p.H);
        double Edge(Placed v,PairAlignment mode){
            double low=double.MaxValue,high=double.MinValue;
            foreach(var path in v.Ink.SelectMany(ink=>ink.Paths))for(int i=0;i<path.Length;i+=2){
                v.Point(path[i],path[i+1],out double x,out double y);
                double coordinate=p.VerticalText?y:x;
                low=Math.Min(low,coordinate);high=Math.Max(high,coordinate);
            }
            return AlignedEdge(low,high,mode,p.VerticalText);
        }
        foreach(var cn in layout.Items.Where(v=>v.Part.Type==PartType.Chinese)){
            var en=layout.Items[layout.Items.IndexOf(cn)+1];var mode=cn.Part.PairAlign;
            Check(mode!=PairAlignment.Auto&&Math.Abs(Edge(cn,mode)-Edge(en,mode))<.001,
                "pair visible edge "+p.Flow+" "+mode+" "+cn.Text);
        }
    }
    [CommandMethod("XYDPAIRREOPEN")]
    public static void ReopenPairs(){
        try{
            var db=Ap.DocumentManager.MdiActiveDocument.Database;
            Run(db,d=>{
                var models=d.All().Select(id=>d.Load(id)).ToArray();
                Check(models.Length==13,"sample count");
                foreach(var model in models){
                    var plate=StudioCopy.ForEdit(d,model);
                    var captions=plate.Parts.Where(q=>q.Type==PartType.Chinese).ToList();
                    Check(captions[0].PairAlign==(model.Standalone&&plate.Double?PairAlignment.Start:PairAlignment.Center),"first alignment");
                    if(plate.Double)Check(captions[1].PairAlign==PairAlignment.End,"second alignment");
                    PairEdges(model);
                    Note("PASS reopened "+model.Title);
                }
            });
            Note("COMPLETE");
        }catch(System.Exception e){Note("FAIL "+e);}
    }
    [CommandMethod("XYDPAIRTEST")]
    public static void PairTest(){
        try{
            var assets=new StudioLibrary().Materials();
            var db=Ap.DocumentManager.MdiActiveDocument.Database;
            foreach(PlateFlow flow in Enum.GetValues(typeof(PlateFlow))){
                foreach(var mode in new[]{PairAlignment.Start,PairAlignment.Center,PairAlignment.End}){
                    for(int split=0;split<3;split++){
                        var p=Demo(assets,flow,split);
                        var s=new Sign(new RailTemplate{Plates={p}}){Tint=true};
                        var before=StudioLayout.Compute(s,p,p.W,p.H);
                        foreach(var cn in p.Parts.Where(q=>q.Type==PartType.Chinese))cn.PairAlign=mode;
                        PairEdges(s);ValidatePlate(s);
                        var after=StudioLayout.Compute(s,p,p.W,p.H);
                        foreach(var v in before.Items.Where(v=>v.Part.Type==PartType.Number||v.Part.IsArt)){
                            var now=after.Items.Single(q=>q.Part==v.Part);
                            Check(Math.Abs(v.X-now.X)+Math.Abs(v.Y-now.Y)<.001,"alignment shifted neighbour");
                        }
                        using(var view=new PlateView{Width=p.Vertical?660:1120,Height=p.Vertical?910:430,EdgeFit=true}){
                            RailPreview.Draw(view,s);Render(view,"align"+(int)mode+(int)flow+split);
                        }
                        p.Center=false;
                        foreach(var q in p.Parts)q.Anchor=2;
                        PairEdges(s);ValidatePlate(s);
                    }
                    using(var tr=db.TransactionManager.StartTransaction()){
                        var d=new Drawing(db,tr);
                        var p=Demo(assets,flow,0);
                        p.Parts.RemoveAll(q=>q.Type!=PartType.Chinese&&q.Type!=PartType.English);
                        p.Parts[0].PairAlign=mode;
                        var s=new Sign(new RailTemplate{Plates={p}}){Tint=true};
                        s.Mask=s.Full;var br=Insert(d,s);
                        var bounds=d.Get<BlockTableRecord>(br.BlockTableRecord).Cast<ObjectId>().Select(d.Get<Entity>)
                            .OfType<Hatch>().Where(q=>q.Visible).Select(q=>q.GeometricExtents).ToList();
                        double Edge(Extents3d box)=>p.VerticalText?AlignedEdge(box.MinPoint.Y,box.MaxPoint.Y,mode,true):
                            AlignedEdge(box.MinPoint.X,box.MaxPoint.X,mode,false);
                        Check(bounds.Count==2&&Math.Abs(Edge(bounds[0])-Edge(bounds[1]))<.01,"DWG alignment "+flow+" "+mode+" "+string.Join(" ",bounds));
                        Check(StudioCopy.ForEdit(d,d.Load(br.ObjectId)).Parts[0].PairAlign==mode,"DWG alignment reload");
                    }
                    Note("PASS "+flow+" "+mode+" / single, rows, columns, reversed group and DWG outlines");
                }
            }
            Note("COMPLETE");
        }catch(System.Exception e){Note("FAIL "+e);}
    }
    static void CheckDrawing(Drawing d,BlockReference br,Sign original){
        var s=Commands.SelectedForFree(d,new[]{br.ObjectId});
        var p=s.CurrentPlate;
        Check(p.Flow==original.CurrentPlate.Flow&&p.Columns==original.CurrentPlate.Columns&&p.Double==original.CurrentPlate.Double,"read back");
        Check(p.Parts.Select(q=>q.PairAlign).SequenceEqual(original.CurrentPlate.Parts.Select(q=>q.PairAlign)),"alignment persistence");
        var attrs=Sign.Attributes(d.Tr,br);
        if(p.VerticalText){
            var en=attrs[s.Map[s.BaseCount+1][1]];
            Check(Math.Abs(Math.Sin(en.Rotation-br.Rotation)+1)<.00001,"rotated attribute "+en.Rotation);
            Check(attrs[s.Map[s.BaseCount][1]].Invisible,"upright source");
        }
        if(!p.Double)return;
        var solids=d.Get<BlockTableRecord>(br.BlockTableRecord).Cast<ObjectId>().Select(d.Get<Entity>).OfType<Solid>().Where(q=>q.Visible).ToArray();
        var boxes=solids.Select(q=>q.GeometricExtents).ToArray();
        double W(Extents3d b)=>b.MaxPoint.X-b.MinPoint.X;
        double H(Extents3d b)=>b.MaxPoint.Y-b.MinPoint.Y;
        double length=p.RuleLength(p.Columns?p.H:p.W);
        Check(boxes.Any(b=>Math.Abs(W(b)-(p.Columns?p.Divider:length))<.01&&Math.Abs(H(b)-(p.Columns?length:p.Divider))<.01),"DWG rule "+string.Join(" ",boxes));
        var paper=solids.Single(q=>q.Color.IsByColor&&(q.Color.ColorValue.ToArgb()&0xffffff)==p.LowerColor).GeometricExtents;
        var layout=StudioLayout.Compute(s,p,p.W,p.H);
        Check(Math.Abs(p.Columns?paper.MinPoint.X-layout.DividerOffset:paper.MaxPoint.Y-layout.DividerOffset)<.01,"band offset "+paper);
        Check(Math.Abs(W(paper)-(p.Columns?p.W/2-layout.DividerOffset:p.W))<.01&&Math.Abs(H(paper)-(p.Columns?p.H:p.H/2+layout.DividerOffset))<.01,"band size "+paper);
    }
    static void ModeForm(StudioLibrary lib,Sign editing,Plate draft){
        IEnumerable<WF.Control> All(WF.Control root){
            foreach(WF.Control c in root.Controls){yield return c;foreach(var sub in All(c))yield return sub;}
        }
        using(var f=new FreeEditor(lib,draft,-1,null,editing))
        using(var host=new WF.Panel{Size=f.Size}){
            f.TopLevel=false;host.Controls.Add(f);host.CreateControl();f.Show();f.PerformLayout();
            void Click(string label)=>All(f).OfType<WF.Button>().Single(b=>b.Text==label).PerformClick();
            WF.ComboBox Find(string label)=>All(f).OfType<WF.ComboBox>().Single(b=>b.Items.Contains(label));
            var list=All(f).OfType<WF.ListBox>().Single();
            list.SelectedIndex=2;Click("右对齐");
            Check(draft.Parts[2].PairAlign==PairAlignment.End,"pair from Chinese");
            list.SelectedIndex=3;Click("居中对齐");
            Check(draft.Parts[2].PairAlign==PairAlignment.Center,"pair from English");
            Click("左对齐");Check(draft.Parts[2].PairAlign==PairAlignment.Start,"left edge");
            Find("左右分栏").SelectedIndex=2;
            Find("右栏").SelectedIndex=1;
            Click("＋ 新指引组");Click("＋ 大数字");
            Check(draft.Parts.Count(q=>q.Row==1)==5,"new items in right section");
            Find("横向排版").SelectedIndex=2;Click("宽高互换");
            Check(draft.Columns&&draft.VerticalText&&draft.W<draft.H,"flow UI");
            list.SelectedIndex=7;Click("下对齐");
            Check(draft.Parts[6].PairAlign==PairAlignment.End&&draft.Parts[2].PairAlign==PairAlignment.Start,"different columns");
            list.SelectedIndex=6;Click("上对齐");
            Check(draft.Parts[6].PairAlign==PairAlignment.Start,"top");
            Click("居中对齐");Check(draft.Parts[6].PairAlign==PairAlignment.Center,"center vertical");
            Find("横向排版").SelectedIndex=1;Click("右对齐");
            Check(draft.Parts[6].PairAlign==PairAlignment.End,"horizontal below");
            Find("横向排版").SelectedIndex=2;
            var view=All(f).OfType<PlateView>().Single();Check(view.Error==null,"UI "+view.Error);
            Render(f,"editor");
            Click("原位更新");Check(f.Result!=null&&f.Result.CurrentPlate.Columns,"submit");
        }
    }
    [CommandMethod("XYDLAYOUTS")]
    public static void Layouts(){
        try{
            var db=Ap.DocumentManager.MdiActiveDocument.Database;
            var lib=new StudioLibrary();var assets=lib.Materials();
            var labels=new[]{"横向","竖排下方横排","竖排中文在左","竖排中文在右"};
            Run(db,d=>{
                Check(Commands.SelectedForFree(d,new ObjectId[0])==null,"empty selection");
                ObjectId first=ObjectId.Null;
                foreach(PlateFlow flow in Enum.GetValues(typeof(PlateFlow))){
                    for(int split=0;split<3;split++){
                        var p=Demo(assets,flow,split);
                        if(split==1&&flow==PlateFlow.Stack)p.DividerLength=0;
                        if(split==2&&flow==PlateFlow.ChineseRight){p.Ratio=.8;p.DividerLength=0;}
                        foreach(var cn in p.Parts.Where(q=>q.Type==PartType.Chinese))
                            cn.PairAlign=split==0?PairAlignment.Center:cn.Row==0?PairAlignment.Start:PairAlignment.End;
                        var temp=new RailTemplate{Name=labels[(int)flow]+new[]{"单栏","上下分栏","左右分栏"}[split],Plates={p}};
                        lib.Templates.Add(temp);
                        var s=new Sign(temp){Tint=true};
                        ValidatePlate(s);PairEdges(s);
                        using(var view=new PlateView{Width=p.Vertical?660:1120,Height=p.Vertical?910:430,EdgeFit=true}){
                            RailPreview.Draw(view,s);Render(view,"mode"+(int)flow+split);
                        }
                        var pt=new Point3d(new[]{0,5200,8100,11000}[(int)flow],new[]{5200,0,-5200}[split],0);
                        var br=d.Place(s,d.Prepare(new[]{s})[s.Key],pt,db.CurrentSpaceId);
                        if(first.IsNull)first=br.ObjectId;
                        CheckDrawing(d,br,s);
                        Note("PASS "+temp.Name);
                    }
                }
                var br0=Insert(d,new Sign(19){Tint=true},-5700);
                br0.Rotation=.23;br0.ScaleFactors=new Scale3d(1.2);
                bool rejected=false;
                try{Commands.SelectedForFree(d,new[]{first,br0.ObjectId});}catch(ArgumentException){rejected=true;}
                Check(rejected,"multiple selection");
                var model=Commands.SelectedForFree(d,new[]{br0.ObjectId});
                var draft=StudioCopy.ForEdit(d,model);
                Check(draft.Parts.Any(q=>q.Type==PartType.Arrow)&&draft.Parts.Any(q=>q.Value=="出站口"),"builtin text");
                ModeForm(lib,model,Studio.Clone(draft));
                var revision=Demo(assets,PlateFlow.ChineseRight,2);
                revision.Parts[2].PairAlign=PairAlignment.Center;
                revision.Parts[7].PairAlign=PairAlignment.End;
                var next=model.ApplyFree(revision);
                d.Replace(new[]{next});
                var second=Commands.SelectedForFree(d,new[]{next.Id});
                var target=d.Get<BlockReference>(next.Id);
                CheckDrawing(d,target,next);
                Check(second.State==model.Pages.Length&&second.CurrentPlate.Columns,"keep base");
                var again=StudioCopy.ForEdit(d,second);
                again.Parts[2].Value="进站口";again.Parts[3].Value="Entrance";
                again.Parts[1]=assets.First(q=>q.Name.StartsWith("进站口")).Copy();
                var third=second.ApplyFree(again);
                d.Replace(new[]{third});
                var selected=d.Load(third.Id);var block=d.Get<BlockReference>(third.Id);
                Check(selected.CurrentPlate.Parts[7].PairAlign==PairAlignment.End,"repeated alignment");
                Check(selected.Pages.Length==second.Pages.Length&&selected.Text[selected.BaseCount]=="进站口","repeated edit");
                Check(block.Position.X==-5700&&Math.Abs(block.Rotation-.23)<1e-6&&Math.Abs(block.ScaleFactors.X-1.2)<1e-6,"transform");
                Note("PASS no/multiple selection, dialog, builtin and repeated in-place edit with transform");
            });
            lib.Save(Path.Combine(Dir,"examples.xydrail"));
            var reopened=StudioLibrary.Open(Path.Combine(Dir,"examples.xydrail"));
            Check(reopened.Templates.Count==12,"reload library");
            foreach(var t in reopened.Templates)PairEdges(new Sign(t));
            Delivery.Copy(db,Path.Combine(Dir,"editable.dwg"),false);
            Note("COMPLETE");
        }catch(System.Exception e){Note("FAIL "+e);}
    }
}
