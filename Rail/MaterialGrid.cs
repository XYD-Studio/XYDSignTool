using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Windows.Forms;

namespace XYDSignTool.Rail
{
    // The gallery shares the editor's preview column. Keep the same buttons alive while
    // trying different pictograms so the scroll position and keyboard focus stay put.
    internal sealed class MaterialGrid:Panel
    {
        static readonly Color Green=Color.FromArgb(8,113,116);
        static readonly Color Active=Color.FromArgb(255,210,91);
        internal sealed class Tile:Button
        {
            internal readonly Part Asset;
            readonly Placed art;
            internal bool Selected;
            bool hover;
            internal Tile(Part asset){
                Asset=asset;AccessibleName=asset.Name;Text=asset.Name;Cursor=Cursors.Hand;
                FlatStyle=FlatStyle.Flat;FlatAppearance.BorderSize=0;
                BackColor=Green;ForeColor=Color.White;UseMnemonic=false;
                art=new Placed{Part=asset,W=asset.W,H=asset.H,Ink=asset.Art};
                DoubleBuffered=true;ResizeRedraw=true;
            }
            protected override void OnMouseEnter(EventArgs e){base.OnMouseEnter(e);hover=true;Invalidate();}
            protected override void OnMouseLeave(EventArgs e){base.OnMouseLeave(e);hover=false;Invalidate();}
            protected override bool IsInputKey(Keys key){
                switch(key){
                    case Keys.Left:case Keys.Right:case Keys.Up:case Keys.Down:return true;
                    default:return base.IsInputKey(key);
                }
            }
            protected override void OnPaint(PaintEventArgs e){
                var g=e.Graphics;var area=ClientRectangle;
                int inset=Math.Max(2,DeviceDpi/48);
                g.Clear(Selected?Color.FromArgb(3,74,80):hover?Color.FromArgb(15,134,133):Green);
                int label=Font.Height+inset*2;
                int side=Math.Min(Width-6*inset,Height-label-5*inset);
                if(side>0&&art.W>0&&art.H>0){
                    g.SmoothingMode=SmoothingMode.AntiAlias;
                    float scale=(float)(side/Math.Max(art.W,art.H));
                    PlateView.PaintInk(g,art,Width*.5f,(Height-label)*.5f+inset,scale,true);
                }
                var caption=new Rectangle(inset,Height-label-inset,Width-inset*2,label);
                string name=Text;
                if(name.StartsWith("XYD-",StringComparison.OrdinalIgnoreCase)&&
                   TextRenderer.MeasureText(g,name,Font).Width>caption.Width)name=name.Substring(4);
                TextRenderer.DrawText(g,name,Font,caption,Selected?Active:ForeColor,
                    TextFormatFlags.HorizontalCenter|TextFormatFlags.VerticalCenter|TextFormatFlags.SingleLine|
                    TextFormatFlags.EndEllipsis|TextFormatFlags.NoPrefix|TextFormatFlags.NoPadding);
                if(Selected||hover||Focused&&ShowFocusCues){
                    g.SmoothingMode=SmoothingMode.None;
                    area.Inflate(-inset,-inset);
                    using(var pen=new Pen(Selected?Active:Color.White,Selected?inset:1))
                        g.DrawRectangle(pen,area);
                }
            }
        }
        readonly Panel bar=new Panel{Dock=DockStyle.Top};
        readonly Label title=new Label{Dock=DockStyle.Fill,AutoEllipsis=true,UseMnemonic=false,
            TextAlign=ContentAlignment.MiddleLeft,ForeColor=Color.FromArgb(16,78,92)};
        readonly Button fold;
        readonly Panel surface=new Panel{Dock=DockStyle.Fill,AutoScroll=true,BackColor=Green};
        readonly ToolTip tips=new ToolTip{InitialDelay=350,ReshowDelay=100};
        readonly List<Tile> tiles=new List<Tile>();
        readonly PlateView preview;
        Part current;
        bool collapsed,arranging;
        int columns;
        internal Action<Part> Pick;
        internal MaterialGrid(PlateView view){
            preview=view;Visible=false;Dock=DockStyle.Bottom;
            fold=StudioWindow.B("收起",76,()=>{collapsed=!collapsed;Arrange();});
            fold.Dock=DockStyle.Right;
            bar.Controls.Add(title);bar.Controls.Add(fold);
            Controls.Add(surface);Controls.Add(bar);
        }
        protected override void Dispose(bool disposing){
            if(disposing)tips.Dispose();
            base.Dispose(disposing);
        }
        internal void Display(Part selected,List<Part> assets){
            if(selected==null||!selected.IsArt){
                current=null;Visible=false;preview.EdgeFit=false;preview.Invalidate();return;
            }
            bool newTarget=current==null||selected.Id!=current.Id;
            var choices=assets.Where(a=>a.Type==selected.Type).ToArray();
            bool rebuild=!tiles.Select(t=>t.Asset).SequenceEqual(choices);
            current=selected;
            if(rebuild){
                surface.SuspendLayout();
                try{
                    tips.RemoveAll();
                    foreach(var old in tiles)old.Dispose();
                    tiles.Clear();
                    foreach(var asset in choices){
                        var tile=new Tile(asset){TabIndex=tiles.Count};
                        tile.Click+=(sender,e)=>Pick?.Invoke(asset);
                        tile.KeyDown+=Navigate;
                        tips.SetToolTip(tile,asset.Name);
                        tiles.Add(tile);surface.Controls.Add(tile);
                    }
                }finally{surface.ResumeLayout();}
            }
            if(newTarget||rebuild)collapsed=false;
            title.Text=selected.Label+"库   "+tiles.Count+" 项     ·     当前选中「"+selected.Name+"」     ·     点击替换";
            Tile active=null;
            foreach(var tile in tiles){
                bool match=tile.Asset.Name==selected.Name;
                if(match)active=tile;
                if(tile.Selected!=match){tile.Selected=match;tile.Invalidate();}
            }
            Visible=true;
            if(newTarget||rebuild){
                Arrange();
                surface.AutoScrollPosition=Point.Empty;
                if(active!=null)surface.ScrollControlIntoView(active);
            }
        }
        void Navigate(object sender,KeyEventArgs e){
            int i=tiles.IndexOf((Tile)sender);
            switch(e.KeyCode){
                case Keys.Up:i-=columns;break;
                case Keys.Down:i+=columns;break;
                case Keys.Left:--i;break;
                case Keys.Right:++i;break;
                default:return;
            }
            e.Handled=e.SuppressKeyPress=true;
            if(i>=0&&i<tiles.Count)tiles[i].Focus();
        }
        int Units(int n)=>Math.Max(1,(int)Math.Round(n*DeviceDpi/96d));
        internal void Arrange(){
            if(arranging||Parent==null||current==null||tiles.Count==0||Width<1)return;
            arranging=true;
            try{
                int header=Units(42);
                bar.Height=header;bar.Padding=new Padding(0,Units(4),0,Units(4));
                fold.Text=collapsed?"展开":"收起";
                preview.EdgeFit=!collapsed;preview.Invalidate();
                surface.Visible=!collapsed;
                if(collapsed){Height=header;return;}
                int available=Math.Max(Units(66),Parent.ClientSize.Height*68/100-header);
                int minimum=Math.Max(Units(64),Font.Height+Units(44));
                int width=Width;
                columns=Math.Max(1,Math.Min(tiles.Count,Math.Min(width/Units(86),Math.Max(7,width/Units(110)))));
                int rows=(tiles.Count+columns-1)/columns;
                if(rows*minimum>available){
                    width=Math.Max(1,width-SystemInformation.VerticalScrollBarWidth);
                    columns=Math.Max(1,Math.Min(columns,width/Units(86)));
                    rows=(tiles.Count+columns-1)/columns;
                }
                int h=Math.Min(Units(94),Math.Max(minimum,available/rows));
                int buttonWidth=Math.Min(Units(136),width/columns);
                int start=tiles.Count<5?0:(width-columns*buttonWidth)/2;
                Height=header+Math.Min(available,rows*h);
                var offset=surface.AutoScrollPosition;
                surface.SuspendLayout();
                try{
                    surface.AutoScrollMinSize=new Size(0,rows*h);
                    for(int i=0;i<tiles.Count;i++)
                        tiles[i].SetBounds(start+i%columns*buttonWidth+offset.X,i/columns*h+offset.Y,buttonWidth,h);
                }finally{surface.ResumeLayout();}
            }finally{arranging=false;}
        }
    }
}
