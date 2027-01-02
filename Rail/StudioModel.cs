using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Runtime.Serialization;
using System.Security.Cryptography;
using System.Xml;

namespace XYDSignTool.Rail
{
    // One data contract for library, document snapshot and drafts. No CAD/COM objects.
    // Positions are relative to the centre of the plate in millimetres, Y points up.
    [Serializable]
    internal sealed class InkPath
    {
        public int Color=0xffffff;
        public bool Closed=true, Fill=true;
        public double Stroke;
        public List<double[]> Paths=new List<double[]>();
    }

    internal enum PartType { Arrow, Icon, Chinese, English, Number, Fixed, Background }
    internal enum PairAlignment { Auto, Start, Center, End }

    [Serializable]
    internal sealed class Part
    {
        public string Id=Studio.Id(), Value="", Font="", Link="", Name="";
        [OptionalField] public int Anchor; // 0 inherits row, 1 left, 2 right, 3 centre
        [OptionalField] public bool MirrorX,MirrorY;
        // The Chinese component owns the alignment of its adjacent English caption.
        [OptionalField] public PairAlignment PairAlign;
        public PartType Type;
        public bool Rotate, Locked, Hidden;
        public double X,Y,W,H,Angle;
        public int Row, Group, Zone, Color=0xffffff;
        [OptionalField] public int LocalRow, SourceSlot;
        [OptionalField] public string[] NativeArt;
        [OptionalField] public string InkText,InkFont;
        [OptionalField] public bool Added;
        public List<InkPath> Art=new List<InkPath>();
        internal bool IsText=>Type==PartType.Chinese||Type==PartType.English||Type==PartType.Number;
        internal bool IsArt=>Type==PartType.Arrow||Type==PartType.Icon;
        internal string Label=>new[]{"箭头","图标","中文","英文","大数字","固定图形","底色"}[(int)Type];
        public override string ToString()=>Label+"  "+(IsText?Value:Name)+(Locked?"  🔒":"");
        internal Part Copy(){var p=Studio.Clone(this);p.Id=Studio.Id();return p;}
    }

    internal enum PlateFlow { Horizontal, Stack, ChineseLeft, ChineseRight }

    [Serializable]
    internal sealed class Plate
    {
        public string Id=Studio.Id(), Name="标准版", Source="";
        public int Page=1, Color=0x00796c;
        public double W=3000,H=800,A=500,Ratio=.8,Gap=.15,Space=.25,Margin=.15,RowGap=.15;
        public bool Double,Right,LowerRight,Original,Independent;
        [OptionalField] public SectionLayout Sections;
        [OptionalField] public double[] Corners;
        [OptionalField] public List<double[]> FrameStripes;
        [OptionalField] public bool Columns;
        [OptionalField] public PlateFlow Flow;
        internal bool Vertical=>Flow!=PlateFlow.Horizontal;
        internal bool VerticalText=>Flow==PlateFlow.ChineseLeft||Flow==PlateFlow.ChineseRight;
        [OptionalField] public bool Center,Standard;
        [OptionalField] public int? LowerColor;
        [OptionalField] public double Divider;
        [OptionalField] public double DividerLength; // millimetres, zero spans the entire plate
        internal double RuleLength(double width)=>DividerLength>0?Math.Min(width,DividerLength):width;
        internal int RuleColor=>Color==0xffffff||Paper(1)==0xffffff?0:0xffffff;
        [OptionalField] public Proportions Ratios;
        internal int Paper(int row)=>row==1&&Double?LowerColor??Color:Color;
        internal Proportions Spec=>Ratios??new Proportions();
        internal bool RightOf(Part q)=>q.Anchor==2||q.Anchor==0&&(q.Row==0?Right:LowerRight);
        internal PairAlignment Alignment(Part cn,bool right)=>cn.PairAlign!=PairAlignment.Auto?cn.PairAlign:
            Vertical?PairAlignment.Center:right?PairAlignment.End:PairAlignment.Start;
        public List<Part> Parts=new List<Part>();
        public override string ToString()=>Name;
        internal void Validate(){
            Studio.Check(Name,"状态名");Sign.CheckRadii(Corners,W,H);
            if(!Original||Standard)Spec.Check();
            if(!Enum.IsDefined(typeof(PlateFlow),Flow))throw new ArgumentException("请选择排版方向。");
            if(!(Divider>=0&&Divider<(Columns?W:H)))throw new ArgumentException("分隔线过宽。");
            if(!(DividerLength>=0&&DividerLength<=1e7))throw new ArgumentException("请检查分隔线长度。");
            if(!(W>=20&&H>=20&&W<=1e7&&H<=1e7&&A>0&&A<=1e7&&Ratio>0&&Ratio<=10&&
                Gap>=0&&Space>=0&&Margin>=0&&RowGap>=0))throw new ArgumentException("请检查标识宽高、图标大小和间距。");
            if(Parts.Count==0||Parts.All(v=>v.Type==PartType.Background))throw new ArgumentException(Name+" 缺少指引内容。");
            if(Parts.Select(x=>x.Id).Distinct().Count()!=Parts.Count)throw new ArgumentException("组件编号重复。");
            foreach(var p in Parts){
                if(p.Row<0||p.Row>1||!Enum.IsDefined(typeof(PartType),p.Type))throw new InvalidDataException("组件类型或所在层无效。");
                if(!Enum.IsDefined(typeof(PairAlignment),p.PairAlign))throw new InvalidDataException("中英文对齐方式无效。");
                if(p.IsText){Studio.Check(p.Value,p.Label,240);if(p.Font!="")Studio.Check(p.Font,"字体");}
                else if(p.Art.Count==0||p.W<=0||p.H<=0)throw new ArgumentException(p.Label+" 没有有效轮廓。");
                foreach(var ink in p.Art)foreach(var xy in ink.Paths)
                    if(xy.Length<4||xy.Length%2!=0||xy.Any(d=>!(Math.Abs(d)<=1e8)))throw new InvalidDataException("路径坐标无效。");
            }
        }
    }

