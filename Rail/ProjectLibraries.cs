using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Windows.Forms;
using System.Runtime.Serialization;

namespace XYDSignTool.Rail
{
    internal sealed partial class StudioLibrary
    {
        [NonSerialized] internal string Location;
        [OptionalField] public List<Plate> Groups=new List<Plate>();
        [OptionalField] public Plate Preferences;
        internal string Label=>Path.GetFileNameWithoutExtension(Location??FileName);
        internal static string FreePath=>Path.Combine(Path.GetDirectoryName(FileName),"自由编辑","我的自由图库.xydrail");
        static string Last(bool free)=>Path.Combine(Path.GetDirectoryName(FileName),free?"free.path":"rail.path");
        internal static string Selected(bool free){
            var last=Last(free);
            if(File.Exists(last)){
                string path=File.ReadAllText(last);
                if(File.Exists(path))return path;
            }
            return free?FreePath:FileName;
        }
        internal static StudioLibrary Free()=>Open(Selected(true));
        internal void Use(StudioLibrary other){
            Location=other.Location;Revision=other.Revision;Templates=other.Templates;
            Assets=other.Assets;Groups=other.Groups;Preferences=other.Preferences;
        }
        internal bool Switch(IWin32Window owner,bool create,bool free=false){
            var basis=free?FreePath:FileName;
            Directory.CreateDirectory(Path.GetDirectoryName(basis));
            using(FileDialog dlg=create?(FileDialog)new SaveFileDialog{OverwritePrompt=true}:new OpenFileDialog{CheckFileExists=true}){
                dlg.Title=(create?"新建":"选择")+(free?"自由编辑项目库":"铁路标识图库");
                dlg.Filter="铁路标识图库 (*.xydrail)|*.xydrail";dlg.RestoreDirectory=true;
                dlg.InitialDirectory=Path.GetDirectoryName(Location??basis);dlg.DefaultExt="xydrail";
                if(dlg.ShowDialog(owner)!=DialogResult.OK)return false;
                if(create&&File.Exists(dlg.FileName))throw new IOException("同名图库已存在。请另取新名称或使用「选择图库」。");
                var lib=Open(dlg.FileName);
                if(create)lib.Save();
                File.WriteAllText(Last(free),lib.Location);
                Use(lib);return true;
            }
        }
        internal void AddIcon(Part asset){
            var next=Studio.Clone(this);next.Location=Location;next.Revision=Revision;
            StudioArtwork.AddAsset(next,asset);
            if(next.Assets.Count==Assets.Count)throw new ArgumentException("图库中已有该图标。");
            next.Save();Use(next);
        }
        static readonly Lazy<List<Part>> Stock=new Lazy<List<Part>>(()=>{
            using(var input=typeof(Sign).Assembly.GetManifestResourceStream("XYDSignTool.Rail.Icons"))
            using(var ms=new MemoryStream()){
                input.CopyTo(ms);return Studio.Read<List<Part>>(ms.ToArray());
            }
        });
        internal static IEnumerable<Part> FromTemplates(StudioLibrary library){
            foreach(var t in library.Templates)foreach(var plate in t.Plates){
                foreach(var a in plate.Parts.Where(v=>v.IsArt))yield return a;
                if(!plate.Original)continue;
                var parts=plate.Parts.Where(v=>v.Type==PartType.Fixed).OrderByDescending(v=>v.W*v.H).ToList();
                while(parts.Count>0){
                    var frame=parts[0];
                    var inside=parts.Where(q=>q.Zone==frame.Zone&&q.Row==frame.Row&&
                        Math.Abs(frame.X-q.X)+q.W/2<=frame.W/2+.02&&Math.Abs(frame.Y-q.Y)+q.H/2<=frame.H/2+.02).ToArray();
                    foreach(var part in inside)parts.Remove(part);
                    // Infer only a framed pictogram. Explicitly tagged and individually
                    // imported art remains available even when it uses a custom outline.
                    if(frame.W>=plate.W*.96&&frame.H>=plate.H*.96||!HasFrame(frame))continue;
                    var icon=StudioArtwork.Combine(inside);
                    icon.Type=PartType.Icon;icon.Name=t.Name+" · "+plate.Name;icon.Rotate=true;icon.X=icon.Y=0;
                    yield return icon;
                }
            }
        }
        static bool HasFrame(Part p){
            if(p.W<p.H*.90||p.W>p.H*1.10)return false;
            bool Full(double[] xy){
                double l=double.MaxValue,r=double.MinValue,b=l,t=r;
                for(int i=0;i<xy.Length;i+=2){
                    l=Math.Min(l,xy[i]);r=Math.Max(r,xy[i]);
                    b=Math.Min(b,xy[i+1]);t=Math.Max(t,xy[i+1]);
                }
                return r-l>=p.W*.89&&t-b>=p.H*.89;
            }
            return p.Art.Any(ink=>ink.Fill?ink.Paths.Count(Full)>=2:ink.Closed&&ink.Paths.Any(Full));
        }
        internal List<Part> Materials(){
            var list=new List<Part>(Stock.Value);
            var ids=new HashSet<string>(list.Select(a=>a.Id));
            void Merge(StudioLibrary library){
                foreach(var p in library.Assets.Concat(FromTemplates(library))){
                    if(!ids.Add(p.Id)||list.Any(q=>q.Type==p.Type&&StudioArtwork.Equivalent(q,p)))continue;
                    var copy=p.Copy();copy.Id=p.Id;
                    int n=1;
                    while(list.Any(q=>q.Name==copy.Name&&q.Type==copy.Type))copy.Name=p.Name+" · "+(++n);
                    list.Add(copy);
                }
            }
            Merge(this);
            foreach(var path in new[]{Selected(false),FileName}.Distinct(StringComparer.OrdinalIgnoreCase)){
                if(string.Equals(path,Location,StringComparison.OrdinalIgnoreCase)||!File.Exists(path))continue;
                Merge(Open(path));
            }
            return list;
        }
        internal static Part Outline(IEnumerable<Part> selected,string name){
            var parts=selected.Where(p=>!p.IsText).ToList();
            if(parts.Count==0)throw new ArgumentException("请框选图标的矢量图形。");
            var icon=StudioArtwork.Combine(parts);
            icon.Type=PartType.Icon;icon.Name=name;icon.Rotate=true;icon.X=icon.Y=0;
            return icon;
        }
    }
}
