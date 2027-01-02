using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Forms;

namespace XYDSignTool.Rail
{
    internal sealed class PlateView:Control
    {
        internal Plate Plate;
        internal bool Tint=true,Mask=true,OriginalInk,EdgeFit;
        internal Action<List<Part>> Pick;
        internal Action<Part,double,double> DragPart;
        Part dragging;
        internal List<Part> Selection=new List<Part>();
        internal StudioLayout LayoutResult;
        internal string Error;
        readonly Dictionary<Part,RectangleF> bounds=new Dictionary<Part,RectangleF>();
        Point? start;
        Point end;
        float zoom=1;
        PointF drift;
        bool pan;
        internal PlateView(){
            DoubleBuffered=true;ResizeRedraw=true;Cursor=Cursors.Cross;BackColor=Color.FromArgb(236,241,246);
        }
        internal void Render(Plate p,double fineScale=1){
            Plate=p;LayoutResult=null;Error=null;
            try{
                if(p!=null&&p.Parts.Count!=0){
                    var sign=new Sign(new RailTemplate{Plates={p}});
                    LayoutResult=StudioLayout.Compute(sign,p,p.W,p.H);
                    LayoutResult.ApplyScale(fineScale);
                }
            }catch(Exception e){Error=e.Message;}
            Invalidate();
        }
        internal void ShowLayout(Plate plate,StudioLayout layout,string error=null){
            Plate=plate;LayoutResult=layout;Error=error;Invalidate();
        }
        internal double IconHeight(int? zone=null){
            var items=LayoutResult?.Items.Where(v=>!zone.HasValue||v.Part.Zone==zone.Value).ToList();
            if(items==null)return 0;
            return items.Where(v=>v.Part.Type==PartType.Icon).Select(v=>v.H).DefaultIfEmpty(0).Max();
        }
        internal void Fit(){drift=PointF.Empty;zoom=1;Invalidate();}
        internal float FitScale=>(float)Math.Min((Width-(EdgeFit?16:58))/Plate.W,(Height-(EdgeFit?16:90))/Plate.H);
        protected override void OnMouseDoubleClick(MouseEventArgs e){
            base.OnMouseDoubleClick(e);
            if(EdgeFit&&e.Button==MouseButtons.Left)Fit();
        }
        protected override void OnMouseWheel(MouseEventArgs e){
            float f=Math.Max(.5f,Math.Min(12,zoom*(e.Delta>0?1.2f:1/1.2f)));
            drift=new PointF((e.X-Width/2)*(1-f/zoom)+drift.X*f/zoom,(e.Y-Height/2)*(1-f/zoom)+drift.Y*f/zoom);
            zoom=f;Invalidate();
        }
        protected override void OnMouseDown(MouseEventArgs e){
            Focus();start=end=e.Location;pan=e.Button==MouseButtons.Middle;Capture=true;
            if(!pan&&Plate?.Sections?.Mode==Arrangement.Manual)
                dragging=bounds.Where(v=>v.Key.Type!=PartType.Background&&v.Value.Contains(e.Location))
                    .OrderBy(v=>v.Value.Width*v.Value.Height).Select(v=>v.Key).FirstOrDefault();
        }
        protected override void OnMouseMove(MouseEventArgs e){
            if(start==null)return;
            if(dragging!=null&&e.Button==MouseButtons.Left&&FitScale>0)
                DragPart?.Invoke(dragging,(e.X-end.X)/(zoom*FitScale),(end.Y-e.Y)/(zoom*FitScale));
            if(pan){drift.X+=e.X-end.X;drift.Y+=e.Y-end.Y;}
            end=e.Location;Invalidate();
        }
        Rectangle Window=>Rectangle.FromLTRB(Math.Min(start.Value.X,end.X),Math.Min(start.Value.Y,end.Y),Math.Max(start.Value.X,end.X),Math.Max(start.Value.Y,end.Y));
        protected override void OnMouseUp(MouseEventArgs e){
            if(!start.HasValue)return;
            var rect=Window;bool cross=start.Value.X>end.X;start=null;Capture=false;
            if(dragging!=null){var moved=dragging;dragging=null;Pick?.Invoke(new List<Part>{moved});Invalidate();return;}
            if(!pan){
                var items=rect.Width<4&&rect.Height<4?
                    bounds.Where(k=>k.Value.Contains(e.Location)).OrderBy(k=>k.Value.Width*k.Value.Height).Take(1):
                    bounds.Where(k=>k.Key.Type!=PartType.Background&&(cross?k.Value.IntersectsWith(rect):((RectangleF)rect).Contains(k.Value)));
                var sel=items.Select(q=>q.Key).ToList();
                if(ModifierKeys==Keys.Control)sel=Selection.Union(sel).ToList();
                Selection=sel;Pick?.Invoke(sel);
            }
            Invalidate();
        }
        protected override void OnPaint(PaintEventArgs e){
            var g=e.Graphics;g.SmoothingMode=SmoothingMode.AntiAlias;bounds.Clear();
            if(Plate==null){
                TextRenderer.DrawText(g,Error??"正在生成预览…",Font,ClientRectangle,Color.DimGray,TextFormatFlags.HorizontalCenter|TextFormatFlags.VerticalCenter|TextFormatFlags.WordBreak);
                return;
            }
            if(Width<80||Height<80)return;
            float scale=zoom*FitScale;
            if(!(scale>0))return;
            float x=Width/2+drift.X,y=Height/2+drift.Y,w=(float)Plate.W*scale,h=(float)Plate.H*scale;
            string note=Sign.F(Math.Round(Plate.W,2))+" × "+Sign.F(Math.Round(Plate.H,2))+" mm";
            if(LayoutResult!=null)note+="    ·    图文 "+(LayoutResult.Factor*100).ToString("0.#")+"%";
            if(!EdgeFit)g.DrawString(note,Font,Brushes.SlateGray,12,12);
            if(!Mask)g.DrawLine(Pens.SteelBlue,0,y+h/3,Width,y-h/3);
            using(var frame=CornerPanel.Path(new RectangleF(x-w/2,y-h/2,w,h),Plate.Corners,scale)){
            var save=g.Save();
            g.SetClip(frame,CombineMode.Intersect);
            using(var paper=new SolidBrush(Tint?Color.FromArgb(Plate.Color|unchecked((int)0xff000000)):Color.White))
                if((Tint||Mask)&&!(Plate.Sections?.Backdrop.Count>0))g.FillPath(paper,frame);
            if(Plate.Double&&LayoutResult!=null&&(!Plate.Original||Plate.Standard)){
                float offset=(float)LayoutResult.DividerOffset*scale;
                if(Tint)using(var brush=new SolidBrush(Color.FromArgb(Plate.Paper(1)|unchecked((int)0xff000000))))
                    if(Plate.Columns)g.FillRectangle(brush,x+offset,y-h/2,Math.Max(0,w/2-offset),h);
                    else g.FillRectangle(brush,x-w/2,y-offset,w,Math.Max(0,h/2+offset));
                float half=(float)Plate.RuleLength(Plate.Columns?Plate.H:Plate.W)*scale*.5f;
                if(Plate.Divider>0)using(var pen=new Pen(Tint&&Plate.RuleColor==0xffffff?Color.White:Color.Black,Math.Max(1,(float)Plate.Divider*scale))){
                    if(Plate.Columns)g.DrawLine(pen,x+offset,y-half,x+offset,y+half);
                    else g.DrawLine(pen,x-half,y-offset,x+half,y-offset);
                }
            }
            if(Plate.Sections?.Backdrop.Count>0){
                foreach(var bg in Plate.Sections.Backdrop){
                    var box=new RectangleF(x+(float)(bg.X-bg.W/2)*scale,y-(float)(bg.Y+bg.H/2)*scale,(float)bg.W*scale,(float)bg.H*scale);
                    using(var path=CornerPanel.Path(box,Plate.Corners,scale)){
                        using(var brush=new SolidBrush(Tint?Color.FromArgb(bg.Color|unchecked((int)0xff000000)):Color.White))g.FillPath(brush,path);
                        g.DrawPath(Pens.SlateGray,path);
                    }
                }
            }
            g.Restore(save);
            if(!(Plate.Sections?.Backdrop.Count>0))g.DrawPath(Pens.SlateGray,frame);
            }
            if(Plate.FrameStripes!=null)foreach(var stripe in Plate.FrameStripes){
                using(var line=new Pen(Tint?Color.FromArgb(0,60,131):Color.Black,Math.Max(1,(float)stripe[1]*scale)))
                    g.DrawLine(line,x-w/2,y-(float)stripe[0]*scale,x+w/2,y-(float)stripe[0]*scale);
            }
            var elements=LayoutResult?.Items;
            if(elements==null&&Plate.Original)
                elements=Plate.Parts.Select(p=>new Placed{Part=p,W=p.W,H=p.H,X=p.X,Y=p.Y,Ink=p.Art}).ToList();
            if(elements==null||elements.Count==0){
                TextRenderer.DrawText(g,Error??"从左侧添加箭头、图标、大数字或中英文",Font,ClientRectangle,
                    Tint?Color.White:Color.DimGray,TextFormatFlags.HorizontalCenter|TextFormatFlags.VerticalCenter|TextFormatFlags.WordBreak);
                return;
            }
            foreach(var slot in elements.OrderBy(c=>c.Part.Type==PartType.Background?0:1)){
                var p=slot.Part;
                var c=OriginalInk&&p.Art.Count>0&&p.IsText?new Placed{Part=p,W=p.W,H=p.H,X=p.X,Y=p.Y,Ink=p.Art}:slot;
                float a=(float)c.Span*scale,b=(float)c.Rise*scale;
                bounds[p]=new RectangleF(x+(float)c.X*scale-a/2,y-(float)c.Y*scale-b/2,a,b);
                if(!Tint&&p.Type==PartType.Background)continue;
                PaintInk(g,c,x,y,scale,Tint);
            }
            using(var pen=new Pen(Color.Orange,2)){
                foreach(var p in Selection)if(bounds.TryGetValue(p,out var r))g.DrawRectangle(pen,r.X-2,r.Y-2,r.Width+4,r.Height+4);
                if(start.HasValue&&!pan)g.DrawRectangle(pen,Window);
            }
            if(Error!=null)g.DrawString(Error,Font,Brushes.Firebrick,10,Height-32);
        }

