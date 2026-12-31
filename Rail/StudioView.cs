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
        internal bool Tint=true,Mask=true,OriginalInk;
        internal Action<List<Part>> Pick;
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
        internal void Render(Plate p){
            Plate=p;LayoutResult=null;Error=null;
            try{
                if(p!=null&&p.Parts.Count!=0){
                    var sign=new Sign(new RailTemplate{Plates={p}});
                    LayoutResult=StudioLayout.Compute(sign,p,p.W,p.H);
                }
            }catch(Exception e){Error=e.Message;}
            Invalidate();
        }
        internal void Fit(){drift=PointF.Empty;zoom=1;Invalidate();}
        protected override void OnMouseWheel(MouseEventArgs e){
            float f=Math.Max(.5f,Math.Min(12,zoom*(e.Delta>0?1.2f:1/1.2f)));
            drift=new PointF((e.X-Width/2)*(1-f/zoom)+drift.X*f/zoom,(e.Y-Height/2)*(1-f/zoom)+drift.Y*f/zoom);
            zoom=f;Invalidate();
        }
        protected override void OnMouseDown(MouseEventArgs e){
            Focus();start=end=e.Location;pan=e.Button==MouseButtons.Middle;Capture=true;
        }
        protected override void OnMouseMove(MouseEventArgs e){
            if(start==null)return;
            if(pan){drift.X+=e.X-end.X;drift.Y+=e.Y-end.Y;}
            end=e.Location;Invalidate();
        }
        Rectangle Window=>Rectangle.FromLTRB(Math.Min(start.Value.X,end.X),Math.Min(start.Value.Y,end.Y),Math.Max(start.Value.X,end.X),Math.Max(start.Value.Y,end.Y));
        protected override void OnMouseUp(MouseEventArgs e){
            if(!start.HasValue)return;
            var rect=Window;bool cross=start.Value.X>end.X;start=null;Capture=false;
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
            if(Plate==null||Width<80||Height<80)return;
            float scale=zoom*(float)Math.Min((Width-58)/Plate.W,(Height-90)/Plate.H);
            if(!(scale>0))return;
            float x=Width/2+drift.X,y=Height/2+drift.Y,w=(float)Plate.W*scale,h=(float)Plate.H*scale;
            string note=Sign.F(Math.Round(Plate.W,2))+" × "+Sign.F(Math.Round(Plate.H,2))+" mm";
            if(LayoutResult!=null)note+="    ·    图文 "+(LayoutResult.Factor*100).ToString("0.#")+"%";
            g.DrawString(note,Font,Brushes.SlateGray,12,12);
            if(!Mask)g.DrawLine(Pens.SteelBlue,0,y+h/3,Width,y-h/3);
            using(var paper=new SolidBrush(Tint?Color.FromArgb(Plate.Color|unchecked((int)0xff000000)):Color.White))
                if(Tint||Mask)g.FillRectangle(paper,x-w/2,y-h/2,w,h);
            g.DrawRectangle(Pens.SlateGray,x-w/2,y-h/2,w,h);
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
                        var color=Color.FromArgb(ink.Color|unchecked((int)0xff000000));
                        if(!Tint&&!(color.R>=185&&color.G<85&&color.B<80))color=Color.FromArgb(23,44,65);
                        if(ink.Fill){using(var brush=new SolidBrush(color))g.FillPath(brush,path);}
                        else using(var pen=new Pen(color,Math.Max(1,(float)(ink.Stroke*scale*c.H/p.H))))g.DrawPath(pen,path);
                    }
                }
            }
            using(var pen=new Pen(Color.Orange,2)){
                foreach(var p in Selection)if(bounds.TryGetValue(p,out var r))g.DrawRectangle(pen,r.X-2,r.Y-2,r.Width+4,r.Height+4);
                if(start.HasValue&&!pan)g.DrawRectangle(pen,Window);
            }
            if(Error!=null)g.DrawString(Error,Font,Brushes.Firebrick,10,Height-32);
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
            LeftPane.Width=220;Inspector.Width=268;LeftPane.Dock=DockStyle.Left;Inspector.Dock=DockStyle.Right;
            Bar.Dock=DockStyle.Top;Footer.Dock=DockStyle.Bottom;Bar.Height=Footer.Height=46;
            Middle.Controls.Add(View);Controls.AddRange(new Control[]{Middle,Inspector,LeftPane,Notice,Bar,Footer});
            Shown+=(s,e)=>{var a=Screen.FromControl(this).WorkingArea;if(Width>a.Width||Height>a.Height){MinimumSize=Size.Empty;Bounds=a;}};
        }
        internal static FlowLayoutPanel Stack()=>new FlowLayoutPanel{AutoScroll=true,WrapContents=false,FlowDirection=FlowDirection.TopDown};
        internal static FlowLayoutPanel Line(params Control[] items){
            var p=new FlowLayoutPanel{Height=36,Margin=Padding.Empty,WrapContents=false,AutoScroll=true};
            p.Controls.AddRange(items);return p;
        }
        internal static Label L(string text,int width=74)=>new Label{Text=text,TextAlign=ContentAlignment.MiddleLeft,Width=width,Height=26,AutoEllipsis=true};
        internal static Button B(string text,int w,Action action,bool primary=false){
            var b=new Button{Text=text,Width=w,Height=30,FlatStyle=FlatStyle.Flat,Cursor=Cursors.Hand,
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
            var line=Line(items);line.Width=items.Sum(x=>x.Width+x.Margin.Horizontal)+6;line.Height=38;parent.Controls.Add(line);
        }
        internal static void Head(Control pane,string text){
            var h=L(text,194);h.ForeColor=Blue;h.Height=30;h.Margin=new Padding(5,4,0,3);pane.Controls.Add(h);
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
