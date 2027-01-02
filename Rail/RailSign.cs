using System;
using System.Linq;
using System.Text;
using System.Numerics;
using System.Runtime.InteropServices;
using System.IO;
using System.Collections.Generic;
using System.Globalization;
using Autodesk.AutoCAD.DatabaseServices;

namespace XYDSignTool.Rail
{
    internal static class Native
    {
        const string Lib = "XYDRail.dll";
        [DllImport("kernel32.dll", CharSet=CharSet.Unicode, SetLastError=true)]
        static extern IntPtr LoadLibrary(string path);
        [DllImport(Lib,ExactSpelling=true)] static extern IntPtr RailMap(int kind);
        [DllImport(Lib,ExactSpelling=true)] static extern IntPtr RailLayout(int kind);
        internal static string Layout(int kind)=>Marshal.PtrToStringUni(RailLayout(kind))??"";
        internal static HashSet<string> Arrows(int k){
            return new HashSet<string>(Marshal.PtrToStringUni(RailLayout(k)).Split('\n').Where(line=>line.StartsWith("D P"))
                .Select(line=>"XYD_RAIL_CDR_"+line.Split(' ')[1].Substring(1)),StringComparer.OrdinalIgnoreCase);
        }
        [DllImport(Lib,ExactSpelling=true,CharSet=CharSet.Unicode)]
        static extern IntPtr RailBuild(int kind,int tint,long mask,string name,string cn,string en,string words,string path);
        internal delegate void Ring(int count,IntPtr points);
        [DllImport(Lib,ExactSpelling=true,CharSet=CharSet.Unicode)]
        static extern IntPtr RailGlyph(string face,string text,int flags,Ring ring);

