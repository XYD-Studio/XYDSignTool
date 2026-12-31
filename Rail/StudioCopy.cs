using System;
using System.Linq;
using System.Collections.Generic;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.Geometry;

namespace XYDSignTool.Rail
{
    internal static class StudioCopy
    {
        static Part ReadIcon(Drawing d,BlockReference child,bool arrow){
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
        static Plate Builtin(Drawing parent,Sign original,int side){
            // Evaluate a transient, live-text instance. Never explode or edit the user's block.
            using(var tr=parent.Db.TransactionManager.StartTransaction()){
                var d=new Drawing(parent.Db,tr);
                var s=new Sign(original.Kind,original.OldGuide,original.Previous){Tint=true,Wipe=false,State=original.State,
                    Cn=original.Cn,En=original.En,Radius=original.Radius,Size=(double[])original.Size.Clone()};
                foreach(int i in s.Indices){s.Text[i]=original.Text[i];s.Frozen[i]=original.Frozen[i];}
                foreach(var pair in original.Routes)s.Routes[pair.Key]=pair.Value;
                var def=d.Prepare(new[]{s})[s.Key];
                var br=d.Place(s,def,Point3d.Origin,d.Db.CurrentSpaceId);
                var p=new Plate{W=s.Size[0],H=s.Size[1],Name=s.Pages[s.State],Original=true};
                var arrows=Native.Arrows(s.TemplateIndex);
                var entities=d.Get<BlockTableRecord>(br.BlockTableRecord).Cast<ObjectId>().Select(d.Get<Entity>).Where(e=>e.Visible).ToArray();
                var backgrounds=new List<Part>();
                var icons=new List<Part>();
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
                    if(!attrs.TryGetValue(s.Map[i][1],out var a)||a.Invisible)continue;
                    var ext=a.GeometricExtents;var min=ext.MinPoint;var max=ext.MaxPoint;
                    var part=new Part{Type=s.Map[i][1].Contains("编号")?PartType.Number:s.Map[i][2].EndsWith("0")?PartType.Chinese:PartType.English,
                        Value=s.Text[i],Font=s.Face(i),X=(max.X+min.X)/2,Y=(max.Y+min.Y)/2,W=max.X-min.X,H=max.Y-min.Y};
                    p.Parts.Add(part);
                }
                if(s.Screen){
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
                p.A=p.Parts.Where(x=>x.IsArt).Select(x=>x.H).DefaultIfEmpty(.65*p.H).Max();
                return p;
            }
        }
        internal static Plate Current(Drawing d,Sign s,bool flow,int side=0){
            Plate plate;
            if(s.CurrentPlate==null){
                if(!Studio.Compatible(s.Kind)&&!(s.Screen&&flow&&side!=0))
                    throw new ArgumentException("该标识含独立夹点或固定画面。请使用「编辑标识」保留结构，或从 CDR 框选其中一块指引牌。");
                plate=Builtin(d,s,side);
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
            plate.Parts.RemoveAll(p=>p.Hidden);
            if(flow&&plate.Original){
                plate.Parts.RemoveAll(a=>a.Type==PartType.Background);
                // Keep a pictogram's unlabelled nested contours in the same flow cell.
                foreach(var frame in plate.Parts.Where(q=>q.Type==PartType.Fixed).OrderByDescending(q=>q.W*q.H).ToArray()){
                    if(!plate.Parts.Contains(frame))continue;
                    var pieces=plate.Parts.Where(q=>q.Type==PartType.Fixed&&q.Row==frame.Row&&q.Zone==frame.Zone&&
                        Math.Abs(q.X-frame.X)+q.W/2<=frame.W/2+.01&&Math.Abs(q.Y-frame.Y)+q.H/2<=frame.H/2+.01).ToArray();
                    if(pieces.Length>1)StudioArtwork.Replace(plate,pieces,StudioArtwork.Combine(pieces));
                }
                plate.Parts=plate.Parts.OrderBy(p=>p.Row).ThenBy(p=>Math.Round((p.X-p.W/2)/Math.Max(1,plate.A*.1)))
                    .ThenByDescending(p=>p.Y).ToList();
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