        internal static void PaintInk(Graphics g,Placed c,float x,float y,float scale,bool tint){
            var p=c.Part;
            foreach(var ink in c.Ink){
                using(var path=new GraphicsPath(FillMode.Alternate)){
                    foreach(var pts in ink.Paths){
                        var q=new PointF[pts.Length/2];
                        for(int i=0;i<pts.Length;i+=2){
                            c.Point(pts[i],pts[i+1],out double u,out double v);
                            q[i/2]=new PointF(x+(float)u*scale,y-(float)v*scale);
                        }
                        if(q.Length<2)continue;
                        path.StartFigure();path.AddLines(q);if(ink.Closed||ink.Fill)path.CloseFigure();
                    }
                    var color=Color.FromArgb(c.Paint(ink.Color)|unchecked((int)0xff000000));
                    if(!tint&&!(color.R>=185&&color.G<85&&color.B<80))color=Color.FromArgb(23,44,65);
                    if(ink.Fill){using(var brush=new SolidBrush(color))g.FillPath(brush,path);}
                    else using(var pen=new Pen(color,Math.Max(1,(float)(ink.Stroke*scale*c.H/p.H))))g.DrawPath(pen,path);
                }
            }
        }
    }

    internal class StudioWindow:Form
    {
        protected static readonly Color Blue=Color.FromArgb(16,91,151);
        protected readonly FlowLayoutPanel Bar=Line(),Footer=Line(),LeftPane=Stack(),Inspector=Stack();
        protected readonly PlateView View=new PlateView{Dock=DockStyle.Fill};
        protected readonly Panel Middle=new Panel{Dock=DockStyle.Fill,Padding=new Padding(6,0,6,0)};
        protected readonly Label Notice=new Label{Dock=DockStyle.Bottom,Height=32,TextAlign=ContentAlignment.MiddleLeft,ForeColor=Color.SlateGray,AutoEllipsis=true};
        protected bool Syncing;
        internal StudioWindow(string title){
            Text=title;Font=new Font("Microsoft YaHei UI",9);StartPosition=FormStartPosition.CenterParent;
            ShowInTaskbar=MinimizeBox=false;BackColor=Color.White;ForeColor=Color.FromArgb(28,51,78);
            AutoScaleDimensions=new SizeF(96,96);AutoScaleMode=AutoScaleMode.Dpi;
            ClientSize=new Size(1110,652);MinimumSize=new Size(960,600);Padding=new Padding(10);
            LeftPane.Width=252;Inspector.Width=308;LeftPane.Dock=DockStyle.Left;Inspector.Dock=DockStyle.Right;
            Bar.Dock=DockStyle.Top;Footer.Dock=DockStyle.Bottom;Bar.Height=Footer.Height=46;
            Bar.WrapContents=Footer.WrapContents=true;
            Bar.AutoSize=Footer.AutoSize=true;
            Bar.AutoSizeMode=Footer.AutoSizeMode=AutoSizeMode.GrowAndShrink;
            Middle.Controls.Add(View);Controls.AddRange(new Control[]{Middle,Inspector,LeftPane,Notice,Bar,Footer});
            Shown+=(s,e)=>{var a=Screen.FromControl(this).WorkingArea;if(Width>a.Width||Height>a.Height){MinimumSize=Size.Empty;Bounds=a;}};
        }
        internal static FlowLayoutPanel Stack()=>new FlowLayoutPanel{AutoScroll=true,WrapContents=false,FlowDirection=FlowDirection.TopDown};
        internal static FlowLayoutPanel Line(params Control[] items){
            var p=new FlowLayoutPanel{Height=36,Margin=Padding.Empty,WrapContents=false,AutoScroll=true};
            p.Controls.AddRange(items);return p;
        }
        internal static Label L(string text,int width=74)=>new Label{
            Text=text,TextAlign=ContentAlignment.MiddleLeft,Width=width,Height=28,AutoSize=true,
            MinimumSize=new Size(width,28),MaximumSize=new Size(Math.Max(width,64),0),UseMnemonic=false};
        internal static Button B(string text,int w,Action action,bool primary=false){
            var b=new Button{Text=text,Width=w,Height=32,AutoSize=true,FlatStyle=FlatStyle.Flat,Cursor=Cursors.Hand,
                BackColor=primary?Blue:Color.FromArgb(240,246,251),ForeColor=primary?Color.White:Blue};
            b.FlatAppearance.BorderSize=0;b.Click+=(s,e)=>{
                try{action();}catch(Exception ex){MessageBox.Show(b.FindForm(),ex.Message,"铁路标识",MessageBoxButtons.OK,MessageBoxIcon.Warning);}
            };return b;
        }
        internal static ComboBox Choice(int width,params string[] items){
            var c=new ComboBox{Width=width,DropDownStyle=ComboBoxStyle.DropDownList,MaxDropDownItems=16};
            c.Items.AddRange(items);if(items.Length>0)c.SelectedIndex=0;return c;
        }
        internal static NumericUpDown N(decimal value,decimal min=0,decimal max=1000000,int w=84,int digits=1,decimal step=1)=>
            new NumericUpDown{Width=w,Minimum=min,Maximum=max,DecimalPlaces=digits,Increment=step,Value=value};
        internal static CheckBox Flag(string title,bool on=false)=>new CheckBox{Text=title,AutoSize=true,Checked=on,Margin=new Padding(5,7,3,2)};
        internal static void Row(Control parent,params Control[] items){
            var line=Line(items);line.AutoScroll=false;line.AutoSize=true;line.AutoSizeMode=AutoSizeMode.GrowAndShrink;
            line.MinimumSize=new Size(0,38);parent.Controls.Add(line);
        }
        internal static void Head(Control pane,string text){
            var h=L(text,194);h.ForeColor=Blue;h.Height=30;h.Margin=new Padding(5,4,0,3);pane.Controls.Add(h);
        }
        internal static string AskName(IWin32Window owner,string caption,string initial){
            using(var form=new Form{Text=caption,ClientSize=new Size(410,106),StartPosition=FormStartPosition.CenterParent,
                FormBorderStyle=FormBorderStyle.FixedDialog,MinimizeBox=false,MaximizeBox=false,ShowInTaskbar=false}){
                var field=new TextBox{Text=initial,Left=14,Top=14,Width=380,MaxLength=80};
                var save=new Button{Text="保存",Top=55,Width=96,Left=193,Height=34,DialogResult=DialogResult.OK};
                var cancel=new Button{Text="取消",Top=55,Width=96,Left=298,Height=34,DialogResult=DialogResult.Cancel};
                form.Controls.AddRange(new Control[]{field,save,cancel});form.AcceptButton=save;form.CancelButton=cancel;
                if(form.ShowDialog(owner)!=DialogResult.OK)return null;
                string value=field.Text.Trim();Studio.Check(value,caption);return value;
            }
        }
        internal static bool Ask(IWin32Window parent,string question)=>MessageBox.Show(parent,question,"铁路标识",MessageBoxButtons.OKCancel,MessageBoxIcon.Question)==DialogResult.OK;
        internal static ComboBox Fonts(int w){
            var c=Choice(w);c.DropDownStyle=ComboBoxStyle.DropDown;c.AutoCompleteMode=AutoCompleteMode.SuggestAppend;
            c.AutoCompleteSource=AutoCompleteSource.ListItems;
            using(var installed=new System.Drawing.Text.InstalledFontCollection())c.Items.AddRange(installed.Families.Select(f=>Sign.Family(f.Name)).Distinct().OrderBy(v=>v).ToArray());
            return c;
        }
        protected void Finish(){DialogResult=DialogResult.OK;Close();}
        protected void Cancel(){DialogResult=DialogResult.Cancel;Close();}
        internal static void BindControl(Control c,Action change){
            if(c is NumericUpDown n)n.ValueChanged+=(s,e)=>change();
            else if(c is CheckBox f)f.CheckedChanged+=(s,e)=>change();
            else if(c is ComboBox combo&&combo.DropDownStyle==ComboBoxStyle.DropDownList)combo.SelectedIndexChanged+=(s,e)=>change();
            else c.TextChanged+=(s,e)=>change();
        }
    }
}