        static Native()
        {
            var path=Path.Combine(Path.GetDirectoryName(typeof(Native).Assembly.Location),Lib);
            if(LoadLibrary(path)==IntPtr.Zero) throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error(),path);
        }
        static void Check(IntPtr message)
        {
            if(message!=IntPtr.Zero) throw new InvalidOperationException(Marshal.PtrToStringUni(message));
        }
        [DllImport(Lib,ExactSpelling=true)] static extern IntPtr RailCatalog();
        [DllImport(Lib,ExactSpelling=true)] static extern IntPtr RailVariants();
        internal static string[][] Variants()=>Marshal.PtrToStringUni(RailVariants()).Split('\n').Select(l=>l.Split('|')).ToArray();
        internal static string[][] Catalog()=>Marshal.PtrToStringUni(RailCatalog()).Split('\n').Select(l=>l.Split('|')).ToArray();
        internal static string[][] Map(int k)
        {
            var data=Marshal.PtrToStringUni(RailMap(k));
            return string.IsNullOrEmpty(data)?new string[0][]:data.Split('\n').Select(l=>l.Split('|')).ToArray();
        }
        internal static void Build(Sign s,string name,string path)
        {
            // Terminate the last field too. A cleared number or floor suffix is a valid empty row.
            if(s.Custom!=null||s.RoundCorners){StudioDxf.Build(s,name,path);return;}
            BuildBase(s,name,path);
        }
        internal static void BuildBase(Sign s,string name,string path){
            Check(RailBuild(s.TemplateIndex,s.Appearance,(long)(s.Mask&long.MaxValue),name,s.Cn,s.En,string.Concat(s.Lines.Take(s.BaseCount).Select(line=>line+"\n"))+s.Options+"\n"+s.RouteLines,path));
        }
        internal static List<double[]> Rings(string family,string text,int flags=0)
        {
            var rings=new List<double[]>();
            Check(RailGlyph(family,text,flags,(n,p)=>{
                var xy=new double[2*n];Marshal.Copy(p,xy,0,xy.Length);rings.Add(xy);
            }));
            if(rings.Count==0)throw new InvalidOperationException("没有可转曲的轮廓");
            return rings;
        }
    }

    internal sealed partial class Sign
    {
        internal const string AppId="XYD_RAIL_V2";
        internal const string Chinese="铁路标识中文", English="铁路标识英文";
        internal const string DefaultCn="汉仪中黑简", DefaultEn="Arial", BusinessCn="幼圆";
        internal string TemplateCn=>(Kind==17||Kind==49)?BusinessCn:DefaultCn;
        internal static string Family(string name)
        {
            if(string.Equals(name,"HYZhongHeiJ",StringComparison.OrdinalIgnoreCase))return DefaultCn;
            if(string.Equals(name,"YouYuan",StringComparison.OrdinalIgnoreCase))return BusinessCn;
            if(string.Equals(name,"SimSun",StringComparison.OrdinalIgnoreCase))return "宋体";
            if(string.Equals(name,"SimHei",StringComparison.OrdinalIgnoreCase))return "黑体";
            if(string.Equals(name,"Microsoft YaHei",StringComparison.OrdinalIgnoreCase))return "微软雅黑";
            return name;
        }
        internal bool HasLive(bool english)=>Indices.Any(i=>!Outlined(i)&&Map[i][2].EndsWith(english?"1":"0"));
        internal bool ChangeFonts(string cn,string en,string source)
        {
            bool Matches(string face)=>source==null||string.Equals(Family(face),Family(source),StringComparison.OrdinalIgnoreCase);
            if(Custom!=null){
                bool changed=false;
                foreach(int i in Indices){
                    if(Outlined(i))continue;
                    bool english=Map[i][2].EndsWith("1");
                    string next=english?en:cn;
                    if(next==null||!Matches(Face(i))||Family(Face(i))==next)continue;
                    Frozen[i]=next;Styles.Remove(i);changed=true;
                }
                return changed;
            }
            bool changeCn=Matches(Cn)&&cn!=null&&Family(Cn)!=cn&&HasLive(false);
            bool changeEn=Matches(En)&&en!=null&&Family(En)!=en&&HasLive(true);
            if(!changeCn&&!changeEn)return false;
            foreach(int i in Indices.Where(Outlined))
                if(Frozen[i]==null)Frozen[i]=Map[i][2].EndsWith("1")?En:Cn;
            foreach(int i in Indices.Where(i=>!Outlined(i)))
                if(Map[i][2].EndsWith("1")?changeEn:changeCn){Frozen[i]=null;Styles.Remove(i);}
            if(changeCn)Cn=cn;
            if(changeEn)En=en;
            return true;
        }
        internal static readonly string[][] Library=Native.Catalog();
        internal static readonly string[] Names=Library.Select(r=>r[0]).ToArray();
        internal static readonly string[][] States=Library.Select(r=>r.Skip(6).ToArray()).ToArray();
        static readonly string[][] Modes=Library.Select(r=>r[1].Split('~')).ToArray();
        internal static int[] Kinds(int category)=>Enumerable.Range(0,Names.Length).Where(k=>Modes[k][1]==category.ToString()).ToArray();
        internal string Mode=>Standalone?"studio":Modes[Kind][0];
        internal bool Fixed=>Mode=="fixed";
        internal Proportions Ratios=new Proportions();
        internal double Radius=16;
        internal int WallColor=-1;
        internal string Options=>F(Radius)+" "+WallColor+" "+F(Mode=="wall"?Size[0]/Size[1]*.08:1)+" "+Ratios.Data+" "+F(Inset??-1);
        internal bool PlateSizes=>!Standalone&&Modes[Kind].Length>2&&Mode!="coach";
        internal bool Variable=>Custom!=null||PlateSizes||(!Previous&&(Kind==19||Kind==20||Kind==21||Kind==60));
        internal void ChangeState(int page)
        {
            if(State==page)return;
            if(StateSizes!=null){
                RememberSize();
                State=page;
                if(StateSizes.TryGetValue(page,out var saved))Size=(double[])saved.Clone();
                else{Size=InitialSize();DefaultDimensions();}
                return;
            }
            var before=(double[])Size.Clone();
            DefaultDimensions();
            var prior=Size;Size=(double[])before.Clone();
            State=page;
            if(Variable) {
                DefaultDimensions();
                for(int i=0;i<4;i++)if(Math.Abs(before[i]-prior[i])>.01)Size[i]=before[i];
            }
        }
        internal bool Screen=>Mode=="screen";
        internal int Appearance=>(Tint?1:0)+(Wipe?2:0);
        internal bool Wipe=true, Legacy;
        internal static readonly string[] Tags={"标识宽度","标识高度","动态屏宽度","动态屏高度","图文比例"};
        internal const string SeparateTag="独立状态编号";
        string SeparateValue=>Separate.IsZero?"0":string.Join(",",Enumerable.Range(0,Pages.Length).Where(Independent).Select(i=>(i+1).ToString("00")));
        internal static readonly string[] Props={"外框横向图长","外框纵向图长","屏幕横向图长","屏幕纵向图长","图文微调图长"};
        internal readonly int Kind;
        // Type 22 formerly allowed two numbers per side. Keep its four-state
        // definition outside the insertion catalog for lossless editing/export.
        static readonly string[] OldGuideStates={"左右单号","左右双号","左双号直行／右单号","左单号／右双号直行"};
        internal readonly bool OldGuide;
        internal int TemplateIndex=>OldGuide?Library.Length:Previous?int.Parse(Variants[Kind][0]):Kind;
        internal static string[] BasePages(int kind,bool old,bool previous)=>old?OldGuideStates:previous?Variants[kind][1].Split(','):States[kind];
        internal string[] Pages=>CustomPages??BasePages(Kind,OldGuide,Previous);
        internal readonly string[][] Map;
        internal string[] Text;
        internal string[] Frozen;
        internal double[] Size;
        internal BigInteger Mask,Separate;
        internal int State;
        internal string Cn=DefaultCn,En=DefaultEn;
        internal bool Tint;
        internal ObjectId Id,CoachContainer;
        internal BigInteger Full => (BigInteger.One<<Map.Length)-1;
        internal IEnumerable<int> Indices => Enumerable.Range(0,Map.Length);
        internal IEnumerable<int> Dims => Screen?new[]{0,1,2,3,4}:new[]{0,1,4};
        internal string Prop(int i) => Screen&&i<2?Props[i].Replace("外框","单牌"):Props[i];
        internal Sign(int k,bool oldGuide=false,bool previous=false)
        {
            if(k<0||k>=Library.Length)throw new InvalidDataException("未知的铁路标识类型");
            Kind=k; OldGuide=oldGuide;Previous=previous&&Variants[k][0]!="-1";
            if(!Previous&&!OldGuide)ReadRoutes(Variants[k][2]); Cn=TemplateCn; Map=Native.Map(TemplateIndex); Text=Map.Select(row=>row[3]).ToArray();
            Frozen=new string[Map.Length];
            Size=Library[k].Skip(2).Take(4).Select(v=>double.Parse(v,CultureInfo.InvariantCulture)).Concat(new[]{100d}).ToArray();
        }
        internal double[] InitialSize()=>Library[Kind].Skip(2).Take(4).Select(v=>double.Parse(v,CultureInfo.InvariantCulture)).Concat(new[]{100d}).ToArray();
        internal Dictionary<int,double[]> StateSizes;
        internal void RememberSize(){
            if(StateSizes!=null)StateSizes[State]=(double[])Size.Clone();
        }
        internal void DefaultDimensions()
        {
            if(CurrentPlate?.Sections?.Native==true){Size=(double[])CurrentPlate.Sections.Dimensions.Clone();return;}
            if(CurrentPlate!=null){Size[0]=CurrentPlate.W;Size[1]=CurrentPlate.H;return;}
            if(Custom!=null)Size[1]=double.Parse(Library[Kind][3],CultureInfo.InvariantCulture);
            if(PlateSizes){
                var pair=Modes[Kind][2].Split(',')[State].Split('x');
                Size[0]=int.Parse(pair[0]);Size[1]=int.Parse(pair[1]);return;
            }
            Size[0]=double.Parse(Library[Kind][2],CultureInfo.InvariantCulture);
            if(Kind==0&&State>=6||Kind==19&&(Previous?State==5||State==6:State==1))Size[0]=1500;
            if(Kind==60&&State==0)Size[0]=2000;
            if(Kind==21&&!Previous){
                Size[0]=State>=8?1500:800;
                Size[2]=State>=6?800:2200;
            }
            if(Kind==12&&State==1)Size[0]=1000;
            if(Kind==20&&State==1)Size[0]=800;
        }
        internal static string F(double d)=>d.ToString("0.########",CultureInfo.InvariantCulture);
        internal bool Outlined(int i)=>(Mask&(BigInteger.One<<i))!=0;
        internal int Page(int i)=>i>=BaseCount?FieldPages[i-BaseCount]:int.Parse(Map[i][0].Substring(0,2))-1;
        internal bool Independent(int page)=>(page<32||Custom!=null)&&(Separate&(BigInteger.One<<page))!=0;
        internal IEnumerable<int> Linked(int i)=>Indices.Where(j=>Map[i][2]==Map[j][2]&&
            (Page(i)==Page(j)||(!Independent(Page(j))&&!Independent(Page(i)))));
        internal void Edit(int i,string value,bool curve,bool includeCurves=false)
        {
            bool optional=Map[i][1].Contains("括号")||Map[i][1].Contains("编号")&&Indices.Any(j=>Page(j)==Page(i)&&Map[j][1].EndsWith("中文")&&Map[j][0]==Map[i][0]);
            if(optional&&string.IsNullOrWhiteSpace(value))value="";
            if(!optional&&string.IsNullOrWhiteSpace(value)||value.Length>240||value.Any(char.IsControl))
                throw new ArgumentException("文字须为 1 至 240 个可打印字符");
            foreach(int j in Linked(i)) {
                if(Outlined(j)&&!includeCurves)continue;
                Text[j]=value;
                if(curve)Mask|=BigInteger.One<<j;
            }
        }
        internal void Sync(int page,bool independent)
        {
            if(Custom==null&&page>=32)return;
            if(independent){Separate|=BigInteger.One<<page;return;}
            Separate&=~(BigInteger.One<<page);
            foreach(int i in Indices.Where(i=>Page(i)==page&&!Outlined(i))) {
                int j=Linked(i).Where(n=>Page(n)!=page).DefaultIfEmpty(-1).First();
                if(j>=0)
                    Edit(i,Text[j],Outlined(j));
            }
        }
        internal void Validate()
        {
            Ratios.Check();
            CheckRadii(CornerRadii,Mode=="split"?Size[0]/2:Size[0],Size[1]);
            if(Screen)CheckRadii(CornerRadii,Size[2],Size[3]);
            if(Inset.HasValue&&!(Inset>=0&&Inset<=100))throw new ArgumentException("边距系数应为 0 到 100。");
            foreach(int i in Dims){
                double min=i==4?1:Standalone||PlateSizes?20:i%2==1?80:100;
                if(Mode=="floor"&&i<2)min=i==0?750:1250;
                if(Mode=="split"&&i==0)min=200;
                if(Mode=="gate"&&i==0)min=Kind==1?500:510;
                if(!(Size[i]>=min && Size[i]<=10000000))
                    throw new ArgumentException(Tags[i]+" 最小值 "+min);
            }
        }
        // Only the definition geometry affects sharing. Transform and independent flags belong to the instance.
        internal IEnumerable<string> Lines=>Indices.Select(i=>Text[i]+(Outlined(i)||Frozen[i]!=null?"\t"+(Frozen[i]??(Map[i][2].EndsWith("1")?En:Cn)):""));
        internal string Key=>(Mode=="coach"&&!RoundCorners&&!Inset.HasValue&&Size[4]<=100?"":"R5/"+FrameKey+"/"+Ratios.Data+"\n")+StudioKey+LayoutVersion+StoredKey+(Mode=="round"||Mode=="wall"?"\n"+Options:"");
        string StoredKey=>string.Join("\n",new[]{Kind.ToString(),(4+Appearance).ToString(),Mask.ToString(),Cn,En}.Concat(Lines));
        internal string Signature {
            get {
                using(var hash=System.Security.Cryptography.SHA256.Create())
                    return Convert.ToBase64String(hash.ComputeHash(Encoding.UTF8.GetBytes(DefinitionKey)));
            }
        }
        // A new geometry signature upgrades old definitions only on explicit refresh.
        internal bool RevisedLayout=>Kind!=57&&Kind!=18&&Kind!=25;
        internal bool CorrectCaptions(){
            if(Kind!=30&&Kind!=50)return false;
            bool changed=false;
            foreach(int i in Indices.Where(i=>!Outlined(i))){
                bool previous=Kind==30?Text[i]=="Reatrooms":Text[i]=="Bewareo Of Gap"||Text[i]=="Mind the Gap";
                if(!previous||Map[i][3]!=(Kind==30?"Restrooms":"Beware of Gap"))continue;
                Text[i]=Map[i][3];changed=true;
            }
            return changed;
        }
        internal bool RedUpgrade=>!Tint&&(Kind==23||Kind==24);
        // Refresh instances that may have cached the former left-aligned definition.
        bool IconEdgeLayout=>Kind==1||Kind==3||Kind==4||Kind==5||Kind==19||Kind==23||
            (!Previous&&!OldGuide&&(Kind==22||Kind==58||Kind==59||Kind==60));
        string DefinitionKey=>IconEdgeLayout?"iconEdge1\n"+Key:(Kind==22&&!OldGuide)||Kind==49||Kind==50?"guide1\n"+Key:
            RevisedLayout?"flow2\n"+Key:Key;
        internal static string Metadata(DBObject obj)
        {
            using(var data=obj.GetXDataForApplication(AppId))
                return data==null?null:string.Concat(data.AsArray().Skip(1).Select(v=>(string)v.Value));
        }
        internal static void Mark(DBObject obj,string content)
        {
            using(var data=new ResultBuffer(new TypedValue(1001,AppId))){
                for(int i=0;i<content.Length;i+=220)data.Add(new TypedValue(1000,content.Substring(i,Math.Min(220,content.Length-i))));
                obj.XData=data;
            }
        }
        internal string Encode()
        {
            string encoded=Convert.ToBase64String(Encoding.UTF8.GetBytes(StoredKey));
            if(encoded.Length>14600)throw new ArgumentException("这个标识的总文字过长");
            return unchecked((int)(uint)(Separate&uint.MaxValue))+"|"+string.Join(",",Size.Select(F))+"|"+encoded+"|"+State+"|"+F(Radius)+"|"+WallColor+
                (Previous||OldGuide?"":"|R3|"+RouteData+"|"+Ratios.Data)+FrameData;
        }
        internal void Save(BlockReference br)
        {
            Mark(br,Custom==null?Encode():StudioRecord.Key);
        }
        internal static Sign Read(BlockReference br)
        {
            if(br==null)return null;
            var meta=Metadata(br);if(meta==null)return null;
            return Decode(br,meta);
        }
        internal static Sign Decode(BlockReference br,string meta)
        {
            if(meta==StudioRecord.Key)return StudioRecord.Load(br);
            var items=meta.Split('|');
            string frame=items.Last().StartsWith("F1:")?items.Last():null;
            if(frame!=null)Array.Resize(ref items,items.Length-1);
            var fields=Encoding.UTF8.GetString(Convert.FromBase64String(items[2])).Split('\n');
            int kind=int.Parse(fields[0]);
            var s=new Sign(kind,kind==22&&fields.Length==5+32,items.Length<7){Id=br.ObjectId,Tint=(int.Parse(fields[1])&1)!=0,Legacy=int.Parse(fields[1])<4,Wipe=int.Parse(fields[1])<4||(int.Parse(fields[1])&2)!=0,Mask=long.Parse(fields[2]),Cn=fields[3],En=fields[4],
                Text=fields.Skip(5).ToArray(),Separate=int.Parse(items[0]),Size=items[1].Split(',').Select(v=>double.Parse(v,CultureInfo.InvariantCulture)).ToArray()};
            if(frame!=null)s.ReadFrame(frame);
            if(items.Length>=7){
                if(items[6]!="R3"||items.Length<8||items.Length>9)throw new InvalidDataException("需要更新版本的铁路标识插件");
                s.ReadRoutes(items[7]);
                if(items.Length==9)s.Ratios=Proportions.Parse(items[8]);
            }
            if(items.Length>=6){
                s.State=int.Parse(items[3]);s.Radius=double.Parse(items[4],CultureInfo.InvariantCulture);s.WallColor=int.Parse(items[5]);
            }
            // Earlier DWGs contain only the original visibility states. Append new
            // slots from a linked state, including its outline flag and frozen font.
            if(kind==19&&s.Text.Length==14&&s.Map.Length==16||(kind==13||kind==14)&&s.Text.Length==4&&s.Map.Length>4){
                int oldCount=s.Text.Length;
                bool allOutlined=oldCount>0&&s.Mask==(1L<<oldCount)-1;
                Array.Resize(ref s.Text,s.Map.Length);
                for(int i=oldCount;i<s.Map.Length;i++){
                    int source=s.Linked(i).Where(j=>j<oldCount).DefaultIfEmpty(-1).First();
                    s.Text[i]=source>=0?s.Text[source]:s.Map[i][3];
                    if(allOutlined||source>=0&&s.Outlined(source))s.Mask|=1L<<i;
                }
                s.Legacy=true;
            }
            if(s.Text.Length!=s.Map.Length)throw new InvalidDataException("铁路标识文字数量与当前模板不符，请检查插件版本。");
            foreach(var i in s.Indices){
                int k=s.Text[i].IndexOf('\t');
                if(k>=0){s.Frozen[i]=s.Text[i].Substring(k+1);s.Text[i]=s.Text[i].Substring(0,k);}
            }
            return s;
        }
        internal void Parameters(BlockReference br,bool write)
        {
            if(!br.IsDynamicBlock)throw new InvalidOperationException("标识动态定义丢失");
            double f=Math.Abs(br.ScaleFactors.X);
            foreach(DynamicBlockReferenceProperty p in br.DynamicBlockReferencePropertyCollection){
                if(!p.Show&&!p.PropertyName.StartsWith("单牌"))continue;
                if(p.PropertyName=="标识状态") {
                    var opts=p.GetAllowedValues();
                    if(write) { if(!Equals(p.Value,opts[State]))p.Value=opts[State]; }
                    else State=Array.IndexOf(opts,p.Value);
                }
                foreach(int i in Dims)if(p.PropertyName==Prop(i)) {
                    if(write){
                        double delta=f*Size[i]-(double)p.Value;
                        if(Math.Abs(delta)<1e-7)continue;
                        if(Screen&&i<2&&!p.Show){
                            var handles=br.DynamicBlockReferencePropertyCollection.Cast<DynamicBlockReferenceProperty>()
                                .Where(v=>v.PropertyName.EndsWith(i==0?"牌宽夹点":"牌高夹点"))
                                .OrderByDescending(v=>(double)v.Value).ToArray();
                            if(handles.Length!=2)throw new InvalidOperationException("静态牌夹点缺失");
                            double step=Math.Max(delta,f-(double)handles[0].Value);
                            handles[0].Value=(double)handles[0].Value+step;
                            if(Math.Abs(step-delta)>1e-7)handles[1].Value=(double)handles[1].Value+delta-step;
                        }else p.Value=f*Size[i];
                    }
                    else Size[i]=Math.Round((double)p.Value/f,8);
                }
            }
        }
        internal static Dictionary<string,AttributeReference> Attributes(Transaction tr,BlockReference br)
        {
            var dict=new Dictionary<string,AttributeReference>();
            foreach(ObjectId id in br.AttributeCollection){
                var a=(AttributeReference)tr.GetObject(id,OpenMode.ForRead);dict[a.Tag]=a;
            }
            return dict;
        }
        // A changed attribute wins over the stored snapshot. Otherwise read the native grip, in local units.
        internal bool Reconcile(Transaction tr,BlockReference br,out bool rebuild)
        {
            var attrs=Attributes(tr,br);
            var before=(double[])Size.Clone();
            int previous=State;string oldFrame=FrameKey;
            Parameters(br,false);
            bool write=false;
            if(Variable&&State!=previous){
                int page=State;State=previous;
                if(StateSizes!=null)Size=(double[])before.Clone();
                ChangeState(page);write=true;
            }
            foreach(int i in Dims) {
                if(!attrs.TryGetValue(Tags[i],out var at))continue;
                if(at.TextString!=F(before[i])) {
                    if(!double.TryParse(at.TextString,NumberStyles.Float,CultureInfo.InvariantCulture,out double value))
                        throw new ArgumentException(Tags[i]+" 请输入有效数值");
                    Size[i]=value;write=true;
                }
            }
            var original=(string[])Text.Clone();
            if(attrs.TryGetValue(SeparateTag,out var index)&&index.TextString!=SeparateValue){
                BigInteger bits=0;
                foreach(var word in index.TextString.Split(new[]{',','，',' '},StringSplitOptions.RemoveEmptyEntries)){
                    if(!int.TryParse(word,out int n)||n<0||n>Pages.Length)
                        throw new ArgumentException("独立状态编号请填写 0 或用逗号分隔的状态序号");
                    if(n>0)bits|=BigInteger.One<<(n-1);
                }
                for(int page=0;page<Pages.Length;page++)if((bits&(BigInteger.One<<page))!=0)Sync(page,true);
                for(int page=0;page<Pages.Length;page++)if((bits&(BigInteger.One<<page))==0&&Independent(page))Sync(page,false);
                write=true;
            }
            rebuild=FrameKey!=oldFrame||!original.SequenceEqual(Text);
            foreach(int i in Indices)if(attrs.TryGetValue(Map[i][1],out var a)&&original[i]!=a.TextString){
                Edit(i,a.TextString,false);rebuild=true;
            }
            if(Mode=="wall"&&(Math.Abs(Size[0]-before[0])>.001||Math.Abs(Size[1]-before[1])>.001))rebuild=true;
            if(Fixed&&(Size[0]!=2000||Size[1]!=400)){DefaultDimensions();write=true;}
            Validate();
            if(write){Drawing.Write(br);Parameters(br,true);}
            if(Custom!=null&&(Size[0]!=before[0]||Size[1]!=before[1]))rebuild=true;
            return write||rebuild||!before.SequenceEqual(Size);
        }
        internal void Update(Transaction tr,BlockReference br)
        {
            if(!br.IsWriteEnabled)br.UpgradeOpen();
            var attrs=Attributes(tr,br);
            if(attrs.TryGetValue(SeparateTag,out var extra)&&extra.TextString!=SeparateValue){
                if(!extra.IsWriteEnabled)extra.UpgradeOpen();extra.TextString=SeparateValue;
            }
            foreach(int i in Dims)if(attrs.TryGetValue(Tags[i],out var a)&&a.TextString!=F(Size[i])){
                if(!a.IsWriteEnabled)a.UpgradeOpen();a.TextString=F(Size[i]);
            }
            Save(br);
            Recovery.Capture(tr,br,this);
            Recovery.Save(tr,br,this);
        }
    }
}
