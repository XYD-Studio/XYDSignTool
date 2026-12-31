using System;
using System.Collections.Generic;
using System.Linq;
using XYDSignTool.CdrImport;

namespace XYDSignTool.Rail
{
    internal static class StudioArtwork
    {
        internal static Part Polygon(string name,PartType type,params double[][] paths){
            var p=new Part{Name=name,Type=type,W=100,H=100,Rotate=type==PartType.Arrow};
            p.Art.Add(new InkPath{Paths=paths.ToList()});return p;
        }
        internal static IEnumerable<Part> Defaults(){
            yield return Polygon("直行箭头",PartType.Arrow,new double[]{0,50,47,3,35,-9,9,17,9,-50,-9,-50,-9,17,-35,-9,-47,3});
            yield return Polygon("右转箭头",PartType.Arrow,new double[]{-48,-50,-48,20,16,20,-1,37,12,50,50,11,12,-27,-1,-14,16,2,-30,2,-30,-50});
            yield return Polygon("站台 · 列车",PartType.Icon,new double[]{-38,-25,-38,36,-28,46,28,46,38,36,38,-25,26,-33,38,-48,24,-48,14,-34,-14,-34,-24,-48,-38,-48,-26,-33},
                new double[]{-28,24,28,24,28,0,-28,0},new double[]{-24,-10,-14,-10,-14,-20,-24,-20},
                new double[]{14,-10,24,-10,24,-20,14,-20},new double[]{-14,32,14,32,14,37,-14,37});
            yield return Polygon("出站口",PartType.Icon,new double[]{-48,-48,-48,48,22,48,22,26,11,26,11,37,-37,37,-37,-37,11,-37,11,-26,22,-26,22,-48},
                new double[]{-23,6,25,6,12,19,20,27,48,0,20,-27,12,-19,25,-6,-23,-6});
        }
        internal static PartType Classify(string text)=>text.Any(c=>c>=0x3400&&c<=0x9fff)?PartType.Chinese:
            text.Any(char.IsDigit)&&text.All(c=>char.IsLetterOrDigit(c)||"-–—".Contains(c))?PartType.Number:PartType.English;
        internal static Plate Convert(IEnumerable<Item> input,string file,int page,double scale){
            var list=input.ToArray();var box=Artwork.Bounds(list);var center=box.Anchor(4);
            var plate=new Plate{Original=true,Source=file,Page=page,W=box.W*scale,H=box.H*scale,A=box.H*scale*.65};
            foreach(var item in list){
                var b=item.Bounds;var mid=b.Anchor(4);var pos=(mid-center)*scale;
                var part=new Part{X=pos.X,Y=pos.Y,W=Math.Max(b.W*scale,.001),H=Math.Max(b.H*scale,.001),
                    Type=PartType.Fixed,Color=item.Fill.IsEmpty?0xffffff:item.Fill.ToArgb()&0xffffff};
                if(item.Text!=null){
                    var text=item.Text;
                    part.Type=Classify(text.Value);part.Font=Sign.Family(text.Font);
                    part.Value=text.Value.Replace('\n',' ').Trim();part.Angle=-text.Angle*180/Math.PI;
                }
                if(item.Text==null&&!item.Fill.IsEmpty&&b.W>.97*box.W&&b.H>.97*box.H){
                    part.Type=PartType.Background;plate.Color=part.Color;
                }
                foreach(bool fill in new[]{true,false}){
                    if(fill?item.Fill.IsEmpty:item.Stroke.IsEmpty)continue;
                    var ink=new InkPath{Color=(fill?item.Fill:item.Stroke).ToArgb()&0xffffff,Fill=fill,Stroke=item.Width*scale};
                    foreach(var contour in item.Paths){
                        var pts=contour.Flatten(Math.Max(.00001,.04/scale));
                        if(pts.Count>1&&(pts[0]-pts.Last()).Length<1e-8)pts.RemoveAt(pts.Count-1);
                        if(pts.Count<(fill?3:2))continue;
                        ink.Closed=contour.Closed;
                        ink.Paths.Add(pts.SelectMany(v=>new[]{(v.X-mid.X)*scale,(v.Y-mid.Y)*scale}).ToArray());
                    }
                    if(ink.Paths.Count>0)part.Art.Add(ink);
                }
                if(part.IsText||part.Art.Count!=0)plate.Parts.Add(part);
            }
            return plate;
        }
        internal static Part Combine(IEnumerable<Part> parts){
            var list=parts.ToArray();
            double l=list.Min(a=>a.X-a.W/2),r=list.Max(a=>a.X+a.W/2),b=list.Min(a=>a.Y-a.H/2),t=list.Max(a=>a.Y+a.H/2);
            var m=new Part{Type=PartType.Fixed,X=(l+r)/2,Y=(b+t)/2,W=r-l,H=t-b,Zone=list[0].Zone,Row=list[0].Row};
            foreach(var p in list)foreach(var ink in p.Art){
                var path=new InkPath{Fill=ink.Fill,Stroke=ink.Stroke,Color=ink.Color,Closed=ink.Closed};
                foreach(var pts in ink.Paths)path.Paths.Add(pts.Select((v,i)=>v+(i%2==0?p.X-m.X:p.Y-m.Y)).ToArray());
                m.Art.Add(path);
            }
            return m;
        }
        internal static void Replace(Plate plate,Part[] list,Part replacement){
            int index=plate.Parts.IndexOf(list[0]);
            plate.Parts.RemoveAll(p=>list.Contains(p));plate.Parts.Insert(index,replacement);
        }
        // Invariant to translation, uniform scale, cyclic vertex ordering and rotation.
        // Include turning direction to avoid automatically applying a mirrored motif.
        internal static string ShapeKey(Part part){
            var paths=part.Art.SelectMany(a=>a.Paths).ToArray();
            double sx=0,sy=0,n=0;
            foreach(var xy in paths)for(int i=0;i<xy.Length;i+=2){sx+=xy[i];sy+=xy[i+1];n++;}
            if(n<2)return "";
            var mean=new V(sx/n,sy/n);
            double radius=paths.Max(xy=>Enumerable.Range(0,xy.Length/2).Max(i=>(new V(xy[2*i],xy[2*i+1])-mean).Length));
            if(radius<1e-8)return "";
            var rings=new List<string>();
            foreach(var xy in paths){
                var tokens=new List<string>();
                for(int i=0;i<xy.Length;i+=2){
                    var p=(new V(xy[i],xy[i+1])-mean)*(1/radius);
                    var q=(new V(xy[(i+2)%xy.Length],xy[(i+3)%xy.Length])-mean)*(1/radius);
                    tokens.Add(Math.Round(500*p.Length)+"/"+Math.Round(500*(p-q).Length)+"/"+Math.Round(500*p.Cross(q)));
                }
                rings.Add(string.Join(",",tokens.OrderBy(t=>t,StringComparer.Ordinal)));
            }
            return Studio.Hash(System.Text.Encoding.UTF8.GetBytes(string.Join("|",rings.OrderBy(v=>v,StringComparer.Ordinal))));
        }
        // Corel exports can introduce extra vertices or round millimetres differently.
        // Compare actual edges in both directions after centring and uniform fitting.
        // Dissimilar topology, mirroring and ambiguous near matches stay unassigned.
        internal static bool Equivalent(Part a,Part b){
            if(a.Art.Count!=b.Art.Count||a.Art.Count==0)return false;
            for(int i=0;i<a.Art.Count;i++){
                var line=a.Art[i];var other=b.Art[i];
                if(line.Paths.Count!=other.Paths.Count||line.Fill!=other.Fill||line.Closed!=other.Closed)return false;
            }
            if(ShapeKey(a)==ShapeKey(b))return true;
            V[][] Normal(Part p,double angle){
                double c=Math.Cos(angle),s=Math.Sin(angle);
                var rings=p.Art.SelectMany(x=>x.Paths).Select(path=>Enumerable.Range(0,path.Length/2)
                    .Select(i=>new V(c*path[i*2]-s*path[i*2+1],s*path[i*2]+c*path[i*2+1])).ToArray()).ToArray();
                var box=Box.Around(rings.SelectMany(r=>r));double f=1/Math.Max(.000001,Math.Max(box.W,box.H));
                var center=box.Anchor(4);
                return rings.Select(r=>r.Select(v=>(v-center)*f).ToArray()).ToArray();
            }
            bool Fits(V[] src,V[] dest){
                bool On(V p){
                    for(int i=0;i<dest.Length;i++)
                        if(p.ToSegment(dest[i],dest[(i+1)%dest.Length])<.002)return true;
                    return false;
                }
                for(int i=0;i<src.Length;i++)
                    if(!On(src[i])||!On((src[i]+src[(i+1)%src.Length])*.5))return false;
                return true;
            }
            if(a.Art.Sum(i=>i.Paths.Sum(q=>q.Length))>4096)return false;
            var left=Normal(a,0);
            for(int step=0;step<8;step++){
                var right=Normal(b,step*Math.PI/4);
                if(Enumerable.Range(0,left.Length).All(i=>Fits(left[i],right[i])&&Fits(right[i],left[i])))return true;
            }
            return false;
        }
        internal static int Reuse(Plate plate,Part[] originals,Part marked){
            string key=ShapeKey(marked);int count=0;
            if(key.Length==0)return 0;
            var candidates=plate.Parts.Where(v=>v.Type==PartType.Fixed&&!originals.Contains(v)).ToArray();
            int n=originals.Length;
            for(int i=0;i+n<=candidates.Length;i++){
                var src=candidates.Skip(i).Take(n).ToArray();
                if(src.Sum(p=>p.Art.Count)!=marked.Art.Count)continue;
                var test=Combine(src);
                if(!Equivalent(test,marked))continue;
                test.Type=marked.Type;test.Name=marked.Name;test.Rotate=marked.Rotate;
                Replace(plate,src,test);count++;i+=n-1;
            }
            return count;
        }
        internal static void AddAsset(StudioLibrary lib,Part p){
            var existing=lib.Assets.FirstOrDefault(q=>q.Type==p.Type&&Equivalent(q,p));
            if(existing!=null)return;
            var copy=p.Copy();copy.X=copy.Y=0;copy.Group=copy.Row=copy.Zone=0;copy.Locked=false;lib.Assets.Add(copy);
        }
        internal static void Resize(Plate p,double w,double h){
            double sx=w/p.W,sy=h/p.H;p.W=w;p.H=h;
            if(!p.Original)return;
            p.A*=sy;
            foreach(var q in p.Parts){
                q.X*=sx;q.Y*=sy;q.W*=sx;q.H*=sy;
                foreach(var ink in q.Art){
                    ink.Stroke*=sy;
                    foreach(var path in ink.Paths)for(int i=0;i<path.Length;i++)path[i]*=i%2==0?sx:sy;
                }
            }
        }
    }
}
