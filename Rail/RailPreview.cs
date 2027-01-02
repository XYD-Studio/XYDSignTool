using System;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.Geometry;

namespace XYDSignTool.Rail
{
    // Native states include grip actions, several screens and rotated artwork. Evaluate
    // the actual definition in an isolated database; never add preview objects to the drawing.
    internal static class RailPreview
    {
        internal static void Draw(PlateView view,Sign model){
            view.Tint=model.Tint;view.Mask=true;
            var current=model.CurrentPlate;
            if(current?.Sections?.Changed(model.Size)==true){
                using(var db=new Database(true,true))
                using(var tr=db.TransactionManager.StartTransaction()){
                    var draft=StudioCopy.ForEdit(new Drawing(db,tr),model);
                    view.Render(draft);
                }
                return;
            }
            if(current!=null){
                var display=new Plate{Corners=model.CornerRadii,FrameStripes=current.FrameStripes,Sections=current.Sections,W=current.Sections?.Screen==true?current.W:model.Size[0],H=current.Sections?.Screen==true?current.H:model.Size[1],Color=current.Color,Double=current.Double,Columns=current.Columns,Flow=current.Flow,
                    Divider=current.Divider,DividerLength=current.DividerLength,LowerColor=current.LowerColor,Original=current.Original,Standard=current.Standard};
                var layout=StudioLayout.Compute(model,current,display.W,display.H);
                if(current.Sections?.Native!=true)layout.ApplyScale(model.Size[4]/100);
                view.ShowLayout(display,layout);return;
            }
            var s=new Sign(model.Kind,model.OldGuide,model.Previous){
                Cn=model.Cn,En=model.En,State=model.State,Size=(double[])model.Size.Clone(),Wipe=false,Tint=model.Tint,
                Corners=new double[4],Inset=model.Inset,WallColor=model.WallColor,Radius=model.Radius,Ratios=model.Ratios};
            s.Mask=s.Full;
            foreach(int i in s.Indices){s.Text[i]=model.Text[i];s.Frozen[i]=model.Frozen[i];}
            foreach(var kv in model.Routes)s.Routes[kv.Key]=kv.Value;
            using(var db=new Database(true,true))
            using(var tr=db.TransactionManager.StartTransaction()){
                var d=new Drawing(db,tr);
                var def=d.Prepare(new[]{s})[s.Key];
                var br=d.Place(s,def,Point3d.Origin,SymbolUtilityServices.GetBlockModelSpaceId(db));
                var paper=new Plate{Corners=model.CornerRadii,W=s.Size[0],H=s.Size[1],Color=0xffffff};
                var layout=new StudioLayout();
                foreach(ObjectId id in d.Get<BlockTableRecord>(br.BlockTableRecord)){
                    var e=d.Get<Entity>(id);
                    if(!e.Visible)continue;
                    Part p=null;
                    if(e is BlockReference child){
                        p=StudioCopy.ReadIcon(d,child,false);
                        if(p!=null&&child.Name.StartsWith("XYD_RAIL_INK_"))p.Type=PartType.Fixed;
                        if(p!=null&&child.Color.ColorIndex==1)foreach(var fill in p.Art)fill.Color=0xff0000;
                    }else if(e is Solid||e is Polyline){
                        if(s.Kind==45&&e is Polyline stripe&&stripe.NumberOfVertices==2){
                            if(paper.FrameStripes==null)paper.FrameStripes=new System.Collections.Generic.List<double[]>();
                            paper.FrameStripes.Add(new[]{stripe.GetPoint2dAt(0).Y,stripe.ConstantWidth});continue;
                        }
                        var ext=e.GeometricExtents;var min=ext.MinPoint;var max=ext.MaxPoint;
                        double x=(max.X-min.X)/2,y=(max.Y-min.Y)/2;
                        if(x<=0||y<=0)continue;
                        p=StudioArtwork.Polygon("",PartType.Background,new[]{-x,-y,x,-y,x,y,-x,y});
                        p.X=min.X+x;p.Y=min.Y+y;p.W=x*2;p.H=y*2;
                        p.Art[0].Fill=e is Solid;
                        p.Art[0].Color=e.Color.IsByColor?e.Color.ColorValue.ToArgb()&0xffffff:0x364959;
                        if(e is Polyline)p.Type=PartType.Fixed;
                    }
                    if(p==null)continue;
                    if(e is Polyline||e is Solid){
                        paper.W=Math.Max(paper.W,2*Math.Abs(p.X)+p.W);paper.H=Math.Max(paper.H,2*Math.Abs(p.Y)+p.H);
                        if(!s.Screen&&s.Mode!="split"&&s.Mode!="floor"&&s.Mode!="post"){
                            if(e is Solid)paper.Color=p.Art[0].Color;
                            continue;
                        }
                        if(s.Screen||s.Mode=="split"){
                            if(paper.Sections==null)paper.Sections=new SectionLayout();
                            if(e is Solid||!s.Tint){p.Color=p.Art[0].Color;paper.Sections.Backdrop.Add(p);}
                            continue;
                        }
                    }
                    layout.Items.Add(new Placed{Part=p,X=p.X,Y=p.Y,W=p.W,H=p.H,Ink=p.Art});
                }
                view.ShowLayout(paper,layout);
            }
        }
        internal static void Connect(Form form,FlowLayoutPanel rows,Sign model,Action read,Action<Action> onState){
            var settings=new Panel{Dock=DockStyle.Left,Width=574};
            var ratios=new RatioPanel(true){Dock=DockStyle.Bottom,Padding=new Padding(12,4,0,4)};
            settings.Controls.Add(rows);settings.Controls.Add(ratios);
            var pane=new Panel{Dock=DockStyle.Fill,Padding=new Padding(6,8,12,8)};
            var view=new PlateView{Dock=DockStyle.Fill,EdgeFit=true};
            var toolbar=new Panel{Dock=DockStyle.Top,Height=42};
            var label=new Label{Dock=DockStyle.Fill,TextAlign=ContentAlignment.MiddleLeft,AutoEllipsis=true,
                Text="实时预览   ·   滚轮缩放，中键平移，双击适合窗口"};
            var fit=StudioWindow.B("适合窗口",96,view.Fit);fit.Dock=DockStyle.Right;
            toolbar.Controls.Add(label);toolbar.Controls.Add(fit);
            pane.Controls.Add(view);pane.Controls.Add(toolbar);
            form.Controls.Add(settings);settings.BringToFront();
            form.Controls.Add(pane);pane.BringToFront();
            form.FormBorderStyle=FormBorderStyle.Sizable;form.MaximizeBox=true;
            form.ClientSize=new Size(1240,Math.Max(720,form.ClientSize.Height));
            form.MinimumSize=new Size(980,580);
            void Balance(){
                int available=form.ClientSize.Width;
                if(available>0&&rows.Controls.Count>0)settings.Width=Math.Min(rows.Padding.Horizontal+rows.Controls[0].Width+
                    SystemInformation.VerticalScrollBarWidth+8,(int)(available*.57));
            }
            form.Resize+=(sender,e)=>Balance();
            var timer=new Timer{Interval=250};
            bool pending=false;
            void Schedule(){
                if(pending||form.IsDisposed||form.Disposing)return;
                timer.Stop();timer.Start();
            }
            void Refresh(){
                var current=model.CurrentPlate;
                ratios.LoadValues(current?.Spec??model.Ratios,current?.Original==true,current==null||!current.Original||current.Standard);
                ratios.Visible=model.Mode!="coach";
                view.Fit();Schedule();
            }
            void Observe(Control c){
                if(c is TextBox||c is ComboBox||c is NumericUpDown||c is CheckBox)
                    StudioWindow.BindControl(c,Schedule);
                if(c is Button) c.Click+=(sender,e)=>Schedule();
                foreach(Control sub in c.Controls)Observe(sub);
            }
            void CommitRatios(){
                var current=model.CurrentPlate;
                if(current==null)model.Ratios=ratios.Value;
                else{current.Standard=current.Original&&ratios.Apply;current.Ratios=ratios.Value;}
            }
            ratios.Changed=()=>{CommitRatios();Schedule();};
            rows.ControlAdded+=(sender,e)=>Observe(e.Control);
            Observe(rows);onState(Refresh);
            timer.Tick+=(sender,e)=>{
                timer.Stop();pending=true;
                try{
                    read();Draw(view,model);
                    label.Text="实时预览   ·   "+Sign.F(Math.Round(view.Plate.W,2))+" × "+Sign.F(Math.Round(view.Plate.H,2))+
                        " mm"+(view.IconHeight()>0?"   ·   实际图标高 a = "+Sign.F(Math.Round(view.IconHeight(),2))+" mm":"")+"   ·   滚轮缩放，中键平移";
                }catch(Exception ex){view.ShowLayout(null,null,ex.GetBaseException().Message);}
                finally{pending=false;}
            };
            form.Shown+=(sender,e)=>{
                var a=Screen.FromControl(form).WorkingArea;
                if(form.Width>a.Width||form.Height>a.Height){form.MinimumSize=Size.Empty;form.Bounds=a;}
                Balance();Refresh();
            };
            form.FormClosed+=(sender,e)=>timer.Stop();
            form.Disposed+=(sender,e)=>timer.Dispose();
        }
    }
}
