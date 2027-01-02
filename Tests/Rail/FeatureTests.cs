using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.Geometry;
using Autodesk.AutoCAD.Runtime;
using XYDSignTool.Rail;
using WF=System.Windows.Forms;
using Tools=XYDSignTool.AttributeTools;
using Ap=Autodesk.AutoCAD.ApplicationServices.Core.Application;

public static partial class RailRevision
{
    [CommandMethod("XYDREGIONUI")]
    public static void RegionUI(){
        IEnumerable<WF.Control> All(WF.Control root){
            foreach(WF.Control c in root.Controls){yield return c;foreach(var item in All(c))yield return item;}
        }
        try{
            Run(Ap.DocumentManager.MdiActiveDocument.Database,d=>{
                var s=new Sign(1){Tint=true};Insert(d,s);
                var draft=StudioCopy.ForEdit(d,s);
                using(var f=new FreeEditor(new StudioLibrary(),draft,s.Kind,null,s))
                using(var host=new WF.Panel{Size=f.Size}){
                    f.TopLevel=false;host.Controls.Add(f);host.CreateControl();f.Show();f.PerformLayout();
                    var list=All(f).OfType<WF.ListBox>().Single();
                    var view=All(f).OfType<PlateView>().Single();
                    var mode=All(f).OfType<WF.ComboBox>().Single(c=>c.Items.Contains("局部自适应"));
                    var group=All(f).OfType<WF.ComboBox>().Single(c=>c.Items.OfType<XYDSignTool.Rail.Section>().Any());
                    void Click(string label)=>All(f).OfType<WF.Button>().Single(c=>c.Text==label).PerformClick();
                    Check(view.Error==null&&draft.Sections.Areas.All(a=>!a.Arrange),"initial flow "+view.Error);
                    Render(f,"gate-before");Render(view,"gate-original");
                    var pad=(WF.NumericUpDown)All(f).OfType<WF.Label>().Single(c=>c.Text=="边距 × a").Parent.Controls.OfType<WF.NumericUpDown>().Single();
                    group.SelectedItem=draft.Sections.Areas.Single(a=>a.Id==1);
                    var initial=view.LayoutResult.Items.First(v=>v.Part.Zone==1);
                    pad.Value=.45m;
                    Check(draft.Sections.Areas.Single(a=>a.Id==1).Padding==.45&&
                        Math.Abs(view.LayoutResult.Items.Single(v=>v.Part==initial.Part).X-initial.X)>1,"left margin");
                    pad.Value=.15m;
                    Click("＋ 添加下行");
                    Check(draft.Parts.Count(q=>q.Zone==1&&q.LocalRow==1)==4,"lower row UI");
                    list.SelectedIndex=draft.Parts.FindIndex(q=>q.Zone==1&&q.LocalRow==1&&q.Type==PartType.Chinese);
                    All(f).OfType<WF.TextBox>().Single(c=>c.Text=="出站口").Text="问询处";
                    list.SelectedIndex=draft.Parts.FindIndex(q=>q.Zone==1&&q.LocalRow==1&&q.Type==PartType.English);
                    All(f).OfType<WF.TextBox>().Single(c=>c.Text=="Exit").Text="Information";
                    Check(view.Error==null&&draft.Parts.Any(a=>a.Value=="问询处"),"text input "+view.Error);
                    Check(draft.Sections.Areas.Where(a=>a.Id!=1).All(a=>!a.Arrange),"unrelated zone changed");
                    Render(f,"gate-after");Render(view,"gate-edited");
                    var round=All(f).OfType<WF.CheckBox>().Single(c=>c.Text=="圆角");
                    round.Checked=true;
                    var linked=All(f).OfType<WF.CheckBox>().Single(c=>c.Text=="四角相同");
                    linked.Checked=false;
                    All(f).OfType<WF.Label>().Single(c=>c.Text=="左上").Parent.Controls.OfType<WF.NumericUpDown>().First().Value=80;
                    Check(draft.Corners[3]==80&&draft.Corners[2]==16,"corner controls");
                    group.SelectedItem=draft.Sections.Areas.Single(a=>a.Id==2);
                    Click("＋ 添加下行");
                    var upper=view.LayoutResult.Items.Where(v=>v.Part.Zone==2&&v.Part.LocalRow==0).ToList();
                    Check(upper.Single(v=>v.Part.Type==PartType.Arrow).X>upper.Single(v=>v.Part.Type==PartType.Chinese).X,"right arrow direction");
                    Check(view.LayoutResult.Items.Count(v=>v.Part.Zone==2&&v.Part.LocalRow==1)==4,"right lower row");
                    mode.SelectedIndex=1;Check(view.Error==null,"global "+view.Error);
                    mode.SelectedIndex=2;
                    var part=draft.Parts[list.SelectedIndex];double x=part.X;view.DragPart(part,23,16);
                    Check(Math.Abs(part.X-x-23)<.01&&view.Error==null,"move");
                    Click("原位更新");Check(f.Result!=null,"submit");
                    Note("PASS section UI, lower row, modes, drag, submit");
                }
            });
            Note("COMPLETE region UI");
        }catch(System.Exception e){Note("FAIL UI "+e);}
    }
    [CommandMethod("XYDPICKSOURCE",CommandFlags.UsePickSet)]
    public static void PickSource(){
        var doc=Ap.DocumentManager.MdiActiveDocument;
        try{
            ObjectId origin=ObjectId.Null;
            Run(doc.Database,d=>{
                var owner=d.Get<BlockTableRecord>(d.Db.CurrentSpaceId);Drawing.Write(owner);
                var label=new DBText{TextString="A1",Height=4,Position=new Point3d(10,10,0)};
                var line=new Line(new Point3d(10,6,0),new Point3d(30,6,0));
                foreach(var ent in new Entity[]{label,line}){owner.AppendEntity(ent);d.Tr.AddNewlyCreatedDBObject(ent,true);}
                var ids=new[]{label.ObjectId,line.ObjectId};
                origin=Tools.ConvertSelection(d.Db,d.Tr,ids,Tools.Candidates(d.Tr,ids),"复制属性测试",Point3d.Origin,false);
                var block=d.Get<BlockReference>(origin);
                for(int i=1;i<=3;i++)XYDSignTool.FrameBuilder.Insert(owner,d.Tr,block.BlockTableRecord,new Point3d(i*50,0,0));
            });
            doc.Editor.Regen();doc.Editor.SetImpliedSelection(new[]{origin});
            var src=Tools.Source();
            Check(src.Id==origin&&src.Items.Count==1,"copy source preselection");
            Note("PASS attribute source PICKFIRST");
        }catch(System.Exception e){Note("FAIL preselection "+e);}
    }
    [CommandMethod("XYDPICKTARGETS")]
    public static void PickTargets(){
        try{
            var src=Tools.Source();Check(src!=null&&src.Items.Count==1,"prompt source");
            var set=Tools.PickTargets();
            Check(set.Value?.Count==2,"window count "+set.Value?.Count);
            var one=Tools.PickTargets();
            Check(one.Value?.Count==1,"one target");
            Note("COMPLETE prompted source, window selection and point pick");
        }catch(System.Exception e){Note("FAIL target selection "+e);}
    }
    [CommandMethod("XYDATTRTEST")]
    public static void AttributeTests(){
        var db=Ap.DocumentManager.MdiActiveDocument.Database;
        try{
            using(var tr=db.TransactionManager.StartTransaction()){
                var d=new Drawing(db,tr);
                var owner=d.Get<BlockTableRecord>(db.CurrentSpaceId);Drawing.Write(owner);
                ObjectId Add(Entity v){var id=owner.AppendEntity(v);tr.AddNewlyCreatedDBObject(v,true);return id;}
                var label=new DBText{TextString="A-01",Position=new Point3d(20,15,0),Rotation=.13,WidthFactor=.81,Height=4,Oblique=.05,ColorIndex=2};
                var multi=new MText{Location=new Point3d(40,30,0),TextHeight=3.5,Rotation=.14,Width=30,Attachment=AttachmentPoint.TopRight,
                    Contents=@"{\C1;West}\PExit"};
                var ids=new[]{Add(label),Add(multi),Add(new Line(Point3d.Origin,new Point3d(70,0,0))),
                    Add(new DBText{TextString="Unit",Height=3,Position=new Point3d(3,8,0)})};
                var items=Tools.Candidates(tr,ids);var text=items.Single(t=>t.Id==ids[0]);text.Tag="图号";
                var desc=items.Single(t=>t.Id==ids[1]);desc.Tag="说明";
                var block=Tools.ConvertSelection(db,tr,ids,new List<Tools.LabelText>{text,desc},"标题栏测试",new Point3d(7,5,0),false);
                var src=d.Get<BlockReference>(block);
                var at=Sign.Attributes(tr,src);
                var number=at["图号"];
                Check(number.Position.DistanceTo(new Point3d(20,15,0))<.001&&Math.Abs(number.WidthFactor-.81)<.001&&
                    Math.Abs(number.Rotation-.13)<.001&&number.ColorIndex==2&&Math.Abs(number.Oblique-.05)<.001,"TEXT style");
                Check(at["说明"].IsMTextAttribute,"MTEXT attribute");
                using(var mt=at["说明"].MTextAttribute){
                    Check(mt.Location.DistanceTo(new Point3d(40,30,0))<.001&&mt.Attachment==AttachmentPoint.TopRight&&
                        mt.Contents.Contains("West")&&mt.Contents.Contains("Exit")&&mt.Contents.Contains(@"\P")&&
                        Math.Abs(mt.TextHeight-3.5)<.001&&Math.Abs(mt.Rotation-.14)<.001,"MTEXT style "+mt.Location+" "+mt.Attachment+" "+mt.Rotation+" "+mt.Contents);
                }
                Note("PASS single and multiple lines, mixed geometry, custom base point");
                var def=d.Get<BlockTableRecord>(src.BlockTableRecord);
                var blocks=new List<BlockReference>{src};
                for(int i=1;i<50;i++){
                    var copy=XYDSignTool.FrameBuilder.Insert(owner,tr,def.ObjectId,new Point3d(i*100,0,0));
                    Sign.Attributes(tr,copy)["图号"].TextString="N"+i;blocks.Add(copy);
                }
                var more=Tools.Candidates(tr,def.Cast<ObjectId>());Check(more.Count==1,"unselected static text");more[0].Tag="单位";
                Tools.ConvertSelection(db,tr,new[]{blocks[1].ObjectId},more,"独立标题栏",Point3d.Origin,false);
                Check(blocks[1].BlockTableRecord!=src.BlockTableRecord&&Sign.Attributes(tr,blocks[1])["图号"].TextString=="N1"&&
                    blocks.Count(b=>Sign.Attributes(tr,b).ContainsKey("单位"))==1,"instance isolation");
                Tools.ConvertSelection(db,tr,new[]{block},more,"",Point3d.Origin,true);
                Check(blocks.All(b=>Sign.Attributes(tr,b)["单位"].TextString=="Unit")&&Sign.Attributes(tr,blocks[49])["图号"].TextString=="N49","sync preserves values");
                Note("PASS 50 references, isolate one and synchronize remaining definition");
                var from=Tools.Read(tr,block,false);
                var to=Tools.Read(tr,blocks[49].ObjectId,true);
                var prefs=Path.Combine(Dir,"prefs.xml");
                var entry=from.Items.Single(i=>i.Tag=="说明");
                Check(entry.Value.Contains("\n"),"missing explicit break");
                var xml=new Tools.Memory(prefs);
                xml.Save("source",from.Schema,new[]{new System.Xml.Linq.XElement("item",new System.Xml.Linq.XAttribute("id",entry.Key))});
                xml.Save("pair",to.Schema,new[]{new System.Xml.Linq.XElement("map",new System.Xml.Linq.XAttribute("source",entry.Key))});
                var saved=new Tools.Memory(prefs);
                Check(saved.Find("source",from.Schema)!=null&&saved.Find("pair",to.Schema)!=null&&!File.ReadAllText(prefs).Contains("West"),"saved prefs");
                var picked=from.Items.Where(i=>i.Tag=="图号").ToList();
                Check(Tools.Match(picked,to,out var map,out _),"selected fields only");
                Tools.Apply(tr,picked,to,map);
                Check(Sign.Attributes(tr,blocks[49])["图号"].TextString=="A-01"&&Sign.Attributes(tr,blocks[49])["单位"].TextString=="Unit","copy");
                entry.Value="问询处\nInformation";
                Tools.Apply(tr,from.Items,to,Enumerable.Range(0,from.Items.Count).ToArray());
                var copied=Tools.Read(tr,to.Id,true).Items.Single(i=>i.Tag=="说明");
                Check(copied.Value==entry.Value,"multi paragraph copy "+copied.Value);
                Note("PASS preference reload, no attribute values persisted, MTEXT paragraphs");
                to.Items.Add(new Tools.Item{Tag="图号",Number=2});
                Check(!Tools.Match(picked,to,out _,out _),"duplicate target");
                picked[0].Tag="工程编号";Check(!Tools.Match(picked,to,out _,out _),"manual match");
                Note("PASS matching, extra fields, repeated tags, mismatched tags, write");
                // Intentionally abort. All generated references, definitions and source changes roll back.
            }
            using(var tr=db.TransactionManager.StartTransaction()){
                Check(!((BlockTable)tr.GetObject(db.BlockTableId,OpenMode.ForRead)).Has("标题栏测试"),"rollback");
            }
            Note("COMPLETE attributes");
        }catch(System.Exception e){Note("FAIL attributes "+e);}
    }
    [CommandMethod("XYDCOACHEDIT")]
    public static void CoachTests(){
        try{
            Run(Ap.DocumentManager.MdiActiveDocument.Database,d=>{
                d.PlaceCoaches(new Sign(57),Point3d.Origin,new[]{0},40);
                var space=d.Get<BlockTableRecord>(d.Db.CurrentSpaceId);
                var row=space.Cast<ObjectId>().Select(d.Get<Entity>).OfType<BlockReference>()
                    .Last(b=>Drawing.IsCoachRow(d.Get<BlockTableRecord>(b.BlockTableRecord)));
                var copy=new BlockReference(new Point3d(0,600,0),row.BlockTableRecord);
                Drawing.Write(space);space.AppendEntity(copy);d.Tr.AddNewlyCreatedDBObject(copy,true);
                var s=d.ChooseCoach(copy,items=>1);
                var p=StudioCopy.ForEdit(d,s);
                var q=p.Parts[0];q.X+=7;q.NativeArt=null;
                var next=s.ApplyFree(p);
                Check(row.BlockTableRecord==copy.BlockTableRecord,"premature isolation");
                d.IsolateCoach(next);d.Replace(new[]{next});
                Check(row.BlockTableRecord!=copy.BlockTableRecord,"row leaked");
                var member=d.ChooseCoach(copy,items=>1);
                Check(member.CurrentPlate!=null&&d.ChooseCoach(row,items=>1).CurrentPlate==null,"member edit");
                Check(d.ChooseCoach(copy,items=>0).CurrentPlate==null,"neighbour");
                Check(d.Get<BlockReference>(member.Id).Position.DistanceTo(d.Get<BlockReference>(s.Id).Position)<.001,"coach spacing");
            });
            Note("COMPLETE copied coach row, member and neighbour");
        }catch(System.Exception e){Note("FAIL coach "+e);}
    }
    [CommandMethod("XYDFRAMEVIEWS")]
    public static void FrameViews(){
        try{
            var db=Ap.DocumentManager.MdiActiveDocument.Database;
            Run(db,d=>{
                using(var view=new PlateView{Width=740,Height=390,EdgeFit=true}){
                    foreach(int kind in new[]{13,14,62,63,30,45,46}){
                        var sign=new Sign(kind){Tint=true};
                        if(kind==13||kind==14)sign.State=2;
                        sign.DefaultDimensions();
                        if(kind==45)sign.Size[0]=1600;
                        if(kind==46)sign.Corners=new[]{15d,0,60,15};
                        var p=StudioCopy.ForEdit(d,sign);
                        view.Render(p);Check(view.Error==null,"free preview "+kind+" "+view.Error);
                        Render(view,"free"+kind);
                        RailPreview.Draw(view,sign);
                        Check(view.Error==null,"stock preview "+kind+" "+view.Error);
                        Render(view,"sample"+kind);
                    }
                }
            });
            Note("COMPLETE stock and free previews");
        }catch(System.Exception e){Note("FAIL views "+e);}
    }
    [CommandMethod("XYDFRAMETEST")]
    public static void FrameTests(){
        try{
            var db=Ap.DocumentManager.MdiActiveDocument.Database;
            Run(db,d=>{
                Check(Sign.Library.Length==64&&Sign.States.Sum(v=>v.Length)==243&&Sign.Samples().Count()==279,"catalog totals");
                foreach(var kind in new[]{1,30,45,2,62,63,13,14,31,29,46,49}){
                    var s=new Sign(kind){Tint=true,Wipe=true};
                    if(kind==13||kind==14)s.State=2;
                    if(kind==46){s.State=1;s.DefaultDimensions();}
                    if(kind==1||kind==2||kind==29||kind==46||kind==49)s.Corners=new[]{0d,10,30,50};
                    if(kind==62||kind==63)s.Inset=.26;
                    s.Size[4]=112;
                    s.Validate();
                    var block=Insert(d,s,kind*12000);
                    var read=d.Load(block.ObjectId);
                    Check(read.Size[4]==112&&read.FrameKey==s.FrameKey,"frame data "+kind);
                    Entity[] Geometry()=>d.Get<BlockTableRecord>(block.BlockTableRecord).Cast<ObjectId>().Select(d.Get<Entity>).Where(e=>e.Visible).ToArray();
                    void Validate(){
                        var geometry=Geometry();
                        if(s.RoundCorners){
                            var edge=geometry.OfType<Polyline>().First(e=>e.Closed&&e.NumberOfVertices>=7);
                            var radii=Enumerable.Range(0,edge.NumberOfVertices).Where(i=>Math.Abs(edge.GetBulgeAt(i))>.001)
                                .Select(i=>edge.GetArcSegment2dAt(i).Radius).ToList();
                            Check(radii.Count==s.CornerRadii.Count(v=>v>0)&&radii.Zip(s.CornerRadii.Where(v=>v>0),(a,b)=>Math.Abs(a-b)).Max()<.01,"radii "+kind+" "+string.Join(",",radii));
                            if(!s.Screen){
                                var ext=edge.GeometricExtents;
                                Check(Math.Abs(ext.MaxPoint.X-ext.MinPoint.X-s.Size[0])<.1&&Math.Abs(ext.MaxPoint.Y-ext.MinPoint.Y-s.Size[1])<.1,"frame size "+ext);
                                var mask=geometry.OfType<Wipeout>().First().GeometricExtents;
                                Check(Math.Abs(mask.MaxPoint.X-mask.MinPoint.X-s.Size[0])<.2&&Math.Abs(mask.MaxPoint.Y-mask.MinPoint.Y-s.Size[1])<.2,"mask "+mask);
                            }
                        }
                        if(kind==45){
                            var lines=geometry.OfType<Polyline>().Where(e=>e.NumberOfVertices==2).ToList();
                            Check(lines.Count==2&&lines.All(e=>Math.Abs(e.Length-s.Size[0])<.01&&Math.Abs(Math.Abs(e.GetPoint2dAt(0).Y)-s.Size[1]/2+9.82)<.01),"stripes");
                        }
                    }
                    Validate();Drawing.Write(block);s.Size[0]+=180;s.Size[1]+=100;s.Parameters(block,true);Validate();
                    s.Update(d.Tr,block);
                    if(kind==62){
                        var regular=new Sign(kind){Tint=true};
                        var a=StudioCopy.ForEdit(d,regular).A;
                        regular.Inset=.43;
                        var b=StudioCopy.ForEdit(d,regular).A;
                        Check(b<a,"stock margin should resize a "+a+" "+b);
                        Note("PASS stock margin updates a from "+a+" to "+b);
                    }
                    if(kind==45||kind==1){
                        var p=StudioCopy.ForEdit(d,s);
                        if(kind==45)Check(p.FrameStripes.Count==2&&!p.Parts.Any(q=>q.Type==PartType.Icon),"editable stripe");
                        var next=s.ApplyFree(p);d.Replace(new[]{next});block=d.Get<BlockReference>(next.Id);Validate();
                    }
                    Note("PASS radius, 112%, native stretch "+kind);
                }
            });
            Note("COMPLETE frames");
        }catch(System.Exception e){Note("FAIL frames "+e);}
    }
    [CommandMethod("XYDREGIONTEST")]
    public static void RegionTests(){
        var db=Ap.DocumentManager.MdiActiveDocument.Database;
        try{
            Run(db,d=>{
                var s=new Sign(1){Tint=true};
                var source=Insert(d,s);
                var model=d.Load(source.ObjectId);
                var draft=StudioCopy.ForEdit(d,model);
                var left=draft.Sections.Areas.Single(a=>a.Id==1);
                var added=draft.Parts.Where(q=>q.Zone==1).ToList();
                Check(added.Count>=3,"left identification");
                foreach(var q in added){
                    var copy=q.Copy();copy.Group=8;copy.LocalRow=1;copy.Added=true;copy.SourceSlot=0;copy.NativeArt=null;
                    if(q.IsText)copy.Value=q.Type==PartType.Chinese?"问询处":"Information";
                    draft.Parts.Add(copy);
                }
                left.Arrange=true;
                var next=model.ApplyFree(draft);
                var layout=StudioLayout.Compute(next,draft,8000,1000);
                foreach(var c in layout.Items.Where(c=>c.Part.Zone!=1))Check(c.X==c.Part.X&&c.Y==c.Part.Y,"untouched region");
                Check(layout.Items.Where(c=>c.Part.Zone==1).All(c=>c.X+c.Span/2<=left.Right+.001&&c.X-c.Span/2>=left.Left-.001),"two rows inside left");
                var top=layout.Items.First(c=>c.Part.Zone==1&&c.Part.LocalRow==0);
                Check(layout.Items.First(c=>c.Part.Zone==1&&c.Part.LocalRow==1).Y<top.Y,"second row");
                d.Replace(new[]{next});
                var read=d.Load(next.Id);
                Check(read.CurrentPlate.Parts.Count(p=>p.LocalRow==1)==added.Count,"lost second row");
                read.Size[0]=9000;
                read.ChangeState(0);Check(read.Size[0]==8000,"changed original width");
                read.ChangeState(read.Pages.Length-1);Check(read.Size[0]==9000,"forgot edited width");
                var br=d.Get<BlockReference>(next.Id);Drawing.Write(br);
                read.Parameters(br,true);read.Update(d.Tr,br);
                var stretched=StudioCopy.ForEdit(d,read);
                Check(stretched.W==9000&&stretched.Sections.Dimensions[0]==9000,"gate rebase");
                Check(stretched.Parts.Any(v=>v.Zone==1&&v.LocalRow==1&&v.X<0&&v.H>0),"resized lower row");
                StudioCopy.Resize(read,stretched,8300,1050);
                Check(stretched.W==8300&&stretched.H==1050,"live size change");
                Note("PASS gate, independent left rows and independent dimensions");
                foreach(int state in new[]{0,1,2}){
                    var screen=new Sign(2){State=state,Tint=true};screen.Size[0]=2150;screen.Size[2]=4320;screen.Size[4]=87;
                    var original=Insert(d,screen,12000*(state+1));
                    var p=StudioCopy.ForEdit(d,screen);
                    var field=p.Parts.First(q=>q.IsText&&q.Zone!=3);
                    field.Value="新出口";p.Sections.Area(field).Arrange=true;
                    var edit=screen.ApplyFree(p);d.Replace(new[]{edit});
                    var placed=d.Get<BlockReference>(edit.Id);
                    var props=placed.DynamicBlockReferencePropertyCollection.Cast<DynamicBlockReferenceProperty>().ToList();
                    var width=props.Single(v=>v.PropertyName=="屏幕横向图长");
                    width.Value=4650d;
                    var actual=d.Load(placed.ObjectId);
                    Check(Math.Abs(actual.Size[2]-4650)<.01&&Math.Abs(actual.Size[0]-2150)<.01,"screen width leaked to board");
                    var display=StudioCopy.ForEdit(d,actual);
                    Check(display.Sections.Dimensions[2]==4650&&display.Parts.Any(q=>q.Value=="新出口"),"screen recapture");
                    Check(display.W>p.W,"screen preview unchanged "+display.W+" "+p.W);
                    actual.Update(d.Tr,placed);
                    actual.ChangeState(state);Check(actual.Size[2]==4320,"screen size leaked to source");
                    actual.ChangeState(actual.Pages.Length-1);Check(actual.Size[2]==4650,"screen width not remembered");
                    Note("PASS screen state "+state+" native property");
                }
            });
            var file=Path.Combine(Dir,"edited.dwg");db.SaveAs(file,DwgVersion.Current);
            using(var reopened=new Database(false,true)){
                reopened.ReadDwgFile(file,FileOpenMode.OpenForReadAndAllShare,true,"");reopened.CloseInput(true);
                Run(reopened,d=>{
                    var signs=d.All().Select(id=>d.Load(id)).ToArray();
                    Check(signs.Length==4,"reopened references");
                    var gate=signs.Single(s=>s.Kind==1);
                    Check(gate.Size[0]==9000&&gate.Text.Contains("问询处"),"reopened gate");
                    gate.ChangeState(0);Check(gate.Size[0]==8000,"reopened source");
                    Check(signs.Where(s=>s.Screen).All(s=>s.Size[2]==4650&&s.Text.Contains("新出口")),"reopened screens");
                });
            }
            Note("COMPLETE save and reopen");
        }catch(System.Exception e){Note("FAIL regions "+e);}
    }
}
