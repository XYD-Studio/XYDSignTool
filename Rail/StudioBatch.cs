using System;
using System.Collections.Generic;
using System.Linq;
using XYDSignTool.CdrImport;

namespace XYDSignTool.Rail
{
    internal sealed class IntakeItem
    {
        internal Plate Plate;
        internal string Target;
        internal int Number;
        internal bool Unlit,Include;
        internal readonly HashSet<string> Assets=new HashSet<string>();
        internal string UpdateId;
        public override string ToString()=>Number.ToString("00")+"  "+Target+"  /  "+Plate.Name;
    }
    internal sealed class StudioBatch
    {
        internal Artwork Page;
        internal string Source;
        internal readonly List<IntakeItem> Items=new List<IntakeItem>();
        internal StudioBatch(Artwork art,string source,double scale){
            Page=art;Source=source;
            // In production drawings the rectangular backing often sits outside the
            // symbol group. Prefer the smallest containing plate, never a page border.
            var panels=art.Items.Where(i=>i.Text==null&&!i.Fill.IsEmpty&&i.Paths.Count==1&&i.Paths[0].Closed&&
                i.Bounds.W>0&&i.Bounds.H>0&&Math.Abs(Contour.Area(i.Paths[0].Preview))>.96*i.Bounds.W*i.Bounds.H)
                .OrderBy(i=>i.Bounds.W*i.Bounds.H).ToList();
            var seen=new HashSet<Item>();
            foreach(var g in art.Items.Where(i=>i.Group!=0).GroupBy(i=>i.Group)){
                if(g.Count()<2)continue;
                var box=Artwork.Bounds(g);
                if(box.H<=0||box.W<=0)continue;
                var panel=panels.FirstOrDefault(i=>i.Bounds.Contains(box)&&i.Bounds.W<box.W*3.5&&i.Bounds.H<box.H*3);
                if(panel!=null){
                    if(!seen.Add(panel))continue;
                    var framed=art.Items.Where(i=>panel.Bounds.Contains(i.Bounds)).ToList();
                    if(framed.Count>=g.Count()){Add(framed,scale,false);continue;}
                }
                Add(g,scale,false);
            }
            if(Items.Count==0&&art.Items.Count!=0)Add(art.Items,scale,false);
        }
        internal IntakeItem Add(IEnumerable<Item> selected,double scale,bool include){
            var list=selected.ToList();if(list.Count==0)throw new ArgumentException("请向右框选需要的图稿。");
            var plate=StudioArtwork.Convert(list,Source,Page.Page,scale);
            var name=plate.Parts.FirstOrDefault(p=>p.Type==PartType.Chinese)?.Value??"图稿 "+(Items.Count+1);
            plate.Independent=true;
            var item=new IntakeItem{Number=Items.Count+1,Target=name,Plate=plate,Include=include};
            Items.Add(item);return item;
        }
        internal int Mark(IntakeItem item,Part[] parts,PartType type,string name,bool rotate,bool asset)=>Mark(item,parts,type,name,rotate,asset,out _);
        internal int Mark(IntakeItem item,Part[] parts,PartType type,string name,bool rotate,bool asset,out Part p){
            if(parts.Length==0)throw new ArgumentException("请框选图形，或在组件列表中多选。");
            if(parts.Length>1&&parts.Any(v=>v.IsText))throw new ArgumentException("多路径合并仅适用于图形。文字可逐项设置。");
            p=parts.Length==1?parts[0]:StudioArtwork.Combine(parts);
            if(parts.Length>1)StudioArtwork.Replace(item.Plate,parts,p);
            p.Type=type;p.Rotate=rotate;p.Name=name;p.Locked=false;
            foreach(var source in parts)item.Assets.Remove(source.Id);
            if(!p.IsArt)return 0;
            if(string.IsNullOrWhiteSpace(p.Name))p.Name=p.Label+" "+item.Number;
            if(asset)item.Assets.Add(p.Id);
            int count=0;
            foreach(var other in Items){
                count+=StudioArtwork.Reuse(other.Plate,parts,p);
            }
            return count;
        }
        // A source file has no durable shape ids. Match within the selected state only.
        // Keep the old field identity when a unique counterpart can be established.
        internal static int Match(Plate old,Plate next){
            next.Id=old.Id;next.Name=old.Name;next.Independent=old.Independent;
            var remaining=next.Parts.ToList();int lost=0;
            foreach(var p in old.Parts.OrderByDescending(v=>v.IsArt||v.IsText)){
                var options=remaining.Where(q=>p.IsText?q.IsText&&q.Type==p.Type:!q.IsText&&
                    StudioArtwork.Equivalent(q,p)).ToList();
                // A manually labelled pictogram or outlined caption may consist of many Corel objects.
                if((p.IsArt||p.IsText)&&p.Art.Count>0&&options.Count==0){
                    var pieces=remaining.Where(q=>q.Type==PartType.Fixed&&
                        Math.Abs(q.X/next.W-p.X/old.W)+q.W/next.W/2<=p.W/old.W/2+.002&&
                        Math.Abs(q.Y/next.H-p.Y/old.H)+q.H/next.H/2<=p.H/old.H/2+.002).ToArray();
                    if(pieces.Length>0&&pieces.Sum(q=>q.Art.Count)==p.Art.Count){
                        var compound=StudioArtwork.Combine(pieces);
                        if(StudioArtwork.Equivalent(compound,p)){
                            StudioArtwork.Replace(next,pieces,compound);
                            remaining.RemoveAll(q=>pieces.Contains(q));options.Add(compound);
                            if(p.IsText){compound.Value=p.Value;compound.Font=p.Font;compound.Color=p.Color;}
                        }
                    }
                }
                if(options.Count>1)options=options.Where(q=>Math.Abs(q.X/next.W-p.X/old.W)<.025&&Math.Abs(q.Y/next.H-p.Y/old.H)<.025).ToList();
                if(options.Count!=1){if(p.IsText||p.IsArt)lost++;continue;}
                var dest=options[0];remaining.Remove(dest);dest.Id=p.Id;dest.Link=p.Link;
                dest.Type=p.Type;dest.Name=p.Name;dest.Rotate=p.Rotate;dest.Angle=p.IsText?dest.Angle:p.Angle;dest.Zone=p.Zone;dest.Locked=p.Locked;dest.Row=p.Row;
            }
            return lost;
        }
        internal StudioLibrary Prepare(StudioLibrary original,out string report){
            var lib=Studio.Clone(original);lib.Revision=original.Revision;lib.Location=original.Location;
            var chosen=Items.Where(i=>i.Include).ToArray();if(chosen.Length==0)throw new ArgumentException("请勾选本次要入库的图稿。");
            var lines=new List<string>();int added=0,updated=0;
            var changed=new HashSet<RailTemplate>();
            foreach(var i in chosen){
                string target=i.Target.Trim();int k=Array.FindIndex(Sign.Names,n=>string.Equals(n,target,StringComparison.OrdinalIgnoreCase));
                var t=lib.Target(target,k,i.Unlit);var p=Studio.Clone(i.Plate);
                if(t.Plates.Any(v=>v.Id!=i.UpdateId&&string.Equals(v.Name.Trim(),p.Name.Trim(),StringComparison.OrdinalIgnoreCase)))
                    throw new ArgumentException("第 "+i.Number+" 幅的状态名「"+p.Name+"」已存在于「"+t.Name+"」，请修改状态名。");
                if(!p.Independent&&t.Plates.Count+t.Offset>0){
                    var prior=t.Plates.Count==0?new Sign(k):new Sign(t);
                    foreach(var part in p.Parts.Where(f=>f.IsText)){
                        string language=part.Type==PartType.Chinese?"0":"1";
                        var fields=prior.Indices.Where(n=>prior.Text[n]==part.Value&&prior.Map[n][2].EndsWith(language))
                            .Select(n=>prior.Map[n][2]).Distinct().ToList();
                        if(fields.Count==1&&p.Parts.Count(x=>x.IsText&&x.Value==part.Value)==1)
                            part.Link=fields[0].Substring(0,fields[0].Length-1);
                    }
                }
                int ix=t.Plates.FindIndex(v=>v.Id==i.UpdateId);
                if(i.UpdateId!=null&&ix<0)throw new ArgumentException("更新目标已改变，请重新指定原标识。");
                string action=ix>=0?"更新":t.Plates.Count==0&&t.Base<0?"新建":"追加";
                if(ix>=0){t.Plates[ix]=p;updated++;}else{t.Plates.Add(p);added++;}
                if(changed.Add(t))t.Version++;
                foreach(var part in p.Parts.Where(q=>q.IsArt&&i.Assets.Contains(q.Id)))StudioArtwork.AddAsset(lib,part);
                lines.Add(action+"   "+target+"   /   "+p.Name);
            }
            foreach(var t in changed){
                try{
                    t.Validate();var model=new Sign(t);
                    foreach(var p in t.Plates)StudioLayout.Compute(model,p,p.W,p.H);
                }catch(Exception ex){throw new ArgumentException("「"+t.Name+"」  "+ex.Message,ex);}
            }
            report="本次处理 "+changed.Count+" 种标识，新增 "+added+" 个状态，更新 "+updated+" 个，跳过 "+(Items.Count-chosen.Length)+" 幅。"+
                "\n新增素材 "+(lib.Assets.Count-original.Assets.Count)+" 项。已有图纸继续使用原版本。\n\n"+
                string.Join("\n",lines.Take(12))+(lines.Count>12?"\n…":"");
            return lib;
        }
    }
}
