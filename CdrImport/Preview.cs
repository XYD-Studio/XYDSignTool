using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Windows.Forms;

namespace XYDSignTool.CdrImport
{
    internal sealed class Preview : Control
    {
        private readonly Dictionary<Item,GraphicsPath> shapes=new Dictionary<Item,GraphicsPath>();
        private float scale=1;
        private PointF offset;
        private Point? start,pan;
        private Point current;
        private Box? selection;
        private bool crossing;
        internal readonly List<Item> Selected=new List<Item>();
        internal Action Changed;
        internal int AnchorIndex=4;

        internal Preview()
        {
            DoubleBuffered=true;
            ResizeRedraw=true;
            BackColor=Color.White;
            Cursor=Cursors.Cross;
        }

        private static PointF PointOf(V v) => new PointF((float)v.X,(float)v.Y);
        private V World(Point p) => new V((p.X-offset.X)/scale,(offset.Y-p.Y)/scale);
        private PointF Pixel(V v) => new PointF(offset.X+scale*(float)v.X,offset.Y-scale*(float)v.Y);

        private void ClearShapes()
        {
            foreach (var path in shapes.Values) path.Dispose();
            shapes.Clear();
        }
        protected override void Dispose(bool disposing)
        {
            if (disposing) ClearShapes();
            base.Dispose(disposing);
        }

        internal void ShowPage(Artwork page)
        {
            ClearShapes();
            foreach (var item in page.Items)
            {
                var g=new GraphicsPath(System.Drawing.Drawing2D.FillMode.Alternate);
                foreach (var path in item.Paths)
                {
                    PointF a=PointOf(path.Start);
                    g.StartFigure();
                    foreach (var edge in path.Edges)
                    {
                        PointF b=PointOf(edge.End);
                        if (edge.Cubic) g.AddBezier(a,PointOf(edge.C1),PointOf(edge.C2),b);
                        else g.AddLine(a,b);
                        a=b;
                    }
                    if (path.Closed) g.CloseFigure();
                }
                shapes.Add(item,g);
            }
            SelectAll();
        }

        internal void SelectAll()
        {
            selection=null;
            Selected.Clear();
            Selected.AddRange(shapes.Keys);
            Fit();
            Changed?.Invoke();
        }

        internal void Fit()
        {
            if (shapes.Count!=0)
            {
                var b=Artwork.Bounds(shapes.Keys);
                scale=(float)Math.Min((Width-48)/Math.Max(b.W,.001),(Height-48)/Math.Max(b.H,.001));
                offset=new PointF(Width/2f-scale*(float)b.Anchor(4).X,Height/2f+scale*(float)b.Anchor(4).Y);
            }
            Invalidate();
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            var p=World(e.Location);
            scale=Math.Max(.00001f,Math.Min(100000,scale*(e.Delta>0 ? 1.25f : .8f)));
            offset=new PointF(e.X-scale*(float)p.X,e.Y+scale*(float)p.Y);
            Invalidate();
        }
        protected override void OnMouseDown(MouseEventArgs e)
        {
            Focus();
            if (e.Button==MouseButtons.Middle) { pan=e.Location; Cursor=Cursors.Hand; }
            if (e.Button==MouseButtons.Left) { start=e.Location; current=e.Location; }
        }
        protected override void OnMouseMove(MouseEventArgs e)
        {
            if (pan.HasValue)
            {
                offset.X+=e.X-pan.Value.X;
                offset.Y+=e.Y-pan.Value.Y;
                pan=e.Location;
            }
            current=e.Location;
            if (pan.HasValue || start.HasValue) Invalidate();
        }
        protected override void OnMouseUp(MouseEventArgs e)
        {
            if (e.Button==MouseButtons.Middle) { pan=null; Cursor=Cursors.Cross; }
            if (e.Button!=MouseButtons.Left || !start.HasValue) return;
            Point origin=start.Value;
            start=null;
            if (Math.Abs(e.X-origin.X)>2 && Math.Abs(e.Y-origin.Y)>2)
            {
                selection=new Box(World(origin),World(e.Location));
                crossing=origin.X>e.X;
                Selected.Clear();
                Selected.AddRange(shapes.Keys.Where(i=>i.Hit(selection.Value,crossing)));
                Changed?.Invoke();
            }
            Invalidate();
        }

        private void Frame(Graphics g,Box b,bool cross)
        {
            var p=Pixel(b.Anchor(0));
            float w=scale*(float)b.W,h=scale*(float)b.H;
            Color color=cross?Color.SeaGreen:Color.FromArgb(20,101,210);
            using (var line=new Pen(color,1.4f))
            using (var tint=new SolidBrush(Color.FromArgb(26,color)))
            {
                if (cross) line.DashStyle=DashStyle.Dash;
                g.FillRectangle(tint,p.X,p.Y,w,h);
                g.DrawRectangle(line,p.X,p.Y,w,h);
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g=e.Graphics;
            g.SmoothingMode=SmoothingMode.AntiAlias;
            var saved=g.Save();
            g.TranslateTransform(offset.X,offset.Y);
            g.ScaleTransform(scale,-scale);
            var chosen=new HashSet<Item>(Selected);
            foreach (var pair in shapes)
            {
                Item i=pair.Key;
                var path=pair.Value;
                bool dim=selection.HasValue && !chosen.Contains(i);
                if (!i.Fill.IsEmpty)
                    using (var brush=new SolidBrush(dim ? Color.FromArgb(i.Fill.A/5,i.Fill):i.Fill)) g.FillPath(brush,path);
                if (i.Fill.IsEmpty || !i.Stroke.IsEmpty || i.Fill.GetBrightness()>.96)
                {
                    var ink=i.Stroke.IsEmpty?Color.SlateGray:i.Stroke;
                    using (var pen=new Pen(dim?Color.FromArgb(ink.A/5,ink):ink,Math.Max((float)i.Width,.8f/scale)))
                    {
                        if(i.Dashes!=null && i.Dashes.Sum()*scale>=2)
                            pen.DashPattern=i.Dashes.Select(x=>(float)(x/pen.Width)).ToArray();
                        g.DrawPath(pen,path);
                    }
                }
            }
            g.Restore(saved);
            if (start.HasValue) Frame(g,new Box(World(start.Value),World(current)),current.X<start.Value.X);
            else if (selection.HasValue) Frame(g,selection.Value,crossing);
            if (Selected.Count!=0)
            {
                var anchor=Pixel(Artwork.Bounds(Selected).Anchor(AnchorIndex));
                g.FillEllipse(Brushes.White,anchor.X-6,anchor.Y-6,12,12);
                g.FillEllipse(Brushes.OrangeRed,anchor.X-4,anchor.Y-4,8,8);
            }
            g.DrawRectangle(Pens.LightSteelBlue,0,0,Width-1,Height-1);
        }
    }
}
