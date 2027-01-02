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
        internal double ArrowBox,ColumnAdvance;
        internal string Text;
        internal bool Composed;
        internal int? Foreground;
        internal int Paint(int rgb)=>Foreground??rgb;
        internal List<InkPath> Ink;
        internal double Span=>ArrowBox>0?ArrowBox:Math.Abs(Math.Cos(Angle))*W+Math.Abs(Math.Sin(Angle))*H;
        internal double Rise=>ArrowBox>0?ArrowBox:Math.Abs(Math.Cos(Angle))*H+Math.Abs(Math.Sin(Angle))*W;
        internal void Scale(double factor){W*=factor;H*=factor;Cap*=factor;ArrowBox*=factor;ColumnAdvance*=factor;}
        internal void Point(double x,double y,out double px,out double py){
            if(Index>=0){x=(x-Left)*Cap*WidthFactor-W*.5;y=(y-Bottom)*Cap-H*.5;}
            else{x*=W/Part.W;y*=H/Part.H;}
            // Reflect around the component centre in panel axes, even after rotation.
            double dx=x*Math.Cos(Angle)-y*Math.Sin(Angle),dy=x*Math.Sin(Angle)+y*Math.Cos(Angle);
            px=X+(Part.MirrorX&&Part.IsArt?-dx:dx);py=Y+(Part.MirrorY&&Part.IsArt?-dy:dy);
        }
        // Keep the full source in one editable attribute. The visible column is made
        // of upright glyphs with a common scale, including narrow punctuation.
        internal static Placed Upright(Sign s,Part p,double cell){
            int index=s.Index(p);
            string text=s.Text[index],face=s.Face(index);
            var chars=System.Globalization.StringInfo.GetTextElementEnumerator(text);
            var glyphs=new List<List<double[]>>();
            double extent=0;
            while(chars.MoveNext()){
                var value=chars.GetTextElement();
                if(string.IsNullOrWhiteSpace(value)){glyphs.Add(null);continue;}
                var rings=Native.Rings(face,value);
                double l=double.MaxValue,r=-l,b=l,t=-l;
                foreach(var path in rings)for(int i=0;i<path.Length;i+=2){
                    l=Math.Min(l,path[i]);r=Math.Max(r,path[i]);
                    b=Math.Min(b,path[i+1]);t=Math.Max(t,path[i+1]);
                }
                extent=Math.Max(extent,Math.Max(r-l,t-b));
                foreach(var path in rings)for(int i=0;i<path.Length;i+=2){
                    path[i]-=(l+r)*.5;path[i+1]-=(b+t)*.5;
                }
                glyphs.Add(rings);
            }
            if(extent<=0)throw new ArgumentException("竖排中文缺少可显示的文字。");
            double step=cell*1.1,height=cell+(glyphs.Count-1)*step,k=cell/extent;
            var ink=new InkPath{Color=p.Color};
            double low=double.MaxValue,high=double.MinValue;
            for(int j=0;j<glyphs.Count;j++){
                if(glyphs[j]==null)continue;
                double y=step*((glyphs.Count-1)*.5-j);
                foreach(var path in glyphs[j]){
                    for(int i=0;i<path.Length;i+=2){
                        path[i]*=k;path[i+1]=path[i+1]*k+y;
                        low=Math.Min(low,path[i+1]);high=Math.Max(high,path[i+1]);
                    }
                    ink.Paths.Add(path);
                }
            }
            // Align the visible edges (口 is shorter than its cell), but reserve
            // the full column so changing alignment cannot move the next item.
            return new Placed{Part=p,Index=index,Text=text,Composed=true,Ink=new List<InkPath>{ink},
                Cap=1,W=cell,H=high-low,ColumnAdvance=height,Left=-cell*.5,Bottom=low};
        }
        internal static Placed Make(Sign s,Part p,double height,Proportions spec=null){
            var c=new Placed{Part=p,Angle=-s.Angle(p)*Math.PI/180,H=height,X=p.X,Y=p.Y};
            if(!p.IsText){c.W=p.W*height/p.H;c.Ink=p.Art;return c;}
            int i=c.Index=s.Index(p);
            c.Text=s.Text[i];List<double[]> loops;
            if(spec==null&&p.InkText==c.Text&&p.InkFont==s.Face(i)&&p.Art.Count>0){
                var all=p.Art.SelectMany(a=>a.Paths).ToList();
                var xs=all.SelectMany(path=>path.Where((v,j)=>j%2==0)).ToArray();
                var ys=all.SelectMany(path=>path.Where((v,j)=>j%2==1)).ToArray();
                c.Composed=true;c.Ink=p.Art;c.Left=xs.Min();c.Bottom=ys.Min();c.Cap=height/(ys.Max()-c.Bottom);
                c.W=(xs.Max()-c.Left)*c.Cap;return c;
            }
            try{loops=Native.Rings(s.Face(i),c.Text,0);}
            catch(Exception e){throw new ArgumentException(p.Label+"「"+c.Text+"」 "+s.Face(i)+"  "+e.Message);}
            if(spec!=null&&p.Type==PartType.Number&&Proportions.Tail(c.Text)){
                int split=c.Text.Length-1;
                loops=Native.Rings(s.Face(i),c.Text.Substring(0,split));
                var tail=Native.Rings(s.Face(i),c.Text.Substring(split));
                var bodyY=loops.SelectMany(ring=>ring.Where((v,k)=>k%2==1));
                var tailY=tail.SelectMany(ring=>ring.Where((v,k)=>k%2==1));
                double y=bodyY.Min(),high=bodyY.Max()-y,baseY=tailY.Min(),factor=spec.Suffix*high/(tailY.Max()-baseY);
                double x=loops.Max(ring=>ring.Where((v,k)=>k%2==0).Max())+.08*high;
                double first=tail.Min(ring=>ring.Where((v,k)=>k%2==0).Min());
                foreach(var path in tail)for(int j=0;j<path.Length;j+=2){
                    path[j]=x+(path[j]-first)*factor;path[j+1]=y+(path[j+1]-baseY)*factor;
                }
                loops.AddRange(tail);c.Composed=true;
            }
            c.Ink=new List<InkPath>{new InkPath{Color=p.Color,Paths=loops}};
            double l=double.MaxValue,b=l,r=-l,t=-l;
            foreach(var pts in loops)for(int j=0;j<pts.Length;j+=2){
                l=Math.Min(l,pts[j]);b=Math.Min(b,pts[j+1]);r=Math.Max(r,pts[j]);t=Math.Max(t,pts[j+1]);
            }
            if(spec!=null&&p.Type==PartType.English){
                var cap=Native.Rings(s.Face(i),"A").SelectMany(path=>path.Where((v,k)=>k%2==1)).ToArray();
                b=cap.Min();t=cap.Max();
            }
            c.Bottom=b;c.Left=l;c.Cap=height/(t-b);c.W=(r-l)*c.Cap;
            if(spec==null&&p.W>0&&p.H>0&&p.Value==c.Text&&(p.Font==""||p.Font==s.Face(i))){
                c.WidthFactor=p.W*height/p.H/c.W;c.W*=c.WidthFactor;
            }
            return c;
        }
    }

    internal sealed class StudioLayout
    {
        internal readonly List<Placed> Items=new List<Placed>();
        internal double Factor=1;
        internal void ApplyScale(double scale){
            if(scale==1)return;
            foreach(var v in Items){v.Scale(scale);v.X*=scale;v.Y*=scale;}
            Factor*=scale;
        }
        internal static StudioLayout Compute(Sign s,Plate p,double width,double height){
            var result=new StudioLayout();
            if(p.Sections!=null)result.Regions(s,p);
            else if(p.Original&&!p.Standard)result.Original(s,p,width,height);
            else result.Rows(s,p.Original?StudioCopy.StandardView(p):p,width,height);
            if(!p.Original||p.Standard)
                foreach(var item in result.Items)
                    if(p.Paper(item.Part.Row)==0xffffff)item.Foreground=0;
            return result;
        }
        void Regions(Sign s,Plate p){
            var data=p.Sections;
            foreach(var q in p.Parts.Where(q=>q.Type==PartType.Background))Items.Add(Placed.Make(s,q,q.H));
            foreach(var area in data.Areas){
                var members=p.Parts.Where(q=>q.Zone==area.Id&&q.Type!=PartType.Background&&s.Visible(q)).ToList();
                if(members.Count==0)continue;
                bool reflow=area.Arrange||data.Mode==Arrangement.Whole&&!data.Positioned||
                    members.Any(q=>q.Added||q.H<=0||q.IsText&&q.Value!=s.Text[s.Index(q)]);
                if(!reflow||data.Mode==Arrangement.Manual){
                    foreach(var q in members)Items.Add(Placed.Make(s,q,q.H>0?q.H:area.IconHeight,q.Type==PartType.Number&&Proportions.Tail(q.Value)&&q.InkText!=q.Value?p.Spec:null));
                    continue;
                }
                double left=area.Left,right=area.Right;
                double h=area.Top-area.Bottom;
                if(data.Mode==Arrangement.Whole&&!data.Screen&&data.Areas.Count==3&&data.Areas.Any(a=>a.Id==0)){
                    double third=p.W/3;
                    left=area.Id==1?-p.W/2:area.Id==2?third/2:-third/2;
                    right=left+third;
                }
                if(right<=left||h<=0)throw new ArgumentException(area.Name+"无可用空间，请调整尺寸或切换整版自动协调。");
                double margin=area.Padding??p.Margin;
                bool centred=p.Center||area.Id==0||data.Screen;
                double desired=area.IconHeight;
                if(area.Padding.HasValue&&centred)desired=(p.Vertical?right-left:h)/(1+2*margin);
                var local=new Plate{A=Math.Max(1,desired),Flow=p.Flow,Margin=margin,Center=centred,
                    Double=members.Any(q=>q.LocalRow==1)&&members.Any(q=>q.LocalRow==0),Gap=p.Gap,Space=p.Space,Ratio=1,
                    RowGap=p.RowGap,Ratios=p.Ratios,Parts=members};
                bool onlyLower=members.All(q=>q.LocalRow==1);
                var sub=new StudioLayout();
                sub.Rows(s,local,right-left,h,!onlyLower);
                if(sub.Items.Any(v=>v.H<.01))throw new ArgumentException(area.Name+"空间不足，请调整尺寸或减少内容。");
                Factor=Math.Min(Factor,sub.Factor);
                foreach(var v in sub.Items){
                    v.X+=(left+right)/2;v.Y+=(area.Bottom+area.Top)/2;
                    if(v.Part.IsText&&area.Id>=3&&area.Id<=5&&data.Screen)v.Foreground=0xff0000;
                    Items.Add(v);
                }
            }
            if(Items.Count==0)throw new ArgumentException("请添加指引内容。");
        }
        sealed class Run
        {
            internal double Width;
            internal int Anchor;
            internal List<Placed> Items=new List<Placed>();
        }
        // X is the distance along a run, Y the offset across it. Map these centres
        // onto the drawing only after both sections have agreed on a single scale.
        Run MakeRun(Sign s,Plate p,List<Part> list,double a){
            bool right=p.RightOf(list[0]),vertical=p.Vertical;
            var spec=p.Spec;
            var run=new Run{Anchor=p.Center||list[0].Anchor==3?3:right?2:1};
            Placed Make(Part q){
                if(q.Type==PartType.Chinese&&p.VerticalText)return Placed.Upright(s,q,a*spec.Chinese);
                double h=q.Type==PartType.Number?spec.Number:q.Type==PartType.Chinese?spec.Chinese:q.Type==PartType.English?spec.English:1;
                var v=Placed.Make(s,q,a*h,spec);
                if(q.IsText)v.Angle=q.Type==PartType.English&&p.VerticalText?-Math.PI/2:0;
                if(q.Type==PartType.Arrow){v.Scale(.80*a/Math.Max(v.W,v.H));v.ArrowBox=a;}
                return v;
            }
            void Push(Placed v,double along,double across){
                v.X=run.Width+along;v.Y=across;run.Items.Add(v);
            }
            for(int j=0;j<list.Count;j++){
                var q=list[j];if(j>0)run.Width+=p.Gap*a;
                var first=Make(q);
                if(q.Type==PartType.Chinese&&j+1<list.Count&&list[j+1].Type==PartType.English){
                    var en=Make(list[++j]);
                    var alignment=p.Alignment(q,right);
                    double direction=alignment==PairAlignment.Start?-1:alignment==PairAlignment.End?1:0;
                    double length=p.VerticalText?Math.Max(first.ColumnAdvance,en.Rise):Math.Max(first.W,en.W);
                    double Offset(double size)=>direction*(length-size)*.5;
                    if(!vertical){
                        // The run is reversed below for right-anchored groups. The
                        // chosen left or right edge must stay in the plate's axes.
                        double X(double w)=>length*.5+(right?-1:1)*Offset(w);
                        Push(first,X(first.W),(spec.Pair-spec.Chinese)*a*.5);
                        Push(en,X(en.W),(spec.English-spec.Pair)*a*.5);
                        run.Width+=length;
                    }else if(!p.VerticalText){
                        Push(first,first.H*.5,Offset(first.W));
                        Push(en,a*spec.Pair-en.H*.5,Offset(en.W));
                        run.Width+=a*spec.Pair;
                    }else{
                        int cnSide=p.Flow==PlateFlow.ChineseLeft?-1:1;
                        Push(first,length*.5+Offset(first.Rise),cnSide*(spec.Pair*a-first.Span)*.5);
                        Push(en,length*.5+Offset(en.Rise),-cnSide*(spec.Pair*a-en.Span)*.5);
                        run.Width+=length;
                    }
                }else{
                    double advance=vertical?Math.Max(first.Rise,first.ColumnAdvance):first.Span;
                    Push(first,advance*.5,0);run.Width+=advance;
                }
            }
            if(right&&!vertical)foreach(var v in run.Items)v.X=run.Width-v.X;
            return run;
        }
        void Rows(Sign s,Plate p,double width,double height,bool section=false){
            p.Spec.Check();
            bool vertical=p.Vertical;
            // A divider across the reading direction gives each section its own interval.
            bool across=p.Double&&p.Columns!=vertical;
            int rows=p.Double?2:1;
            double length=vertical?height:width,breadth=vertical?width:height;
            double line=p.Double?p.Divider:0;
            if(line>=(p.Columns?width:height))throw new ArgumentException("分隔线过宽。");
            double interval=across?(length-line)*.5:length;
            double separation=p.Double?p.A*p.RowGap:0;
            var bands=new List<List<Run>>();
            var sizes=new double[rows];
            for(int k=0;k<rows;k++){
                double a=p.A*(k==0?1:p.Ratio);
                var runs=new List<Run>();bands.Add(runs);
                sizes[k]=a;
                foreach(var group in p.Parts.Where(q=>(section?q.LocalRow:q.Row)==k&&s.Visible(q)&&q.Type!=PartType.Background).GroupBy(q=>q.Group)){
                    var run=MakeRun(s,p,group.ToList(),a);
                    runs.Add(run);
                    sizes[k]=Math.Max(sizes[k],run.Items.Max(v=>2*Math.Abs(v.Y)+(vertical?v.Span:v.Rise)));
                }
                if(runs.Count==0)continue;
                double gap=p.Space*a;
                double need=runs.Sum(v=>v.Width)+(runs.Count-1)*gap;
                if(!p.Center&&runs.Any(r=>r.Anchor==3)){
                    double Side(int n)=>runs.Where(r=>r.Anchor==n).Sum(r=>r.Width+gap);
                    need=2*Math.Max(Side(1),Side(2))+Side(3)-gap;
                }
                double padding=across?p.Margin*a+separation*.5:2*p.Margin*a;
                Factor=Math.Min(Factor,interval/Math.Max(.001,need+padding));
            }
            double total=across?sizes.Max():sizes.Sum()+separation;
            Factor=Math.Min(Factor,(breadth-(across?0:line))/(total+2*p.Margin*p.A));
            double perpendicular=across?0:(total*Factor+line)*.5;
            for(int k=0;k<rows;k++){
                var runs=bands[k];double a=p.A*(k==0?1:p.Ratio);
                double gap=p.Space*a;
                double left=-length*.5/Factor+p.Margin*a,right=-left;
                if(across){
                    if(k==0)right=-line*.5/Factor-separation*.5;
                    else left=line*.5/Factor+separation*.5;
                }
                double center=(left+right-(runs.Where(r=>r.Anchor==3).Sum(r=>r.Width+gap)-gap))*.5;
                if(!across)perpendicular-=sizes[k]*Factor*.5;
                foreach(var run in runs){
                    double start;
                    if(run.Anchor==1){start=left;left+=run.Width+gap;}
                    else if(run.Anchor==2){start=right-run.Width;right=start-gap;}
                    else{start=center;center+=run.Width+gap;}
                    foreach(var v in run.Items){
                        double along=(start+v.X)*Factor,cross=v.Y*Factor;
                        v.X=vertical?cross-perpendicular:along;
                        v.Y=vertical?-along:perpendicular+cross;
                        v.Scale(Factor);Items.Add(v);
                    }
                }
                if(!across&&k==0&&p.Double){
                    perpendicular-=(sizes[k]+separation)*Factor*.5+line*.5;
                    DividerOffset=vertical?-perpendicular:perpendicular;
                    perpendicular-=separation*Factor*.5+line*.5;
                }
            }
            if(Items.Count==0)throw new ArgumentException("请为当前分区添加指引内容。");
        }
        internal double DividerOffset;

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
