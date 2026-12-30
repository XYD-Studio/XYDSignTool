using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Xml;
using System.Xml.Linq;

namespace XYDSignTool.CdrImport
{
    // Read only the Corel-generated stream. Never resolve external URLs, fonts or bitmaps.
    internal sealed class VectorPage
    {
        private readonly Artwork art;
        private readonly Dictionary<string,LabelData> labels;
        private readonly CancellationToken cancel;
        private readonly Dictionary<string,string> styles=new Dictionary<string,string>();
        private readonly Dictionary<string,XElement> definitions=new Dictionary<string,XElement>();
        private int groupId;
        private static readonly Regex GlyphNumber=new Regex(@"^_(\d+)(?:_\d+)?$");
        private static readonly Regex Transform=new Regex(@"([a-z]+)\(([^)]+)\)");
        private static string Attr(XElement node,string name) => (string)node.Attribute(name)??"";
        private static double Number(string n) => double.Parse(n,NumberStyles.Float,CultureInfo.InvariantCulture);
        private static double Get(XElement element,string key,double fallback=0) =>
            element.Attribute(key)==null ? fallback : Number(Attr(element,key));

        internal VectorPage(Artwork result,Dictionary<string,LabelData> labels,CancellationToken token)
        {
            art=result;
            this.labels=labels;
            cancel=token;
        }

        internal void Read(string path,double width,double height)
        {
            XElement root;
            using(var reader=XmlReader.Create(path,new XmlReaderSettings { DtdProcessing=DtdProcessing.Ignore,XmlResolver=null }))
                root=XElement.Load(reader);
            var box=VectorPath.Values(Attr(root,"viewBox"));
            if(box.Length!=4 || box[2]<=0 || box[3]<=0) throw new FormatException("页尺寸无效");
            double sx=width/box[2],sy=height/box[3];
            if(Math.Abs(sx/sy-1)>.001) throw new FormatException("页面比例异常");
            var map=new SvgMap(sx,0,0,-sy,-box[0]*sx,height+box[1]*sy);
            foreach(var node in root.Descendants())
            {
                var tag=node.Name.LocalName;
                if(tag=="style")
                {
                    foreach(Match m in Regex.Matches(node.Value,@"\.([\w-]+)\s*\{([^}]+)\}"))
                        styles[m.Groups[1].Value]=m.Groups[2].Value;
                }
                if(tag=="symbol" || tag=="linearGradient" || tag=="radialGradient")
                    definitions[Attr(node,"id")]=node;
            }
            ReadGroup(root,map,0,0,1);
            if(art.Items.Count==0) throw new InvalidDataException("整页未读到有效路径");
            if(art.Items.Count(i=>i.Text!=null)!=labels.Count) art.Warn("部分文字被导出器转曲或隐藏");
        }

        private static SvgMap Apply(SvgMap map,string text)
        {
            foreach(Match m in Transform.Matches(text))
            {
                var n=VectorPath.Values(m.Groups[2].Value);
                switch(m.Groups[1].Value)
                {
                    case "matrix": map=map.Then(new SvgMap(n[0],n[1],n[2],n[3],n[4],n[5])); break;
                    case "scale": map=map.Then(new SvgMap(n[0],0,0,n.Length>1?n[1]:n[0],0,0)); break;
                    case "translate": map=map.Then(new SvgMap(1,0,0,1,n[0],n.Length>1?n[1]:0)); break;
                    default: throw new NotSupportedException(text);
                }
            }
            return map;
        }

        private static string Property(string style,string name,string fallback="")
        {
            int i=style.LastIndexOf(";"+name+":",StringComparison.Ordinal);
            if(i<0) return fallback;
            i+=name.Length+2;
            int end=style.IndexOf(';',i);
            return style.Substring(i,(end<0?style.Length:end)-i).Trim();
        }
        private static double Alpha(string style,string name) => Number(Property(style,name,"1"));
        private Color Paint(string value,double opacity)
        {
            if(value=="none" || value.Length==0) return Color.Empty;
            Color rgb;
            if(value.StartsWith("url(#",StringComparison.Ordinal))
            {
                if(!definitions.TryGetValue(value.Substring(5).TrimEnd(')'),out XElement gradient))
                    throw new NotSupportedException("特殊填充");
                var colors=gradient.Elements().Where(e=>e.Name.LocalName=="stop")
                    .Select(e=>ColorTranslator.FromHtml(Property(";"+Attr(e,"style").Replace(" ",""),"stop-color","#808080"))).ToList();
                rgb=colors.Count==0?Color.Gray:Color.FromArgb((int)colors.Average(c=>c.R),(int)colors.Average(c=>c.G),(int)colors.Average(c=>c.B));
                art.Warn("渐变取近似纯色");
            }
            else rgb=ColorTranslator.FromHtml(value);
            return Color.FromArgb((int)Math.Round(Math.Max(0,Math.Min(1,opacity))*255),rgb);
        }

