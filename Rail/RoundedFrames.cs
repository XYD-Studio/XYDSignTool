using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;

namespace XYDSignTool.Rail
{
    internal sealed partial class StudioDxf
    {
        // Remap the original selection sets, including side-specific moves on multi-panel signs.
        // A corner has two tangent vertices, both driven by the former rectangular vertex.
        sealed class FacePiece
        {
            internal string Handle;
            internal int[] Source;
        }
        static double Number(string s)=>double.Parse(s,CultureInfo.InvariantCulture);
        // A few outline-only CDR pages have no native border. When the user
        // enables rounding there, add a perimeter only to those visibility sets.
        void BorderlessPages(){
            if(!sign.PlateSizes)return;
            var edges=new HashSet<string>(records.Where(q=>q.Type=="LWPOLYLINE"&&q.Get(330)==owner&&q.Get(90)=="4").Select(q=>q.Handle));
            string id=null;int page=0;
            vis.Body=Regex.Replace(vis.Body,@"(?m)^ 94\n(\d+)\n((?:332\n[^\n]+\n)*)",match=>{
                int state=page++;
                if(new Record("",match.Groups[2].Value).Many(332).Any(edges.Contains))return match.Value;
                if(id==null){
                    var size=sign.InitialSize();double w=size[0]/2,h=size[1]/2;
                    id=Entity("LWPOLYLINE",T(62,0)+T(100,"AcDbPolyline")+T(90,4)+T(70,1)+
                        XY(-w,-h)+XY(w,-h)+XY(w,h)+XY(-w,h),state!=0,false);
                    records.Insert(records.FindIndex(r=>r.Type=="ENDBLK"&&r.Get(330)==owner),extra.Last());
                    Stretch(id,false);
                }
                return T(94,int.Parse(match.Groups[1].Value)+1)+match.Groups[2].Value+T(332,id);
            });
            if(id!=null)vis.Body=Regex.Replace(vis.Body,@"(?m)^ 93\n(\d+)\n((?:331\n[^\n]+\n)+)",
                m=>T(93,int.Parse(m.Groups[1].Value)+1)+m.Groups[2].Value+T(331,id));
        }
        void RoundFrames(){
            BorderlessPages();
            var pieces=new Dictionary<string,List<FacePiece>>();
            var elements=records.Where(r=>r.Get(330)==owner&&(r.Type=="LWPOLYLINE"||r.Type=="SOLID"||r.Type=="WIPEOUT")).ToList();
            var frames=elements.Where(e=>e.Type=="LWPOLYLINE"&&e.Get(90)=="4"&&e.Get(70)=="1").ToArray();
            var radii=sign.CornerRadii;
            foreach(var edge in frames){
                var x=edge.Many(10).Select(Number).ToArray();var y=edge.Many(20).Select(Number).ToArray();
                if(x.Length!=4||x[0]>=x[1]||y[0]>=y[3]||x[0]!=x[3]||x[1]!=x[2]||y[0]!=y[1]||y[2]!=y[3])continue;
                double l=x[0],b=y[0],r=x[2],t=y[2];
                if(sign.Mode=="post"&&t<0)continue;
                var paths=new List<int>();string outline="";
                const double bulge=.414213562373095;
                var clip=new List<Tuple<double,double,int>>();
                for(int i=0;i<4;i++){
                    double radius=radii[i];
                    double cx=x[i]+(i==0||i==3?radius:-radius),cy=y[i]+(i<2?radius:-radius);
                    int steps=radius==0?0:12;
                    for(int j=0;j<=steps;j++){
                        double a=(i+2+j/12.0)*Math.PI*.5;
                        double px=cx+radius*Math.Cos(a),py=cy+radius*Math.Sin(a);
                        clip.Add(Tuple.Create((px-l)/(r-l)-.5,.5-(py-b)/(r-l),i));
                        if(j!=0&&j!=steps)continue;
                        outline+=XY(px,py)+(j==0&&steps>0?T(42,bulge):"");paths.Add(i);
                    }
                }
                void Shape(Record item,int start,string geometry,int[] map){
                    item.Body=item.Body.Substring(0,item.Offset(start))+geometry+item.Body.Substring(item.Offset(1001));
                    pieces[item.Handle]=new List<FacePiece>{new FacePiece{Handle=item.Handle,Source=map}};
                }
                Shape(edge,90,T(90,paths.Count)+T(70,1)+outline,paths.ToArray());
                foreach(var wipe in elements.Where(e=>e.Type=="WIPEOUT"&&Math.Abs(e.Val(10)-l)<.001&&Math.Abs(e.Val(20)-b)<.001&&
                    Math.Abs(e.Val(11)-(r-l))<.001&&!pieces.ContainsKey(e.Handle))){
                    var points=clip.Concat(clip.Take(1)).ToArray();
                    Shape(wipe,91,T(91,points.Length)+string.Concat(points.Select(v=>T(14,v.Item1)+T(24,v.Item2))),clip.Select(v=>v.Item3).ToArray());
                }
                foreach(var bg in elements.Where(e=>e.Type=="SOLID"&&!pieces.ContainsKey(e.Handle)&&
                    Math.Abs(e.Val(10)-l)<.001&&Math.Abs(e.Val(20)-b)<.001&&Math.Abs(e.Val(13)-r)<.001&&Math.Abs(e.Val(23)-t)<.001)){
                    string Rect(double x1,double y1,double x2,double y2)=>XY(x1,y1)+T(30,0)+T(11,x2)+T(21,y1)+T(31,0)+
                        T(12,x1)+T(22,y2)+T(32,0)+T(13,x2)+T(23,y2)+T(33,0);
                    double low=Math.Max(radii[0],radii[1]),high=Math.Max(radii[2],radii[3]);
                    Shape(bg,10,Rect(l,b+low,r,t-high),new[]{0,1,2,3});
                    string color=bg.Get(420)!=""?T(420,bg.Get(420)):T(62,0);
                    int position=records.IndexOf(bg)+1;
                    void Add(string type,string body,params int[] map){
                        string id=Entity(type,color+body,bg.Get(60)=="1",false);
                        records.Insert(position++,extra.Last());
                        pieces[bg.Handle].Add(new FacePiece{Handle=id,Source=map});
                    }
                    void Fill(double x1,double y1,double x2,double y2,int left,int right){
                        if(x2<=x1||y2<=y1)return;
                        Add("SOLID",T(100,"AcDbTrace")+Rect(x1,y1,x2,y2),left,right,left,right);
                    }
                    Fill(l+radii[0],b,r-radii[1],b+low,0,1);
                    Fill(l+radii[3],t-high,r-radii[2],t,2,3);
                    for(int i=0;i<4;i++){
                        double rad=radii[i];if(rad<=0)continue;
                        bool left=i==0||i==3,bottom=i<2;
                        int corner=i<2?i:5-i;
                        double dx=left?rad:-rad,dy=bottom?rad:-rad;
                        double u=x[i]+dx/2,v=y[i]+dy/2;
                        var horizontal=XY(u,y[i]);var vertical=XY(x[i],v);
                        // A polyline arc of radius r/2 and width r is an exact filled quadrant.
                        Add("LWPOLYLINE",T(100,"AcDbPolyline")+T(90,2)+T(70,0)+T(43,rad)+
                            (i%2==0?vertical:horizontal)+T(42,bulge)+(i%2==0?horizontal:vertical),corner,corner);
                        Fill(left?l:r-rad,bottom?b+rad:t-high,left?l+rad:r,bottom?b+low:t-rad,corner,corner);
                    }
                }
            }
            if(pieces.Count==0)return;
            foreach(var action in records.Where(q=>q.Type=="BLOCKSTRETCHACTION"||q.Type=="BLOCKMOVEACTION")){
                var additions=new List<string>();
                foreach(string handle in action.Many(330))
                    if(pieces.TryGetValue(handle,out var list))additions.AddRange(list.Skip(1).Select(v=>v.Handle));
                Attach(action,additions);
                if(action.Type!="BLOCKSTRETCHACTION")continue;
                int delta=0;
                action.Body=Regex.Replace(action.Body,@"(?m)^331\n([^\n]+)\n 74\n\d+\n((?: 94\n\d+\n)*)",match=>{
                    if(!pieces.TryGetValue(match.Groups[1].Value,out var mapped))return match.Value;
                    var input=new Record("",match.Groups[2].Value).Many(94).Select(int.Parse).ToList();
                    var selection="";
                    foreach(var piece in mapped){
                        var ids=piece.Source.Select((v,i)=>input.Contains(v)?i:-1).Where(v=>v>=0).ToList();
                        if(ids.Count==0)continue;
                        selection+=T(331,piece.Handle)+T(74,ids.Count)+string.Concat(ids.Select(v=>T(94,v)));delta++;
                    }
                    delta--;return selection;
                });
                action.Body=Regex.Replace(action.Body,@"(?m)^ 73\n(\d+)\n",m=>T(73,int.Parse(m.Groups[1].Value)+delta));
            }
            // Visibility and handseed refer to the newly created colour pieces as well.
            foreach(var pair in new[]{new[]{93,331},new[]{94,332}}){
                string prefix=pair[0].ToString().PadLeft(3),code=pair[1].ToString();
                vis.Body=Regex.Replace(vis.Body,"(?m)^"+prefix+@"\n\d+\n((?:"+code+@"\n[^\n]+\n)+)",m=>{
                    var ids=new Record("",m.Groups[1].Value).Many(pair[1]);
                    var expanded=ids.SelectMany(id=>pieces.TryGetValue(id,out var list)?list.Select(v=>v.Handle):new[]{id}).ToList();
                    return T(pair[0],expanded.Count)+Many(pair[1],expanded);
                });
            }
            records[0].Body=Regex.Replace(records[0].Body,@"(?m)(\$HANDSEED\n  5\n)[^\n]+",m=>m.Groups[1].Value+(next+10).ToString("X"));
        }
    }
}
