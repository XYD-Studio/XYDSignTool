using System;
using System.Linq;
using System.Text;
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
        internal static string[][] Catalog()=>Marshal.PtrToStringUni(RailCatalog()).Split('\n').Select(l=>l.Split('|')).ToArray();
        internal static string[][] Map(int k)
        {
            return Marshal.PtrToStringUni(RailMap(k)).Split('\n').Select(l=>l.Split('|')).ToArray();
        }
        internal static void Build(Sign s,string name,string path)
        {
            // Terminate the last field too. A cleared number or floor suffix is a valid empty row.
            Check(RailBuild(s.Kind,s.Appearance,s.Mask,name,s.Cn,s.En,string.Join("\n",s.Lines)+"\n",path));
        }
        internal static List<double[]> Rings(string family,string text,int flags)
        {
            var rings=new List<double[]>();
            Check(RailGlyph(family,text,flags,(n,p)=>{
                var xy=new double[2*n];Marshal.Copy(p,xy,0,xy.Length);rings.Add(xy);
            }));
            if(rings.Count==0)throw new InvalidOperationException("没有可转曲的轮廓");
            return rings;
        }
    }

    internal sealed class Sign
    {
        internal const string AppId="XYD_RAIL_V2";
        internal const string Chinese="铁路标识中文", English="铁路标识英文";
        internal const string DefaultCn="汉仪中黑简", DefaultEn="Arial";
        internal static readonly string[][] Library=Native.Catalog();
        internal static readonly string[] Names=Library.Select(r=>r[0]).ToArray();
        internal static readonly string[][] States=Library.Select(r=>r.Skip(6).ToArray()).ToArray();
        internal string Mode=>Library[Kind][1];
        internal bool Screen=>Mode=="screen";
        internal int Appearance=>(Tint?1:0)+(Wipe?2:0);
        internal bool Wipe=true, Legacy;
        internal static readonly string[] Tags={"标识宽度","标识高度","动态屏宽度","动态屏高度","图文比例"};
        internal const string SeparateTag="独立状态编号";
        string SeparateValue=>Separate==0?"0":string.Join(",",Enumerable.Range(0,States[Kind].Length).Where(Independent).Select(i=>(i+1).ToString("00")));
        internal static readonly string[] Props={"外框横向图长","外框纵向图长","屏幕横向图长","屏幕纵向图长","图文微调图长"};
        internal readonly int Kind;
        internal readonly string[][] Map;
        internal string[] Text;
        internal string[] Frozen;
        internal double[] Size;
        internal long Mask;
        internal int Separate, State;
        internal string Cn=DefaultCn,En=DefaultEn;
        internal bool Tint;
        internal ObjectId Id;
        internal long Full => (1L<<Map.Length)-1;
        internal IEnumerable<int> Indices => Enumerable.Range(0,Map.Length);
        internal IEnumerable<int> Dims => Screen?new[]{0,1,2,3,4}:new[]{0,1,4};
        internal string Prop(int i) => Screen&&i<2?Props[i].Replace("外框","单牌"):Props[i];
        internal Sign(int k)
        {
            Kind=k; Map=Native.Map(k); Text=Map.Select(row=>row[3]).ToArray();
            Frozen=new string[Map.Length];
            Size=Library[k].Skip(2).Take(4).Select(v=>double.Parse(v,CultureInfo.InvariantCulture)).Concat(new[]{100d}).ToArray();
        }
        internal void DefaultDimensions()
        {
            Size[0]=double.Parse(Library[Kind][2],CultureInfo.InvariantCulture);
            if(Kind==0&&State>=6||Kind==19&&State>=5)Size[0]=1500;
            if(Kind==12&&State==1)Size[0]=1000;
            if(Kind==20&&State==1)Size[0]=800;
        }
        internal static string F(double d)=>d.ToString("0.########",CultureInfo.InvariantCulture);
        internal bool Outlined(int i)=>(Mask&(1L<<i))!=0;
        internal int Page(int i)=>int.Parse(Map[i][0].Substring(0,2))-1;
        internal bool Independent(int page)=>(Separate&(1<<page))!=0;
        internal IEnumerable<int> Linked(int i)=>Indices.Where(j=>Map[i][2]==Map[j][2]&&
            (Page(i)==Page(j)||(!Independent(Page(j))&&!Independent(Page(i)))));
        internal void Edit(int i,string value,bool curve)
        {
            bool optional=Map[i][1].Contains("括号")||Map[i][1].Contains("编号")&&Indices.Any(j=>Page(j)==Page(i)&&Map[j][1].EndsWith("中文")&&Map[j][0]==Map[i][0]);
            if(optional&&string.IsNullOrWhiteSpace(value))value="";
            if(!optional&&string.IsNullOrWhiteSpace(value)||value.Length>240||value.Any(char.IsControl))
                throw new ArgumentException("文字须为 1 至 240 个可打印字符");
            foreach(int j in Linked(i)) {
                if(Outlined(j))continue;
                Text[j]=value;
                if(curve)Mask|=1L<<j;
            }
        }
        internal void Sync(int page,bool independent)
        {
            if(independent){Separate|=1<<page;return;}
            Separate&=~(1<<page);
            foreach(int i in Indices.Where(i=>Page(i)==page&&!Outlined(i))) {
                int j=Linked(i).Where(n=>Page(n)!=page).DefaultIfEmpty(-1).First();
                if(j>=0)
                    Edit(i,Text[j],Outlined(j));
            }
        }
        internal void Validate()
        {
            foreach(int i in Dims){
                double min=i==4?1:i%2==1?80:100;
                if(Mode=="floor"&&i<2)min=i==0?750:1250;
                if(Mode=="split"&&i==0)min=200;
                if(Mode=="gate"&&i==0)min=Kind==1?500:510;
                if(!(Size[i]>=min && Size[i]<=(i==4?100:10000000)))
                    throw new ArgumentException(Tags[i]+" 最小值 "+min+(i==4?"，最大值 100":""));
            }
        }
        // Only the definition geometry affects sharing. Transform and independent flags belong to the instance.
        internal IEnumerable<string> Lines=>Indices.Select(i=>Text[i]+(Outlined(i)?"\t"+(Frozen[i]??(Map[i][2].EndsWith("1")?En:Cn)):""));
        internal string Key=>string.Join("\n",new[]{Kind.ToString(),(4+Appearance).ToString(),Mask.ToString(),Cn,En}.Concat(Lines));
        internal string Signature {
            get {
                using(var hash=System.Security.Cryptography.SHA256.Create())
                    return Convert.ToBase64String(hash.ComputeHash(Encoding.UTF8.GetBytes(Key)));
            }
        }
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
        internal void Save(BlockReference br)
        {
            string encoded=Convert.ToBase64String(Encoding.UTF8.GetBytes(Key));
            if(encoded.Length>14600)throw new ArgumentException("这个标识的总文字过长");
            Mark(br,Separate+"|"+string.Join(",",Size.Select(F))+"|"+encoded);
        }
        internal static Sign Read(BlockReference br)
        {
            if(br==null)return null;
            var meta=Metadata(br);if(meta==null)return null;
            var items=meta.Split('|');
            var fields=Encoding.UTF8.GetString(Convert.FromBase64String(items[2])).Split('\n');
            var s=new Sign(int.Parse(fields[0])){Id=br.ObjectId,Tint=(int.Parse(fields[1])&1)!=0,Legacy=int.Parse(fields[1])<4,Wipe=int.Parse(fields[1])<4||(int.Parse(fields[1])&2)!=0,Mask=long.Parse(fields[2]),Cn=fields[3],En=fields[4],
                Text=fields.Skip(5).ToArray(),Separate=int.Parse(items[0]),Size=items[1].Split(',').Select(v=>double.Parse(v,CultureInfo.InvariantCulture)).ToArray()};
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
            Parameters(br,false);
            bool write=false;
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
                int bits=0;
                foreach(var word in index.TextString.Split(new[]{',','，',' '},StringSplitOptions.RemoveEmptyEntries)){
                    if(!int.TryParse(word,out int n)||n<0||n>States[Kind].Length)
                        throw new ArgumentException("独立状态编号请填写 0 或用逗号分隔的状态序号");
                    if(n>0)bits|=1<<(n-1);
                }
                for(int page=0;page<States[Kind].Length;page++)if((bits&(1<<page))!=0)Sync(page,true);
                for(int page=0;page<States[Kind].Length;page++)if((bits&(1<<page))==0&&Independent(page))Sync(page,false);
                write=true;
            }
            rebuild=!original.SequenceEqual(Text);
            foreach(int i in Indices)if(attrs.TryGetValue(Map[i][1],out var a)&&original[i]!=a.TextString){
                Edit(i,a.TextString,false);rebuild=true;
            }
            Validate();
            if(write){Drawing.Write(br);Parameters(br,true);}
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
        }
    }
}