    [Serializable]
    internal sealed class RailTemplate
    {
        public string Id=Studio.Id(),Name="自由指引";
        public int Base=-1,Version=1;
        public bool Unlit;
        public List<Plate> Plates=new List<Plate>();
        public override string ToString()=>Name;
        [OptionalField] public bool OldGuide,Previous;
        internal int Offset=>Base<0?0:Sign.BasePages(Base,OldGuide,Previous).Length;
        internal void Validate(){
            Studio.Check(Name,"图块名");
            if(Name.IndexOfAny("<>/\\\":;?*|,=\u0060".ToCharArray())>=0)throw new ArgumentException("图块名含 CAD 不支持的符号。");
            if(Base< -1||Base>=Sign.Names.Length||Plates.Count==0)throw new InvalidDataException("图库条目缺少有效标识或状态。");
            var names=new HashSet<string>(Base<0?new string[0]:Sign.BasePages(Base,OldGuide,Previous),StringComparer.OrdinalIgnoreCase);
            foreach(var p in Plates){
                p.Validate();
                if(!names.Add(p.Name.Trim()))throw new ArgumentException(Name+" 中状态名重复："+p.Name);
            }
            if(Plates.Select(v=>v.Id).Distinct().Count()!=Plates.Count)throw new ArgumentException("状态编号重复。");
        }
        internal RailTemplate Snapshot(){
            var snap=Studio.Clone(this);
            foreach(var p in snap.Plates)p.Source="";
            return snap;
        }
    }

