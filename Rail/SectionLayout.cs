using System;
using System.Linq;
using System.Collections.Generic;
using Autodesk.AutoCAD.DatabaseServices;

namespace XYDSignTool.Rail
{
    internal enum Arrangement { Local, Whole, Manual }

    // Coordinates are in the evaluated drawing. Undo the native transform only
    // when inserting geometry into the unevaluated dynamic block definition.
    [Serializable]
    internal sealed class Section
    {
        public int Id;
        public string Name, Binding;
        public double Left, Right, Bottom, Top, IconHeight;
        public double Scale=1, Dx, Dy;
        public bool Arrange;
        [System.Runtime.Serialization.OptionalField] public double? Padding;
        public int Colour;
        public override string ToString()=>Name;
        internal void Register(double x,double y,double scale,double localX,double localY,double localScale){
            if(!(localScale>0&&scale>0))return;
            Scale=scale/localScale;Dx=x-localX*Scale;Dy=y-localY*Scale;
        }
    }

    [Serializable]
    internal sealed class SectionLayout
    {
        public bool Native, Screen;
        [System.Runtime.Serialization.OptionalField] public bool Positioned;
        public int Page;
        public double[] Dimensions;
        public Arrangement Mode;
        public List<Section> Areas=new List<Section>();
        public List<Part> Backdrop=new List<Part>();
        internal Section Area(Part part)=>Areas.First(a=>a.Id==part.Zone);
        internal static int Zone(string key){
            int k="MLRSAB".IndexOf(key.LastOrDefault());
            return k<0?0:k;
        }
        internal static Dictionary<string,int> Symbols(Sign sign){
            var result=new Dictionary<string,int>(StringComparer.OrdinalIgnoreCase);
            string source="";
            foreach(var line in Rail.Native.Layout(sign.TemplateIndex).Split('\n')){
                var fields=line.Split(' ');
                if(fields.Length<2)continue;
                if(fields[0]=="G")source=fields[1];
                if((fields[0]=="A"||fields[0]=="D")&&source.StartsWith((sign.State+1).ToString("00"))){
                    string id=fields[1].TrimStart('P');
                    result["XYD_RAIL_CDR_"+id]=Zone(source);
                    result["XYD_RAIL_CDR_"+id+"_CLOCK"]=Zone(source);
                    result["XYD_RAIL_ART2_"+id+"_C"]=Zone(source);
                }
            }
            return result;
        }
        internal static void Capture(Plate p,Sign s,Drawing d,ObjectId def,List<Part> paper,
            Dictionary<string,BlockReference> symbols,Dictionary<string,AttributeReference> attributes){
            var data=p.Sections=new SectionLayout{Native=true,Screen=s.Screen,Page=s.State,Dimensions=(double[])s.Size.Clone()};
            if(s.Screen||paper.Count>1)data.Backdrop=paper;
            p.Parts.RemoveAll(a=>a.Type==PartType.Background);
            var master=d.Get<BlockTableRecord>(def).Cast<ObjectId>().Select(d.Get<Entity>).ToArray();
            foreach(var set in p.Parts.GroupBy(a=>a.Zone)){
                int k=set.Key;
                var area=new Section{Id=k,Name=new[]{"主区","左区","右区","屏幕","左屏","右屏"}[k],
                    Left=-p.W/2,Right=p.W/2,Bottom=-p.H/2,Top=p.H/2,Colour=p.Color};
                data.Areas.Add(area);
                var face=paper.Where(b=>Math.Abs(set.Average(q=>q.X)-b.X)<=b.W/2+.1).OrderBy(b=>b.W).FirstOrDefault();
                if(face!=null){
                    area.Left=face.X-face.W/2;area.Right=face.X+face.W/2;
                    area.Bottom=face.Y-face.H/2;area.Top=face.Y+face.H/2;area.Colour=face.Color;
                }
                foreach(var q in set){
                    if(q.SourceSlot>0){
                        string tag=s.Map[q.SourceSlot-1][1];
                        var a=master.OfType<AttributeDefinition>().FirstOrDefault(v=>v.Tag==tag);
                        if(a==null||!attributes.TryGetValue(tag,out var live)||live.Invisible)continue;
                        area.Binding=tag;
                        area.Register(live.Position.X,live.Position.Y,live.Height,a.Position.X,a.Position.Y,a.Height);
                        break;
                    }
                    var name=q.NativeArt?.FirstOrDefault();
                    if(name==null||!symbols.TryGetValue(name,out var child))continue;
                    var src=master.OfType<BlockReference>().FirstOrDefault(b=>b.Name==name);
                    if(src==null)continue;
                    area.Binding=name;
                    area.Register(child.Position.X,child.Position.Y,Math.Abs(child.ScaleFactors.X),src.Position.X,src.Position.Y,Math.Abs(src.ScaleFactors.X));
                    break;
                }
                foreach(var q in set){q.Group=k;if(k==2)q.Anchor=2;}
                area.IconHeight=set.Where(q=>q.Type==PartType.Icon).Select(q=>q.H).DefaultIfEmpty(
                    set.Where(q=>q.Type==PartType.Chinese).Select(q=>q.H/p.Spec.Chinese).DefaultIfEmpty(p.A).Max()).Max();
            }
            // The centre title is its own region even on a single continuous backplate.
            if(s.Mode=="gate"){
                var centre=p.Parts.Where(q=>q.Zone==0).ToList();
                if(centre.Count>0){
                    double l=centre.Min(q=>q.X-q.W/2),r=centre.Max(q=>q.X+q.W/2);
                    var main=data.Areas.First(a=>a.Id==0);
                    foreach(int side in new[]{1,2}){
                        var area=data.Areas.FirstOrDefault(a=>a.Id==side);
                        if(area==null){
                            area=new Section{Id=side,Name=side==1?"左区":"右区",Colour=p.Color,Bottom=-p.H/2,Top=p.H/2,
                                Left=-p.W/2,Right=p.W/2,IconHeight=p.A/2,Binding=main.Binding,Scale=main.Scale,Dx=main.Dx,Dy=main.Dy};
                            data.Areas.Add(area);
                        }
                        if(side==1)area.Right=l-.30*p.A;else area.Left=r+.30*p.A;
                    }
                    main.Left=p.Parts.Where(q=>q.Zone==1).Select(q=>q.X+q.W/2+.30*p.A).DefaultIfEmpty(-p.W/2).Max();
                    main.Right=p.Parts.Where(q=>q.Zone==2).Select(q=>q.X-q.W/2-.30*p.A).DefaultIfEmpty(p.W/2).Min();
                }
            }
            data.Areas=data.Areas.OrderBy(a=>a.Left).ToList();
        }
        internal static void GroupOriginal(Plate p){
            var areas=p.Sections=new SectionLayout();
            int id=0;
            foreach(var set in p.Parts.Where(q=>q.Type!=PartType.Background).GroupBy(q=>new{q.Zone,q.Row}).ToArray()){
                var section=new Section{Id=id,Name="区域 "+(id+1),Left=-p.W/2,Right=p.W/2,Top=p.H/2,Bottom=-p.H/2,IconHeight=p.A};
                var l=set.Min(q=>q.X-q.W/2);var r=set.Max(q=>q.X+q.W/2);
                var others=p.Parts.Except(set).Where(q=>q.Type!=PartType.Background).ToList();
                section.Left=others.Where(q=>q.X+q.W/2<=l).Select(q=>(q.X+q.W/2+l)/2).DefaultIfEmpty(section.Left).Max();
                section.Right=others.Where(q=>q.X-q.W/2>=r).Select(q=>(q.X-q.W/2+r)/2).DefaultIfEmpty(section.Right).Min();
                if(p.Double){if(set.Key.Row==0)section.Bottom=0;else section.Top=0;}
                foreach(var q in set){q.Zone=q.Group=id;q.Row=0;}
                areas.Areas.Add(section);id++;
            }
            p.Double=false;
        }
        // Apply the native actions to the evaluated positions, including the new
        // components. Never run automatic layout a second time on a stretched sign.
        internal bool Changed(double[] dimensions)=>Native&&Dimensions!=null&&
            dimensions.Where((v,i)=>Math.Abs(v-Dimensions[i])>.00001).Any();
        internal static void Freeze(Plate p,StudioLayout layout,Plate frame=null){
            var parts=p.Parts.ToDictionary(q=>q.Id);
            var old=p.Sections;
            foreach(var v in layout.Items){
                var q=parts[v.Part.Id];
                if(frame!=null){
                    var src=old.Area(q);var dst=frame.Sections.Area(q);
                    double f=dst.Scale/src.Scale;
                    v.X=(v.X-src.Dx)*f+dst.Dx;v.Y=(v.Y-src.Dy)*f+dst.Dy;v.Scale(f);
                }
                if(frame==null||old.Area(q).Arrange||old.Mode!=Arrangement.Local)q.NativeArt=null;
                if(!q.IsText){
                    foreach(var ink in q.Art){
                        ink.Stroke*=v.H/q.H;
                        foreach(var path in ink.Paths)for(int i=0;i<path.Length;i++)path[i]*=i%2==0?v.W/q.W:v.H/q.H;
                    }
                }
                q.X=v.X;q.Y=v.Y;q.W=v.W;q.H=v.H;q.Added=false;
            }
            if(frame!=null){
                p.W=frame.W;p.H=frame.H;p.FrameStripes=frame.FrameStripes;
                foreach(var area in frame.Sections.Areas){
                    var before=old.Areas.FirstOrDefault(a=>a.Id==area.Id);
                    if(before!=null){area.IconHeight=before.IconHeight*area.Scale/before.Scale;area.Padding=before.Padding;}
                }
                frame.Sections.Mode=old.Mode;p.Sections=frame.Sections;
            }
            p.Sections.Positioned=true;
            foreach(var a in p.Sections.Areas)a.Arrange=false;
        }
    }
}
