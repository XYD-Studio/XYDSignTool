using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace XYDSignTool.Rail
{
    // Extend the native visibility table, its selection sets and grip actions together.
    // Each entity receives a unique handle, even if its text or contours are identical.
    internal sealed partial class StudioDxf
    {
        internal sealed class Record
        {
            internal string Type,Body;
            internal string Handle=>Get(5);
            // Values may themselves be valid group codes (including a literal "303" or "5").
            IEnumerable<string> Values(int code){
                string target=code.ToString(CultureInfo.InvariantCulture);
                for(int i=0;i<Body.Length;){
                    int line=Body.IndexOf('\n',i);if(line<0)yield break;
                    int end=Body.IndexOf('\n',line+1);if(end<0)yield break;
                    if(Body.Substring(i,line-i).Trim()==target)yield return Body.Substring(line+1,end-line-1);
                    i=end+1;
                }
            }
            internal string Get(int code)=>Values(code).FirstOrDefault()??"";
            internal string[] Many(int code)=>Values(code).ToArray();
            internal int Offset(int code,int skip=0){
                string target=code.ToString(CultureInfo.InvariantCulture);
                for(int i=0;i<Body.Length;){
                    int line=Body.IndexOf('\n',i);if(line<0)break;
                    if(Body.Substring(i,line-i).Trim()==target&&skip--==0)return i;
                    i=Body.IndexOf('\n',line+1)+1;if(i==0)break;
                }
                return Body.Length;
            }
            internal double Val(int code,double alt=0)=>double.TryParse(Get(code),NumberStyles.Float,CultureInfo.InvariantCulture,out var x)?x:alt;
            internal Record(string type,string body){Type=type;Body=body;}
            public override string ToString()=>T(0,Type)+Body;
        }
        internal static string T(int code,object value)=>code.ToString().PadLeft(3)+"\n"+(value is double d?Sign.F(d):value.ToString())+"\n";
        static string Many(int code,IEnumerable<string> values)=>string.Concat(values.Select(v=>T(code,v)));
        static string XY(double x,double y)=>T(10,x)+T(20,y);
        internal static List<Record> Parse(string dxf){
            var lines=dxf.Replace("\r","").Split('\n');var result=new List<Record>();
            int start=0;
            for(int i=0;i+1<lines.Length;i+=2){
                if(lines[i].Trim()!="0")continue;
                if(i>start)result.Add(new Record(lines[start+1],i==start+2?"":string.Join("\n",lines,start+2,i-start-2)+"\n"));
                start=i;
            }
            result.Add(new Record("EOF",""));return result;
        }
        static string Frame(Sign s,string name){
            using(var input=typeof(Sign).Assembly.GetManifestResourceStream("XYDSignTool.Rail.Frame"+s.Appearance+".gz"))
            using(var zip=new GZipStream(input,CompressionMode.Decompress))
            using(var r=new StreamReader(zip)){
                double w=s.Size[0],h=s.Size[1],k=h/w;
                var values=new Dictionary<string,string>{{"W",Sign.F(w)},{"H",Sign.F(h)},{"X",Sign.F(w/2)},{"Y",Sign.F(h/2)},
                    {"clip",Sign.F(.5-k)},{"k0",Sign.F(k)},{"d0","0"},{"r0","0.003"},{"t0",Sign.F(h-.003)},
                    {"name",name},{"cn",s.Cn},{"en",s.En},{"guid",Guid.NewGuid().ToString("B").ToUpperInvariant()}};
                return Regex.Replace(r.ReadToEnd(),"@([a-zA-Z0-9]+)@",m=>values[m.Groups[1].Value]);
            }
        }
        readonly List<Record> records;
        readonly Sign sign;
        readonly string owner;
        readonly List<Record> content;
        readonly Record vis;
        readonly int end;
        int next,ordinal;
        readonly List<Record> extra=new List<Record>();
        readonly List<string> payload=new List<string>();

        StudioDxf(Sign s,string name,string path){
            sign=s;string raw;
            if(s.Standalone)raw=Frame(s,name);
            else{Native.BuildBase(s,name,path);raw=File.ReadAllText(path);}
            records=Parse(raw);
            int index=records.FindIndex(r=>r.Type=="BLOCK"&&r.Get(2)==name);
            if(index<0)throw new InvalidDataException("动态模板图块缺失。");
            end=records.FindIndex(index,r=>r.Type=="ENDBLK");owner=records[index].Get(330);
            content=records.GetRange(index+1,end-index-1);ordinal=content.Count;
            vis=records.Single(r=>r.Type=="BLOCKVISIBILITYPARAMETER");
            next=records.Where(r=>r.Type!="SECTION"&&r.Type!="ENDSEC"&&r.Body.Contains("  5\n"))
                .Select(r=>int.TryParse(r.Handle,NumberStyles.HexNumber,null,out int h)?h:0).Max()+32;
        }
        string Entity(string type,string body,bool hidden,bool scale=true){
            string h=(next++).ToString("X");
            extra.Add(new Record(type,T(5,h)+T(330,owner)+T(100,"AcDbEntity")+T(8,0)+(hidden?T(60,1):"")+body+
                T(1001,"AcDbBlockRepETag")+T(1070,1)+T(1071,ordinal++)+T(1005,h)));
            if(scale)payload.Add(h);
            return h;
        }
        string Color(int rgb,bool background=false)=>sign.Tint||(!background&&(rgb>>16)>=185&&((rgb>>8)&255)<85&&(rgb&255)<80)?T(420,rgb&0xffffff):T(62,0);
        IEnumerable<string> Draw(Placed c,bool hidden){
            if(c.Index>=0&&!sign.Outlined(c.Index)){
                c.Point(0,0,out double x,out double y);var tag=sign.Map[c.Index][1];
                Studio.Check(c.Text,tag,240);
                yield return Entity("ATTDEF",Color(c.Paint(c.Part.Color))+T(100,"AcDbText")+XY(x,y)+T(30,0)+T(40,c.Cap)+T(1,c.Text)+
                    T(41,c.WidthFactor)+T(50,c.Angle*180/Math.PI)+T(7,c.Part.Type==PartType.Chinese?Sign.Chinese:Sign.English)+
                    T(100,"AcDbAttributeDefinition")+T(280,0)+T(3,tag)+T(2,tag)+T(70,c.Composed?9:8)+T(280,1),hidden);
                if(!c.Composed)yield break;
            }
            foreach(var ink in c.Ink){
                if(!sign.Tint&&c.Part.Type==PartType.Background)continue;
                var rings=ink.Paths.Where(x=>x.Length>=(ink.Fill?6:4)).ToList();
                if(rings.Count==0)continue;
                var body=new StringBuilder();
                string color=Color(c.Paint(ink.Color),c.Part.Type==PartType.Background);
                if(ink.Fill)body.Append(color+T(100,"AcDbHatch")+XY(0,0)+T(30,0)+T(210,0)+T(220,0)+T(230,1)+T(2,"SOLID")+T(70,1)+T(71,0)+T(91,rings.Count));
                foreach(var pts in rings){
                    if(ink.Fill)body.Append(T(92,2)+T(72,0)+T(73,1)+T(93,pts.Length/2));
                    else body.Append(color+T(100,"AcDbPolyline")+T(90,pts.Length/2)+T(70,ink.Closed?1:0)+T(43,ink.Stroke*c.H/c.Part.H));
                    for(int k=0;k<pts.Length;k+=2){
                        c.Point(pts[k],pts[k+1],out double x,out double y);body.Append(XY(x,y));
                    }
                    if(ink.Fill)body.Append(T(97,0));
                    else{yield return Entity("LWPOLYLINE",body.ToString(),hidden);body.Clear();}
                }
                if(ink.Fill)yield return Entity("HATCH",body+T(75,0)+T(76,1)+T(98,0),hidden);
            }
        }
        static void Attach(Record action,List<string> handles){
            if(handles.Count==0)return;
            action.Body=Regex.Replace(action.Body,@"(?m)^ 71\n(\d+)\n((?:330\n[^\n]+\n)*)",
                m=>T(71,int.Parse(m.Groups[1].Value)+handles.Count)+m.Groups[2].Value+Many(330,handles));
        }
        // The native rectangles of a split, rounded or borderless sign may have
        // different corner indices. Give added layouts their own centre-based frame.
        void Stretch(string handle,bool solid,bool top=true,bool bottom=true,bool left=true,bool right=true){
            foreach(bool horizontal in new[]{true,false}){
                var axis=records.First(r=>r.Type=="BLOCKLINEARPARAMETER"&&r.Get(300)==Sign.Props[horizontal?0:1]);
                string param=axis.Get(90);
                foreach(bool far in new[]{true,false}){
                    if(!(horizontal?(far?right:left):(far?top:bottom)))continue;
                    var act=records.First(r=>r.Type=="BLOCKSTRETCHACTION"&&r.Get(92)==param&&r.Get(301)==(far?"EndXDelta":"BaseXDelta")&&r.Get(140)!="0");
                    Attach(act,new List<string>{handle});
                    int[] corners=horizontal?(far?new[]{1,2}:new[]{0,3}):(far?new[]{2,3}:new[]{0,1});
                    string add=T(331,handle)+T(74,2)+string.Concat(corners.Select(n=>T(94,solid&&n>=2?5-n:n)));
                    act.Body=Regex.Replace(act.Body,@"(?m)^ 73\n(\d+)\n",m=>T(73,int.Parse(m.Groups[1].Value)+1)+add);
                }
            }
        }
        // Use the source visibility state's frame and its own parameter list.
        // Native actions keep working even if XYD is absent in the receiving CAD.
        void AddEditedState(Plate p,int page,StringBuilder states){
            var meta=p.Sections;
            int begin=vis.Offset(303,meta.Page),finish=vis.Offset(303,meta.Page+1);
            if(begin==finish)throw new InvalidDataException("缺少原始动态状态，保留原标识。");
            var native=new Record("",vis.Body.Substring(begin,finish-begin));
            var visible=new HashSet<string>(native.Many(332));
            var source=content.Where(r=>visible.Contains(r.Handle)).ToList();
            bool Control(Record r)=>r.Type=="ATTDEF"&&(Sign.Tags.Contains(r.Get(2))||r.Get(2)==Sign.SeparateTag);
            var graphics=source.Where(r=>r.Type=="INSERT"||r.Type=="ATTDEF"&&!Control(r)).ToList();
            var ids=source.Except(graphics).Select(r=>r.Handle).ToList();
            var layout=StudioLayout.Compute(sign,p,p.W,p.H);
            foreach(var group in layout.Items.GroupBy(c=>meta.Area(c.Part))){
                var area=group.Key;
                var origin=graphics.FirstOrDefault(r=>r.Get(2)==area.Binding);
                if(origin==null){
                    var tags=sign.Indices.Where(i=>i<sign.BaseCount&&sign.Page(i)==meta.Page&&SectionLayout.Zone(sign.Map[i][0])==area.Id)
                        .Select(i=>sign.Map[i][1]).ToArray();
                    origin=graphics.FirstOrDefault(r=>tags.Contains(r.Get(2)))??graphics.FirstOrDefault();
                }
                var attach=new List<string>();
                foreach(var slot in group){
                    var part=slot.Part;
                    // Keep the original vector entities (including arcs) wherever possible.
                    if(part.NativeArt!=null&&!part.Added&&meta.Mode==Arrangement.Local&&!area.Arrange&&
                        !part.MirrorX&&!part.MirrorY&&slot.Angle==0&&Math.Abs(slot.X-part.X)<1e-6&&Math.Abs(slot.Y-part.Y)<1e-6){
                        var art=graphics.Where(r=>part.NativeArt.Contains(r.Get(2))&&!ids.Contains(r.Handle)).ToArray();
                        if(art.Length==part.NativeArt.Length){ids.AddRange(art.Select(r=>r.Handle));continue;}
                    }
                    slot.X=(slot.X-area.Dx)/area.Scale;slot.Y=(slot.Y-area.Dy)/area.Scale;
                    slot.Scale(1/area.Scale);
                    int start=payload.Count;
                    var handles=Draw(slot,true).ToList();
                    payload.RemoveRange(start,payload.Count-start);
                    ids.AddRange(handles);
                    attach.AddRange(handles);
                }
                if(origin!=null&&attach.Count>0){
                    foreach(var action in records.Where(r=>(r.Type=="BLOCKMOVEACTION"||r.Type=="BLOCKSCALEACTION")&&r.Many(330).Contains(origin.Handle)))
                        Attach(action,attach);
                }
            }
            var actions=native.Many(333);
            states.Append(T(303,page.ToString("00")+" "+p.Name)+T(94,ids.Count)+Many(332,ids)+T(95,actions.Length)+Many(333,actions));
        }
        void Expand(){
            int start=vis.Offset(303);
            var first=vis.Body.Substring(start,vis.Offset(303,1)-start);
            var initial=new Record("",first);
            var handles=new HashSet<string>(initial.Many(332));
            var baseSet=content.Where(r=>handles.Contains(r.Handle)).ToList();
            var frame=baseSet.FirstOrDefault(r=>r.Type=="LWPOLYLINE"&&r.Get(90)=="4");
            var bg=baseSet.FirstOrDefault(r=>r.Type=="SOLID");
            if(sign.Standalone&&(frame==null||sign.Tint&&bg==null))throw new InvalidDataException("动态图框缺少边界。");
            var shared=baseSet.Where(r=>sign.Standalone&&r==frame||r.Type=="WIPEOUT"||r.Type=="ATTDEF"&&(Sign.Tags.Contains(r.Get(2))||r.Get(2)==Sign.SeparateTag))
                .Select(r=>r.Handle).ToArray();
            var backgrounds=new List<string>();var states=new StringBuilder();
            double width=sign.Standalone?sign.Size[0]:double.Parse(Sign.Library[sign.Kind][2],CultureInfo.InvariantCulture);
            double height=sign.Standalone?sign.Size[1]:double.Parse(Sign.Library[sign.Kind][3],CultureInfo.InvariantCulture);
            int page=sign.Custom.Offset;
            if(!sign.Standalone&&sign.Custom.Plates.Any(p=>p.Sections?.Native!=true)){
                double x=width/2,y=height/2;
                string border=Entity("LWPOLYLINE",T(62,0)+T(100,"AcDbPolyline")+T(90,4)+T(70,1)+
                    XY(-x,-y)+XY(x,-y)+XY(x,y)+XY(-x,y),true,false);
                Stretch(border,false);shared=shared.Concat(new[]{border}).ToArray();
            }
            foreach(var p in sign.Custom.Plates){
                if(!sign.Standalone&&p.Sections?.Native==true){AddEditedState(p,++page,states);continue;}
                var ids=shared.ToList();bool hidden=page>0;
                if(sign.Tint){
                    if(!sign.Standalone){
                        double x=width/2,y=height/2;
                        string id=Entity("SOLID",T(420,p.Color&0xffffff)+T(100,"AcDbTrace")+XY(-x,-y)+T(30,0)+
                            T(11,x)+T(21,-y)+T(31,0)+T(12,-x)+T(22,y)+T(32,0)+T(13,x)+T(23,y)+T(33,0),true,false);
                        Stretch(id,true);ids.Add(id);
                    }else if(!hidden){bg.Body=Regex.Replace(bg.Body,@"(?m)^420\n\d+\n",T(420,p.Color&0xffffff));ids.Add(bg.Handle);}
                    else{
                        var body=bg.Body.Substring(bg.Body.IndexOf("100\nAcDbTrace",StringComparison.Ordinal)).Split(new[]{"1001\n"},StringSplitOptions.None)[0];
                        string id=Entity("SOLID",T(420,p.Color&0xffffff)+body,true,false);ids.Add(id);backgrounds.Add(id);
                    }
                }
                var layout=StudioLayout.Compute(sign,p,sign.Size[0],sign.Size[1]);
                if(p.Double&&(!p.Original||p.Standard)){
                    double x=width*.5,y=height*.5;
                    double pos=layout.DividerOffset;
                    string Rect(double x1,double y1,double x2,double y2,int color){
                        string h=Entity("SOLID",Color(color)+T(100,"AcDbTrace")+XY(x1,y1)+T(30,0)+
                            T(11,x2)+T(21,y1)+T(31,0)+T(12,x1)+T(22,y2)+T(32,0)+T(13,x2)+T(23,y2)+T(33,0),hidden,false);
                        ids.Add(h);return h;
                    }
                    if(sign.Tint&&p.Paper(1)!=p.Color){
                        if(p.Columns)Stretch(Rect(pos,-y,x,y,p.Paper(1)),true,left:false);
                        else Stretch(Rect(-x,-y,x,pos,p.Paper(1)),true,top:false);
                    }
                    if(p.Divider>0){
                        bool full=p.DividerLength==0;
                        double half=full?(p.Columns?y:x):p.RuleLength(sign.Size[p.Columns?1:0])*.5;
                        double u=pos-p.Divider*.5,v=pos+p.Divider*.5;
                        string rule=p.Columns?Rect(u,-half,v,half,p.RuleColor):Rect(-half,u,half,v,p.RuleColor);
                        if(full)Stretch(rule,true,p.Columns,p.Columns,!p.Columns,!p.Columns);
                    }
                }
                foreach(var c in layout.Items.OrderBy(x=>x.Part.Type==PartType.Background?0:1))ids.AddRange(Draw(c,hidden));
                states.Append(T(303,(++page).ToString("00")+" "+p.Name)+T(94,ids.Count)+Many(332,ids)+T(95,initial.Many(333).Length)+Many(333,initial.Many(333)));
            }
            string adjustment=records.FirstOrDefault(r=>r.Type=="BLOCKLINEARPARAMETER"&&r.Get(300)==Sign.Props[4])?.Get(90);
            bool linked=false;
            foreach(var a in records.Where(r=>r.Type=="BLOCKSCALEACTION")){
                if(sign.Standalone?a.Get(71)=="0":!linked&&a.Get(94)==adjustment&&
                   a.Val(1011)==0&&a.Val(1021)==0){
                    Attach(a,payload);linked=true;
                }
            }
            foreach(var a in records.Where(r=>r.Type=="BLOCKSTRETCHACTION"&&backgrounds.Count>0&&r.Many(331).Contains(bg.Handle))){
                Attach(a,backgrounds);
                var selection=Regex.Match(a.Body,@"(?m)^331\n"+bg.Handle+@"\n 74\n\d+\n((?: 94\n\d+\n)*)").Value;
                a.Body=Regex.Replace(a.Body,@"(?m)^ 73\n(\d+)\n",m=>T(73,int.Parse(m.Groups[1].Value)+backgrounds.Count)+
                    string.Concat(backgrounds.Select(h=>selection.Replace(T(331,bg.Handle),T(331,h)))));
            }
            var cut=vis.Body.IndexOf(" 93\n",vis.Body.IndexOf("AcDbBlockVisibilityParameter",StringComparison.Ordinal),StringComparison.Ordinal);
            var all=content.Concat(extra).Select(r=>r.Handle).ToArray();
            vis.Body=vis.Body.Substring(0,cut)+T(93,all.Length)+Many(331,all)+T(92,page)+
                (sign.Standalone?"":vis.Body.Substring(start))+states;
            records.InsertRange(end,extra);
            records[0].Body=Regex.Replace(records[0].Body,@"(?m)(\$HANDSEED\n  5\n)[^\n]+",m=>m.Groups[1].Value+(next+10).ToString("X"));
        }
        internal static void Build(Sign s,string name,string path){
            var builder=new StudioDxf(s,name,path);
            if(s.Custom!=null)builder.Expand();
            if(s.RoundCorners)builder.RoundFrames();
            File.WriteAllText(path,string.Concat(builder.records),new UTF8Encoding(false));
        }
    }
}