    [Serializable]
    internal sealed partial class StudioLibrary
    {
        public int Format=1;
        public List<RailTemplate> Templates=new List<RailTemplate>();
        public List<Part> Assets=new List<Part>();
        [NonSerialized] internal string Revision;
        internal static string FileName=>Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "XYDSignTool","Rail","我的铁路图库.xydrail");
        internal static StudioLibrary Open(string path=null){
            path=path??Selected(false);
            if(!File.Exists(path))return new StudioLibrary{Location=path};
            var bytes=File.ReadAllBytes(path);
            var lib=Studio.Read<StudioLibrary>(bytes);lib.Location=path;lib.Validate();lib.Revision=Studio.Hash(bytes);
            return lib;
        }
        void Validate(){
            if(Format!=1)throw new InvalidDataException("请使用兼容此图库的插件版本。");
            if(Groups==null)Groups=new List<Plate>();
            foreach(var group in Groups)group.Validate();
            var names=new HashSet<string>(Sign.Names,StringComparer.OrdinalIgnoreCase);
            var bases=new HashSet<int>();var ids=new HashSet<string>();
            foreach(var item in Templates){
                item.Validate();
                if(!ids.Add(item.Id))throw new InvalidDataException("图库中存在重复的标识编号。");
                if(item.Base>=0&&(!Studio.Compatible(item.Base)||item.Name!=Sign.Names[item.Base]))
                    throw new InvalidDataException("扩展状态与当前内置标识不兼容："+item.Name);
                if(item.Base<0?!names.Add(item.Name):!bases.Add(item.Base))throw new ArgumentException("图块名重复，请改名或选择追加状态："+item.Name);
            }
        }
        internal StudioLibrary Merge(StudioLibrary incoming,out string report){
            incoming.Validate();
            var result=Studio.Clone(this);result.Revision=Revision;result.Location=Location;
            var added=new List<string>();int skipped=0;
            foreach(var t in incoming.Templates){
                if(result.Templates.Any(v=>v.Id==t.Id||string.Equals(t.Name,v.Name,StringComparison.OrdinalIgnoreCase))){
                    skipped++;continue;
                }
                result.Templates.Add(Studio.Clone(t));added.Add(t.Name);
            }
            foreach(var p in incoming.Assets){
                if(!p.IsArt)throw new InvalidDataException("素材类型无效。");
                StudioArtwork.AddAsset(result,p);
            }
            int assets=result.Assets.Count-Assets.Count;
            foreach(var g in incoming.Groups)if(!result.Groups.Any(x=>x.Name==g.Name)){
                result.Groups.Add(Studio.Clone(g));added.Add("组合 "+g.Name);
            }
            if(added.Count+assets==0)throw new InvalidOperationException("没有可合并的新标识或素材，原图库未改动。");
            report="将加入 "+added.Count+" 种标识和 "+assets+" 项素材。已跳过 "+skipped+" 个同名或同编号条目。\n"+
                string.Join("\n",added.Take(12))+(added.Count>12?"\n…":"");
            result.Validate();return result;
        }
        internal void Save(string path=null){
            path=path??Location??FileName;Validate();
            var bytes=Studio.Bytes(this);Studio.Read<StudioLibrary>(bytes).Validate();
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            string temp=path+"."+Studio.Id()+".tmp";
            using(new FileStream(path+".lock",FileMode.OpenOrCreate,FileAccess.Write,FileShare.None,1,FileOptions.DeleteOnClose)){
                bool exists=File.Exists(path);
                if((exists?Studio.Hash(File.ReadAllBytes(path)):null)!=Revision)
                    throw new IOException("图库已在其他窗口更改，请重新打开后再保存。");
                try{
                    File.WriteAllBytes(temp,bytes);
                    if(exists)File.Replace(temp,path,path+".bak");else File.Move(temp,path);
                    Location=path;Revision=Studio.Hash(bytes);
                }finally{if(File.Exists(temp))File.Delete(temp);}
            }
        }
        internal RailTemplate Target(string name,int kind=-1,bool unlit=false){
            name=name.Trim();
            var t=Templates.FirstOrDefault(x=>kind>=0?x.Base==kind:string.Equals(x.Name,name,StringComparison.OrdinalIgnoreCase));
            if(t!=null)return t;
            if(kind>=0&&!Studio.Compatible(kind))throw new ArgumentException("该内置标识有特殊分区或夹点。请保留原图并另存为新标识。");
            t=new RailTemplate{Name=kind>=0?Sign.Names[kind]:name,Base=kind,Unlit=unlit,Version=0};
            Templates.Add(t);return t;
        }
    }

    internal static class Studio
    {
        internal static string Id()=>Guid.NewGuid().ToString("N");
        internal static bool Compatible(int kind){
            string mode=Sign.Library[kind][1].Split('~')[0];
            return new[]{"plain","gate","plate","digits","split","round"}.Contains(mode);
        }
        internal static void Check(string text,string what,int max=80){
            if(string.IsNullOrWhiteSpace(text)||text.Length>max||text.Any(char.IsControl)||text.Contains("%%")||text.Contains("\\"))
                throw new ArgumentException(what+" 须为 1 至 "+max+" 个可打印字符，不能包含 CAD 控制码。");
        }
        internal static string Hash(byte[] data){
            using(var h=SHA256.Create())return BitConverter.ToString(h.ComputeHash(data)).Replace("-","");
        }
        static DataContractSerializer Codec<T>()=>new DataContractSerializer(typeof(T),new DataContractSerializerSettings{MaxItemsInObjectGraph=12000000});
        internal static byte[] Bytes<T>(T value){
            using(var s=new MemoryStream()){
                using(var z=new GZipStream(s,CompressionMode.Compress,true))
                using(var writer=XmlDictionaryWriter.CreateBinaryWriter(z))Codec<T>().WriteObject(writer,value);
                return s.ToArray();
            }
        }
        internal static T Read<T>(byte[] data){
            using(var z=new GZipStream(new MemoryStream(data),CompressionMode.Decompress))
            using(var r=XmlDictionaryReader.CreateBinaryReader(z,new XmlDictionaryReaderQuotas{
                MaxDepth=48,MaxStringContentLength=65536,MaxArrayLength=12000000,MaxBytesPerRead=65536}))
                return (T)Codec<T>().ReadObject(r);
        }
        internal static T Clone<T>(T x)=>Read<T>(Bytes(x));
    }
}
