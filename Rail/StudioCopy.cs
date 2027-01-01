using System;
using System.Linq;
using System.Collections.Generic;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.Geometry;

namespace XYDSignTool.Rail
{
    internal static class StudioCopy
    {
        internal static Part ReadIcon(Drawing d,BlockReference child,bool arrow){
            var part=new Part{Type=arrow?PartType.Arrow:PartType.Icon,Name=arrow?"原牌箭头":"原牌图标",Rotate=arrow};
            foreach(ObjectId id in d.Get<BlockTableRecord>(child.BlockTableRecord)){
                if(!(d.Get<Entity>(id) is Hatch h)||!h.Visible)continue;
                var color=h.Color.IsByColor?h.Color:child.Color;
                var ink=new InkPath{Color=color.IsByColor?color.ColorValue.ToArgb()&0xffffff:0xffffff};
                for(int j=0;j<h.NumberOfLoops;j++){
                    var loop=h.GetLoopAt(j);if(!loop.IsPolyline)throw new ArgumentException("图标含特殊曲线，请通过原始 CDR 制作素材。");
                    var points=new List<double>();var pl=loop.Polyline;
                    void Add(Point2d pt){
                        var p=new Point3d(pt.X,pt.Y,0).TransformBy(child.BlockTransform);points.Add(p.X);points.Add(p.Y);
                    }
                    for(int i=0;i<pl.Count;i++){
                        var v=pl[i];var end=pl[(i+1)%pl.Count].Vertex;Add(v.Vertex);
                        if(Math.Abs(v.Bulge)>1e-9&&v.Vertex.GetDistanceTo(end)>1e-7){
                            using(var arc=new CircularArc2d(v.Vertex,end,v.Bulge,false)){
                                int steps=Math.Max(2,(int)Math.Ceiling(Math.Abs(4*Math.Atan(v.Bulge))*Math.Sqrt(arc.Radius/.08)));
                                for(int k=1;k<steps;k++)Add(arc.Center+(v.Vertex-arc.Center).RotateBy(4*Math.Atan(v.Bulge)*k/steps));
                            }
                        }
                    }
                    if(points.Count>=6)ink.Paths.Add(points.ToArray());
                }
                if(ink.Paths.Count>0)part.Art.Add(ink);
            }
            if(part.Art.Count==0)return null;
            var all=part.Art.SelectMany(v=>v.Paths).ToArray();
            var xs=all.SelectMany(r=>r.Where((v,k)=>k%2==0));var ys=all.SelectMany(r=>r.Where((v,k)=>k%2==1));
            part.X=(xs.Max()+xs.Min())/2;part.Y=(ys.Max()+ys.Min())/2;part.W=xs.Max()-xs.Min();part.H=ys.Max()-ys.Min();
            foreach(var path in all)for(int i=0;i<path.Length;i++)path[i]-=i%2==0?part.X:part.Y;
            return part;
        }
        static Plate Builtin(Drawing parent,Sign original,int side,bool whole){
            // Evaluate a transient, live-text instance. Never explode or edit the user's block.
            using(var tr=parent.Db.TransactionManager.StartTransaction()){
                var d=new Drawing(parent.Db,tr);
                var s=new Sign(original.Kind,original.OldGuide,original.Previous){Tint=true,Wipe=false,State=original.State,WallColor=original.WallColor,
                    Ratios=original.Ratios,Cn=original.Cn,En=original.En,Radius=original.Radius,Size=(double[])original.Size.Clone()};
                // FreeEditor applies the instance fine scale to the finished layout.
                if(whole&&!original.ConvertForFree)s.Size[4]=100;
                foreach(int i in s.Indices){s.Text[i]=original.Text[i];s.Frozen[i]=original.Frozen[i];}
                foreach(var pair in original.Routes)s.Routes[pair.Key]=pair.Value;
                var def=d.Prepare(new[]{s})[s.Key];
                var br=d.Place(s,def,Point3d.Origin,d.Db.CurrentSpaceId);
                var p=new Plate{W=s.Size[0],H=s.Size[1],Name=s.Pages[s.State],Original=true};
                var arrows=Native.Arrows(s.TemplateIndex);
                var entities=d.Get<BlockTableRecord>(br.BlockTableRecord).Cast<ObjectId>().Select(d.Get<Entity>).Where(e=>e.Visible).ToArray();
                var backgrounds=new List<Part>();
                var icons=new List<Part>();
                var glyphs=new Dictionary<int,Extents3d>();
                foreach(var e in entities){
                    if(e is Solid solid&&solid.Color.IsByColor){
                        p.Color=solid.Color.ColorValue.ToArgb()&0xffffff;
                        if(s.Screen||s.Mode=="split"){
                            var ext=solid.GeometricExtents;var min=ext.MinPoint;var max=ext.MaxPoint;
                            double x=(max.X-min.X)*.5,y=(max.Y-min.Y)*.5;
                            if(x<=0||y<=0)continue;
                            var bg=StudioArtwork.Polygon("原牌底色",PartType.Background,new[]{-x,-y,x,-y,x,y,-x,y});
                            bg.X=min.X+x;bg.Y=min.Y+y;bg.W=2*x;bg.H=2*y;bg.Art[0].Color=bg.Color=p.Color;
                            backgrounds.Add(bg);
                        }
                    }
                    if(e is BlockReference child){
                        if(child.Name.StartsWith("XYD_RAIL_INK_",StringComparison.Ordinal)){
                            if(int.TryParse(child.Name.Substring(child.Name.LastIndexOf('_')+1),out int slot))
                                glyphs[slot]=child.GeometricExtents;
                            continue;
                        }
                        var icon=ReadIcon(d,child,arrows.Contains(child.Name));
                        if(icon==null)continue;
                        if(icon.Type==PartType.Arrow)p.Parts.Add(icon);else icons.Add(icon);
                    }
                }
                // Keep multi-path pictograms together, but don't fuse separate destinations.
                while(icons.Count!=0){
                    var first=icons.OrderByDescending(v=>v.W*v.H).First();
                    var group=icons.Where(v=>Math.Abs(v.X-first.X)<(v.W+first.W)/2&&Math.Abs(v.Y-first.Y)<(v.H+first.H)/2).ToArray();
                    var icon=StudioArtwork.Combine(group);icon.Type=PartType.Icon;icon.Name="原牌图标";
                    icon.Rotate=s.ForPage(s.State).Any(k=>s.Routes[k][1]!='9');
                    p.Parts.Add(icon);foreach(var v in group)icons.Remove(v);
                }
                var attrs=Sign.Attributes(tr,br);
                foreach(var i in s.Indices.Where(i=>s.Page(i)==s.State&&s.Text[i].Length>0)){
                    Extents3d ext;
                    if(attrs.TryGetValue(s.Map[i][1],out var a)&&!a.Invisible)ext=a.GeometricExtents;
                    else if(!glyphs.TryGetValue(i,out ext))continue;
                    var min=ext.MinPoint;var max=ext.MaxPoint;
                    var part=new Part{Type=s.Map[i][1].Contains("编号")?PartType.Number:s.Map[i][2].EndsWith("0")?PartType.Chinese:PartType.English,
                        Value=s.Text[i],Font=s.Face(i),X=(max.X+min.X)/2,Y=(max.Y+min.Y)/2,W=max.X-min.X,H=max.Y-min.Y};
                    p.Parts.Add(part);
                }
                if(s.Screen&&side==0){
                    p.W=backgrounds.Select(b=>Math.Abs(b.X)*2+b.W).DefaultIfEmpty(2*p.W+s.Size[2]).Max();
                    p.H=Math.Max(p.H,s.Size[3]);
                }else if(s.Screen){
                    var areas=backgrounds.Where(b=>Math.Abs(b.W-p.W)<.2&&Math.Abs(b.H-p.H)<.2&&b.X*side>p.W*.49).ToList();
                    if(areas.Count!=1)throw new ArgumentException("所选一侧没有可单独识别的静态指引牌。电子屏和原图已保留。");
                    var area=areas[0];p.Color=area.Color;
                    p.Parts.RemoveAll(q=>Math.Abs(q.X-area.X)>area.W/2||Math.Abs(q.Y-area.Y)>area.H/2);
                    foreach(var q in p.Parts){q.X-=area.X;q.Y-=area.Y;}
                }else if(s.Mode=="split"&&backgrounds.Count==2){
                    foreach(var q in p.Parts)q.Zone=q.X<0?1:2;
                    p.Parts.InsertRange(0,backgrounds);
                }
                if(!p.Parts.Any(q=>q.Type!=PartType.Background))throw new ArgumentException("当前状态仅含特殊结构，请保留原图并从 CDR 制作素材。");
                p.Ratios=Studio.Clone(s.Ratios);
                var symbol=p.Parts.Where(x=>x.Type==PartType.Icon).OrderByDescending(x=>x.H).FirstOrDefault();
                var arrow=p.Parts.FirstOrDefault(x=>x.Type==PartType.Arrow);
                var number=p.Parts.FirstOrDefault(x=>x.Type==PartType.Number);
                p.A=symbol?.H??(arrow!=null?Math.Max(arrow.W,arrow.H)/.8:number!=null?number.H/p.Spec.Number:.65*p.H);
                return p;
            }
        }
        internal static void CombineIcons(Plate plate){
            plate.Parts.RemoveAll(a=>a.Type==PartType.Background);
            foreach(var frame in plate.Parts.Where(q=>q.Type==PartType.Fixed).OrderByDescending(q=>q.W*q.H).ToArray()){
                if(!plate.Parts.Contains(frame))continue;
                var pieces=plate.Parts.Where(q=>q.Type==PartType.Fixed&&q.Row==frame.Row&&q.Zone==frame.Zone&&
                    Math.Abs(q.X-frame.X)+q.W/2<=frame.W/2+.01&&Math.Abs(q.Y-frame.Y)+q.H/2<=frame.H/2+.01).ToArray();
                var item=StudioArtwork.Combine(pieces);
                item.Type=PartType.Icon;item.Name=plate.Name;item.Rotate=true;
                StudioArtwork.Replace(plate,pieces,item);
            }
        }
        internal static Plate StandardView(Plate original){
            // Work on a layout-only plate. Reuse text references for the DWG attribute map.
            var p=new Plate{Original=false,Double=original.Double,Gap=original.Gap,Margin=original.Margin,
                RowGap=original.RowGap,Space=original.Space,Ratio=original.Ratio,Color=original.Color,
                Ratios=original.Ratios,W=original.W,H=original.H,Name=original.Name,
                Parts=original.Parts.Where(q=>!q.IsText).Select(q=>Studio.Clone(q)).ToList()};
            CombineIcons(p);
            p.Parts.AddRange(original.Parts.Where(q=>q.IsText));
            var icon=p.Parts.Where(q=>q.Type==PartType.Icon).OrderByDescending(q=>q.H*q.W).FirstOrDefault();
            var arrow=p.Parts.FirstOrDefault(q=>q.Type==PartType.Arrow);
            var number=p.Parts.FirstOrDefault(q=>q.Type==PartType.Number&&q.H>0);
            // A custom direction panel may use just an arrow or number as its visual reference.
            p.A=icon?.H??(number!=null?number.H/.9:arrow!=null?Math.Max(arrow.W,arrow.H)/.8:original.H*.7);
            p.Center=true;
            var words=p.Parts.Where(q=>q.IsText&&q.Type!=PartType.Number).ToArray();
            var reference=icon??arrow??number;
            bool right=words.Length>0&&reference!=null&&reference.X>words.Average(q=>q.X);
            p.Right=p.LowerRight=right;
            double textEdge=words.Length==0?0:words.Average(q=>q.X);
            p.Parts=p.Parts.OrderBy(q=>q.Row).ThenBy(q=>(right?-1:1)*(words.Contains(q)?textEdge:q.X))
                .ThenByDescending(q=>q.Y).ToList();
            return p;
        }
        static List<Part> ReadingOrder(Plate plate){
            // The wider language may start farther left. Keep overlapping labels
            // together so a language switch never separates a bilingual pair.
            var result=new List<Part>();
            double step=Math.Max(1,plate.A*.1);
            foreach(var band in plate.Parts.GroupBy(q=>new{q.Row,q.Zone}).OrderBy(g=>g.Key.Row).ThenBy(g=>g.Min(q=>q.X))){
                var remaining=band.OrderBy(q=>Math.Round((q.X-q.W/2)/step)).ThenByDescending(q=>q.Y).ToList();
                while(remaining.Count>0){
                    var first=remaining[0];remaining.RemoveAt(0);
                    if(first.Type==PartType.Chinese||first.Type==PartType.English){
                        var other=first.Type==PartType.Chinese?PartType.English:PartType.Chinese;
                        var match=remaining.Where(q=>q.Type==other&&Math.Abs(q.X-first.X)<(q.W+first.W)*.5)
                            .OrderBy(q=>Math.Abs(q.X-first.X)).FirstOrDefault();
                        if(match!=null){
                            remaining.Remove(match);
                            result.Add(first.Type==PartType.Chinese?first:match);
                            result.Add(first.Type==PartType.English?first:match);
                            continue;
                        }
                    }
                    result.Add(first);
                }
            }
            return result;
        }
        internal static Plate ForEdit(Drawing d,Sign sign){
            bool reflow=sign.CurrentPlate==null||sign.CurrentPlate.Original;
            var p=Current(d,sign,reflow,0,true);
            if(reflow){p.Center=true;p.Standard=false;}
            return p;
        }
        internal static Plate Current(Drawing d,Sign s,bool flow,int side=0,bool whole=false){
            Plate plate;
            if(s.CurrentPlate==null){
                if(!whole&&!Studio.Compatible(s.Kind)&&!(s.Screen&&flow&&side!=0))
                    throw new ArgumentException("该标识含独立夹点或固定画面。请使用「编辑标识」保留结构，或从 CDR 框选其中一块指引牌。");
                plate=Builtin(d,s,side,whole);
            }else{
                plate=Studio.Clone(s.CurrentPlate);var source=s.CurrentPlate.Parts;
                var live=plate.Original?StudioLayout.Compute(s,s.CurrentPlate,s.Size[0],s.Size[1]).Items.ToDictionary(v=>v.Part.Id):null;
                foreach(var p in plate.Parts){
                    var src=source.Single(v=>v.Id==p.Id);
                    p.Angle=s.Angle(src);p.Hidden=!s.Visible(src);
                    if(p.IsText){
                        int i=s.Index(src);
                        if(live==null&&p.Value!=s.Text[i])p.W=0;
                        p.Value=s.Text[i];p.Font=s.Face(i);
                    }
                    if(live!=null&&live.TryGetValue(p.Id,out var slot)){
                        foreach(var ink in p.Art){
                            ink.Stroke*=slot.H/p.H;
                            foreach(var path in ink.Paths)for(int k=0;k<path.Length;k++)path[k]*=k%2==0?slot.W/p.W:slot.H/p.H;
                        }
                        p.W=slot.W;p.H=slot.H;p.X=slot.X;p.Y=slot.Y;
                    }
                }
                if(live!=null)plate.A*=s.Size[1]/plate.H;
                plate.W=s.Size[0];plate.H=s.Size[1];
            }
            if(flow)plate.Parts.RemoveAll(p=>p.Hidden);
            if(flow&&plate.Original){
                var bg=plate.Parts.Where(q=>q.Type==PartType.Background).OrderBy(q=>q.X).ToList();
                if(bg.Count==2&&bg[0].X<0&&bg[1].X>0&&plate.Parts.Any(q=>q.Zone==1)&&plate.Parts.Any(q=>q.Zone==2)){
                    plate.Columns=true;plate.Color=bg[0].Color;plate.LowerColor=bg[1].Color;plate.Ratio=1;
                    foreach(var q in plate.Parts)q.Row=q.Zone==2?1:0;
                }
                CombineIcons(plate);
                plate.Parts=ReadingOrder(plate);
                plate.Original=false;plate.Double=plate.Parts.Any(p=>p.Row==1);
                foreach(var p in plate.Parts){
                    p.Group=p.Zone;p.Locked=false;
                    if(p.IsText)p.W=p.H=0;
                }
            }
            plate.Source="";return plate;
        }
    }
}
