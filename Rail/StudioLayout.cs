using System;
using System.Collections.Generic;
using System.Linq;

namespace XYDSignTool.Rail
{
    // Both preview and DXF consume the same visible outlines, including the glyph bearings.
    internal sealed class Placed
    {
        internal Part Part;
        internal int Index=-1;
        internal double X,Y,W,H,Angle,Left,Bottom,Cap,WidthFactor=1;
        internal string Text;
        internal List<InkPath> Ink;
        internal double Span=>Math.Abs(Math.Cos(Angle))*W+Math.Abs(Math.Sin(Angle))*H;
        internal double Rise=>Math.Abs(Math.Cos(Angle))*H+Math.Abs(Math.Sin(Angle))*W;
        internal void Scale(double factor){W*=factor;H*=factor;Cap*=factor;}
        internal void Point(double x,double y,out double px,out double py){
            if(Index>=0){x=(x-Left)*Cap*WidthFactor-W*.5;y=(y-Bottom)*Cap-H*.5;}
            else{x*=W/Part.W;y*=H/Part.H;}
            px=X+x*Math.Cos(Angle)-y*Math.Sin(Angle);py=Y+x*Math.Sin(Angle)+y*Math.Cos(Angle);
        }
        internal static Placed Make(Sign s,Part p,double height){
            var c=new Placed{Part=p,Angle=-s.Angle(p)*Math.PI/180,H=height,X=p.X,Y=p.Y};
            if(!p.IsText){c.W=p.W*height/p.H;c.Ink=p.Art;return c;}
            int i=c.Index=s.Index(p);
            c.Text=s.Text[i];List<double[]> loops;
            try{loops=Native.Rings(s.Face(i),c.Text,0);}
            catch(Exception e){throw new ArgumentException(p.Label+"「"+c.Text+"」 "+s.Face(i)+"  "+e.Message);}
            c.Ink=new List<InkPath>{new InkPath{Color=p.Color,Paths=loops}};
            double l=double.MaxValue,b=l,r=-l,t=-l;
            foreach(var pts in loops)for(int j=0;j<pts.Length;j+=2){
                l=Math.Min(l,pts[j]);b=Math.Min(b,pts[j+1]);r=Math.Max(r,pts[j]);t=Math.Max(t,pts[j+1]);
            }
            c.Bottom=b;c.Left=l;c.Cap=height/(t-b);c.W=(r-l)*c.Cap;
            if(p.W>0&&p.H>0&&p.Value==c.Text&&(p.Font==""||p.Font==s.Face(i))){
                c.WidthFactor=p.W*height/p.H/c.W;c.W*=c.WidthFactor;
            }
            return c;
        }
    }

    internal sealed class StudioLayout
    {
        internal readonly List<Placed> Items=new List<Placed>();
        internal double Factor=1;
        internal static StudioLayout Compute(Sign s,Plate p,double width,double height){
            var result=new StudioLayout();
            if(p.Original)result.Original(s,p,width,height);else result.Rows(s,p,width,height);
            return result;
        }
        void Rows(Sign s,Plate p,double width,double height){
            var layers=new List<List<Placed>>();double total=0;
            for(int k=0;k<(p.Double?2:1);k++){
                double a=k==0?p.A:p.A*p.Ratio;
                var cells=new List<Placed>();layers.Add(cells);
                double x=0;int last=-1;
                bool right=k==0?p.Right:p.LowerRight;
                var list=p.Parts.Where(q=>q.Row==k&&s.Visible(q)).ToList();
                for(int j=0;j<list.Count;j++){
                    var q=list[j];
                    if(j>0)x+=a*(last==q.Group?p.Gap:p.Space);
                    last=q.Group;
                    if(q.Type==PartType.Chinese&&j+1<list.Count&&list[j+1].Group==q.Group&&list[j+1].Type==PartType.English){
                        var cn=Placed.Make(s,q,a*.50);var en=Placed.Make(s,list[++j],a*.24);
                        double w=Math.Max(cn.W,en.W);
                        cn.Y=.15*a;en.Y=-.28*a;
                        foreach(var v in new[]{cn,en}){v.X=x+(right?w-v.W*.5:v.W*.5);cells.Add(v);}
                        x+=w;
                    }else{
                        double h=q.Type==PartType.Number?.9:q.Type==PartType.Chinese?.5:q.Type==PartType.English?.24:1;
                        var v=Placed.Make(s,q,a*h);v.X=x+v.Span*.5;v.Y=0;x+=v.Span;cells.Add(v);
                    }
                }
                double rowHeight=cells.Aggregate(a,(max,c)=>Math.Max(max,c.Rise));
                Factor=Math.Min(Factor,width/Math.Max(.001,x+2*p.Margin*a));
                foreach(var c in cells){c.X+=right?-x-p.Margin*a:p.Margin*a;c.Y-=total+rowHeight*.5;}
                total+=rowHeight+(k==0&&p.Double?p.A*p.RowGap:0);
            }
            Factor=Math.Min(Factor,height/(total+2*p.Margin*p.A));
            for(int k=0;k<layers.Count;k++){
                foreach(var c in layers[k]){
                    c.X=c.X*Factor+((k==0?p.Right:p.LowerRight)?1:-1)*width*.5;
                    c.Y=(total*.5+c.Y)*Factor;c.Scale(Factor);Items.Add(c);
                }
            }
            if(Items.Count==0)throw new ArgumentException("请为当前层添加指引内容。");
        }