        private void ReadGroup(XElement parent,SvgMap basis,int group,int depth,double opacity)
        {
            if(depth>100) throw new InvalidDataException("群组嵌套过深");
            Item word=null;
            int nextGlyph=1;
            foreach(var element in parent.Elements())
            {
                cancel.ThrowIfCancellationRequested();
                string tag=element.Name.LocalName, id=Attr(element,"id");
                if(tag=="defs" || tag=="symbol" || tag=="metadata" || tag=="title" || tag=="desc" || tag=="style") continue;
                string style=";";
                foreach(var key in Attr(element,"class").Split(' '))
                    if(styles.TryGetValue(key,out string css)) style+=css+";";
                style+=Attr(element,"style")+";";
                style=style.Replace("; ",";").Replace(": ",":");
                if(Property(style,"display")=="none" || Property(style,"visibility")=="hidden") continue;
                double alpha=opacity*Alpha(style,"opacity");
                if(Property(style,"mask")!="") { alpha*=.5; art.Warn("复杂透明度近似处理"); }
                var map=Apply(basis,Attr(element,"transform"));
                if(tag=="g")
                {
                    bool layer=element.Elements().Any(e=>e.Name.LocalName=="metadata");
                    int childGroup=group!=0 || layer || depth==0 ? group : ++groupId;
                    ReadGroup(element,map,childGroup,depth+1,alpha);
                    word=null;
                    continue;
                }
                if(tag=="use")
                {
                    string key=element.Attributes().FirstOrDefault(a=>a.Name.LocalName=="href")?.Value;
                    if(key==null || !definitions.TryGetValue(key.TrimStart('#'),out XElement symbol))
                        throw new NotSupportedException("无效符号");
                    var box=VectorPath.Values(Attr(symbol,"viewBox"));
                    double sx=Get(element,"width",box[2])/box[2],sy=Get(element,"height",box[3])/box[3];
                    var placement=new SvgMap(sx,0,0,sy,Get(element,"x")-box[0]*sx,Get(element,"y")-box[1]*sy);
                    ReadGroup(symbol,map.Then(placement),group==0?++groupId:group,depth+1,alpha);
                    word=null;
                    continue;
                }
                if(tag=="image") { art.Warn("跳过位图或栅格效果"); continue; }
                var item=new Item{Group=group};
                switch(tag)
                {
                    case "path": item.Paths=VectorPath.Parse(Attr(element,"d"),map); break;
                    case "polyline": case "polygon":
                        item.Paths=VectorPath.Parse("M"+Attr(element,"points")+(tag=="polygon"?"z":""),map);
                        break;
                    case "line":
                        var line=new Contour{Start=map.Point(new V(Get(element,"x1"),Get(element,"y1")))};
                        line.Edges.Add(new Edge(map.Point(new V(Get(element,"x2"),Get(element,"y2")))));
                        item.Paths.Add(line);
                        break;
                    case "rect":
                        double rx=Get(element,"rx",Get(element,"ry"));
                        item.Paths.Add(VectorPath.RoundRect(map,Get(element,"x"),Get(element,"y"),Get(element,"width"),Get(element,"height"),rx,Get(element,"ry",rx)));
                        break;
                    case "circle": case "ellipse":
                        double a=Get(element,"rx",Get(element,"r")),b=Get(element,"ry",Get(element,"r"));
                        item.Paths.Add(VectorPath.RoundRect(map,Get(element,"cx")-a,Get(element,"cy")-b,2*a,2*b,a,b));
                        break;
                    default:throw new NotSupportedException("特殊矢量元素 "+tag);
                }
                if(item.Paths.Count==0) continue;
                item.Fill=Paint(Property(style,"fill","black"),alpha*Alpha(style,"fill-opacity"));
                item.Stroke=Paint(Property(style,"stroke"),alpha*Alpha(style,"stroke-opacity"));
                if(!item.Stroke.IsEmpty)
                {
                    double unit=Math.Sqrt(Math.Abs(map.A*map.D-map.B*map.C));
                    item.Width=Number(Property(style,"stroke-width","1").Replace("px",""))*unit;
                    string pattern=Property(style,"stroke-dasharray");
                    if(pattern!="" && pattern!="none")
                    {
                        var parts=VectorPath.Values(pattern.Replace("px","")).Select(d=>d*unit).ToArray();
                        if(parts.Length%2!=0) parts=parts.Concat(parts).ToArray();
                        if(parts.Length>0 && parts.Length<=12 && parts.All(v=>v>0)) item.Dashes=parts;
                        else art.Warn("特殊虚线按连续描边处理");
                    }
                }
                if(item.Fill.IsEmpty && item.Stroke.IsEmpty) continue;
                var bounds=Box.Around(item.Paths.SelectMany(p=>p.Preview));
                var pad=new V(item.Width*.5,item.Width*.5);
                item.Bounds=new Box(bounds.Min-pad,bounds.Max+pad);

                // TextAsCurves emits the marked first glyph and numbered siblings.
                // Combine a run before fitting so the whole label stays editable.
                if(labels.TryGetValue(id,out LabelData label))
                {
                    word=item;
                    nextGlyph=1;
                    item.Text=label;
                }
                else if(word!=null)
                {
                    var match=GlyphNumber.Match(id);
                    if(match.Success && match.Groups[1].Value==nextGlyph.ToString(CultureInfo.InvariantCulture))
                    {
                        nextGlyph++;
                        word.Paths.AddRange(item.Paths);
                        word.Bounds=word.Bounds.Union(item.Bounds);
                        continue;
                    }
                    word=null;
                }
                art.Items.Add(item);
            }
        }
    }
}