        // Independently reflow horizontal bands. Bilingual lines in the same column share
        // their left edge. A locked component splits the band into two available spans.
        void Original(Sign s,Plate p,double width,double height){
            var cells=p.Parts.Where(s.Visible).Select(q=>Placed.Make(s,q,q.H)).ToList();
            Items.AddRange(cells);
            foreach(var band in cells.Where(c=>c.Part.Type!=PartType.Background&&c.Part.Type!=PartType.Fixed)
                .GroupBy(c=>new{c.Part.Zone,c.Part.Row})){
                var ordered=band.OrderBy(c=>c.Part.X-c.Part.W/2).ToList();
                var others=cells.Where(c=>c.Part.Zone!=band.Key.Zone&&c.Part.Type!=PartType.Background).ToList();
                double min=ordered.Min(c=>c.Part.X-c.Part.W/2),max=ordered.Max(c=>c.Part.X+c.Part.W/2);
                double left=others.Where(o=>o.Part.X+o.Part.W/2<=min).Select(o=>(o.Part.X+o.Part.W/2+min)/2).DefaultIfEmpty(-p.W/2).Max();
                double right=others.Where(o=>o.Part.X-o.Part.W/2>=max).Select(o=>(o.Part.X-o.Part.W/2+max)/2).DefaultIfEmpty(p.W/2).Min();
                if(band.Key.Zone==1&&min>=-p.W/2&&max<=0)right=0;
                if(band.Key.Zone==2&&min>=0)left=0;
                var run=new List<Placed>();
                foreach(var c in ordered){
                    if(!c.Part.Locked){run.Add(c);continue;}
                    Flow(run,left,c.X-c.Part.W/2);run.Clear();left=c.X+c.Part.W/2;
                    if(c.Span>c.Part.W)c.Scale(c.Part.W/c.Span);
                }
                Flow(run,left,right);
            }
            double f=Math.Min(width/p.W,height/p.H);
            foreach(var c in cells){
                c.X*=f;c.Y*=f;c.Scale(f);
                if(c.Part.Type==PartType.Background){c.X*=width/p.W/f;c.Y*=height/p.H/f;c.W*=width/p.W/f;c.H*=height/p.H/f;}
            }
        }
        void Flow(List<Placed> run,double left,double right){
            if(run.Count==0)return;
            if(run.All(c=>Math.Abs(c.Span-c.Part.W)<.01))return;
            var columns=new List<List<Placed>>();
            foreach(var c in run){
                var col=columns.LastOrDefault();
                if(col==null||c.Part.X-c.Part.W/2>=col.Max(v=>v.Part.X+v.Part.W/2)-.01)
                    columns.Add(col=new List<Placed>());
                col.Add(c);
            }
            double start=columns.First().Min(c=>c.Part.X-c.Part.W/2),x=0,prev=start;
            foreach(var col in columns){
                double l=col.Min(c=>c.Part.X-c.Part.W*.5);
                x+=Math.Max(0,l-prev);
                foreach(var c in col)c.X=x+c.Span/2+(c.Part.X-c.Part.W*.5-l);
                x=col.Max(c=>c.X+c.Span/2);prev=col.Max(c=>c.Part.X+c.Part.W*.5);
            }
            if(right<=left||x<=0)throw new ArgumentException("分区内锁定组件之间没有排版空间。");
            double f=Math.Min(1,(right-left)/x);Factor=Math.Min(Factor,f);
            double begin=Math.Max(left,Math.Min(right-x*f,(start+prev-x*f)*.5));
            double center=(run.Min(c=>c.Y-c.H/2)+run.Max(c=>c.Y+c.H/2))/2;
            foreach(var c in run){c.X=begin+c.X*f;c.Y=center+(c.Y-center)*f;c.Scale(f);}
        }
    }
}
