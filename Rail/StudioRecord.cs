using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using Autodesk.AutoCAD.DatabaseServices;

namespace XYDSignTool.Rail
{
    internal sealed partial class Sign
    {
        internal RailTemplate Custom;
        internal string[] CustomPages;
        internal readonly List<int> FieldPages=new List<int>();
        internal readonly List<Part> Fields=new List<Part>();
        internal bool Standalone=>Custom!=null&&Custom.Base<0;
        internal string Title=>Custom?.Name??Names[Kind];
        internal int BaseCount=>Map.Length-Fields.Count;
        internal Plate CurrentPlate=>Custom!=null&&State>=Custom.Offset?Custom.Plates[State-Custom.Offset]:null;
        internal readonly Dictionary<string,double> Angles=new Dictionary<string,double>();
        internal readonly HashSet<string> HiddenArrows=new HashSet<string>();
        internal bool Visible(Part p)=>!p.Hidden&&!HiddenArrows.Contains(p.Id);
        internal double Angle(Part p)=>Angles.TryGetValue(p.Id,out var a)?a:p.Angle;
        internal string StudioKey=>Custom==null?"":"Studio1/"+Studio.Hash(Studio.Bytes(Custom))+"/"+
            string.Join(";",Angles.OrderBy(x=>x.Key,StringComparer.Ordinal).Select(x=>x.Key+"="+F(x.Value)))+
            "/"+string.Join(",",HiddenArrows.OrderBy(x=>x,StringComparer.Ordinal))+"/"+F(Size[0])+"/"+F(Size[1])+"\n";

        // Keep the existing field order and native direction data of an extended built-in.
        internal Sign(RailTemplate template):this(template.Base<0?3:template.Base,template.OldGuide,template.Previous){
            template.Validate();Custom=template;
            var pages=new List<string>();var map=new List<string[]>();
            if(Standalone){Routes.Clear();Size=new[]{template.Plates[0].W,template.Plates[0].H,0,0,100};}
            else{pages.AddRange(Pages);map.AddRange(Map);}
            foreach(var plate in template.Plates){
                int n=pages.Count;pages.Add(plate.Name);
                if(plate.Independent)Separate|=BigInteger.One<<n;
                int j=0;
                foreach(var p in plate.Parts.Where(a=>a.IsText)){
                    string slot=(n+1).ToString("00")+"自"+(++j).ToString("00");
                    string lang=p.Type==PartType.Chinese?"0":"1";
                    string role=string.IsNullOrEmpty(p.Link)?plate.Id+p.Id+lang:p.Link+lang;
                    map.Add(new[]{slot,slot+p.Label,role,p.Value});
                    Fields.Add(p);FieldPages.Add(n);
                }
            }
            CustomPages=pages.ToArray();Map=map.ToArray();Text=Map.Select(m=>m[3]).ToArray();
            Frozen=new string[Map.Length];
            for(int i=BaseCount;i<Map.Length;i++){
                var face=Fields[i-BaseCount].Font;
                if(!string.IsNullOrEmpty(face))Frozen[i]=face;
            }
        }
        internal int Index(Part p)=>BaseCount+Fields.IndexOf(p);
        void InitializeSizes(Sign next,Plate draft){
            next.StateSizes=StateSizes==null?new Dictionary<int,double[]>():Studio.Clone(StateSizes);
            next.StateSizes[State]=(double[])Size.Clone();
            if(draft.Sections?.Native==true){
                next.Size=(double[])draft.Sections.Dimensions.Clone();
                if(!Screen){next.Size[0]=draft.W;next.Size[1]=draft.H;}
                foreach(var part in draft.Parts.Where(q=>q.IsText&&q.SourceSlot>0))
                    if(Outlined(part.SourceSlot-1))next.Mask|=BigInteger.One<<next.Index(part);
            }else{next.Size[0]=draft.W;next.Size[1]=draft.H;}
            next.RememberSize();
        }
        internal Sign ApplyFree(Plate draft){
            if(CurrentPlate!=null)return RevisePlate(draft);
            var target=Custom==null?new RailTemplate{Name=Title,Base=Kind,Previous=Previous,OldGuide=OldGuide}:Studio.Clone(Custom);
            int n=1;
            do{draft.Name="自由编辑 "+n++;}while(Pages.Contains(draft.Name));
            draft.Independent=true;target.Plates.Add(draft);
            var next=Upgrade(target);next.Ordinary=Ordinary;next.State=next.Pages.Length-1;
            InitializeSizes(next,draft);
            if(Mask!=0&&Mask==Full)next.Mask=next.Full;
            return next;
        }
        internal Sign RevisePlate(Plate draft){
            var target=Studio.Clone(Custom);draft.Id=CurrentPlate.Id;draft.Name=CurrentPlate.Name;
            target.Plates[State-target.Offset]=draft;
            var next=Upgrade(target);next.Ordinary=Ordinary;
            InitializeSizes(next,draft);
            foreach(var q in draft.Parts){
                next.Angles.Remove(q.Id);next.HiddenArrows.Remove(q.Id);
                if(!q.IsText)continue;
                int slot=next.Index(q);
                next.Text[slot]=q.Value;next.Frozen[slot]=string.IsNullOrEmpty(q.Font)?null:q.Font;
                if(Mask!=0&&Mask==Full)next.Mask|=BigInteger.One<<slot;
            }
            return next;
        }
        internal Sign Upgrade(RailTemplate next){
            var result=new Sign(next){Ratios=Ratios,Id=Id,CoachContainer=CoachContainer,Corners=Corners,Inset=Inset,Radius=Radius,WallColor=WallColor,Tint=Tint,Wipe=Wipe,Cn=Cn,En=En,Size=(double[])Size.Clone()};
            if(StateSizes!=null)result.StateSizes=new Dictionary<int,double[]>();
            var oldPage=CurrentPlate;
            result.State=oldPage==null?State:next.Offset+next.Plates.FindIndex(p=>p.Id==oldPage.Id);
            if(result.State<0||oldPage!=null&&result.State<next.Offset)throw new InvalidOperationException("新模板缺少当前状态，已保留原图。");
            foreach(var pair in Routes)result.Routes[pair.Key]=pair.Value;
            for(int i=0;i<Pages.Length;i++){
                int k=Custom==null||i<Custom.Offset?i:next.Offset+next.Plates.FindIndex(x=>x.Id==Custom.Plates[i-Custom.Offset].Id);
                if(k<0||k>=result.Pages.Length)continue;
                if(StateSizes!=null&&StateSizes.TryGetValue(i,out var dims))result.StateSizes[k]=(double[])dims.Clone();
                if(Independent(i))result.Separate|=BigInteger.One<<k;else result.Separate&=~(BigInteger.One<<k);
            }
            foreach(int i in Indices){
                int n=i;
                if(i>=BaseCount){
                    var field=Fields[i-BaseCount];var page=Custom.Plates[Page(i)-Custom.Offset];
                    int pos=result.Fields.FindIndex(x=>x.Id==field.Id&&next.Plates.Any(q=>q.Id==page.Id&&q.Parts.Contains(x)));
                    if(pos<0)continue;
                    n=result.BaseCount+pos;
                }
                if(n>=result.Map.Length)continue;
                result.Text[n]=Text[i];result.Frozen[n]=Frozen[i];
                if(Outlined(i))result.Mask|=BigInteger.One<<n;
            }
            foreach(var a in Angles)result.Angles[a.Key]=a.Value;
            result.HiddenArrows.UnionWith(HiddenArrows);
            foreach(var st in Styles.Where(st=>st.Key<BaseCount))result.Styles[st.Key]=st.Value;
            return result;
        }
    }

    // A hard pointer follows WBLOCK/clipboard cloning. Sharing is by content, never by display name.
    internal static class StudioRecord
    {
        internal const string Key="XYD_RAIL_STUDIO_1";
        [Serializable]
        sealed class Instance
        {
            internal string[] Text,Faces;
            internal string Mask,Separate,Cn,En,Routes,Hash;
            internal double[] Size;
            internal int State;
            internal bool Tint,Wipe;
            internal Dictionary<string,double> Angles;
            [System.Runtime.Serialization.OptionalField] internal string[] Hidden;
            [System.Runtime.Serialization.OptionalField] internal double? Radius,Inset;
            [System.Runtime.Serialization.OptionalField] internal double[] Corners;
            [System.Runtime.Serialization.OptionalField] internal int? Wall;
            [System.Runtime.Serialization.OptionalField] internal Dictionary<int,double[]> Sizes;
            [System.Runtime.Serialization.OptionalField] internal Proportions Ratios;
        }
        static void Put(Transaction t,DBObject target,byte[] bytes,ObjectId pointer){
            Drawing.Write(target);
            if(target.ExtensionDictionary.IsNull)target.CreateExtensionDictionary();
            var dict=(DBDictionary)t.GetObject(target.ExtensionDictionary,OpenMode.ForRead);
            Xrecord rec;
            if(dict.Contains(Key))rec=(Xrecord)t.GetObject(dict.GetAt(Key),OpenMode.ForWrite);
            else{
                Drawing.Write(dict);rec=new Xrecord{XlateReferences=true};dict.SetAt(Key,rec);t.AddNewlyCreatedDBObject(rec,true);
            }
            using(var data=new ResultBuffer()){
                if(!pointer.IsNull)data.Add(new TypedValue(340,pointer));
                for(int offset=0;offset<bytes.Length;offset+=127){
                    var part=new byte[Math.Min(127,bytes.Length-offset)];
                    Buffer.BlockCopy(bytes,offset,part,0,part.Length);data.Add(new TypedValue(310,part));
                }
                rec.Data=data;
            }
        }
        static byte[] Get(Transaction t,DBObject target,out ObjectId pointer){
            pointer=ObjectId.Null;
            if(target.ExtensionDictionary.IsNull)throw new InvalidDataException("缺少随图保存的模板记录。");
            var dict=(DBDictionary)t.GetObject(target.ExtensionDictionary,OpenMode.ForRead);
            if(!dict.Contains(Key))throw new InvalidDataException("找不到标识模板，已保留原图。");
            using(var data=((Xrecord)t.GetObject(dict.GetAt(Key),OpenMode.ForRead)).Data)
            using(var stream=new MemoryStream()){
                foreach(TypedValue item in data){
                    if(item.TypeCode==340){pointer=(ObjectId)item.Value;continue;}
                    if(item.TypeCode!=310||stream.Length>64000000)throw new InvalidDataException("模板数据格式错误。");
                    var b=(byte[])item.Value;stream.Write(b,0,b.Length);
                }
                return stream.ToArray();
            }
        }
        internal static void Save(Transaction t,BlockReference br,Sign s){
            var template=s.Custom;
            if(s.Ordinary&&s.CurrentPlate!=null){
                template=new RailTemplate{Name=s.Title,Id=template.Id,Version=template.Version,Plates={s.CurrentPlate}};
                var one=new Sign(template){Tint=s.Tint,Wipe=s.Wipe,Cn=s.Cn,En=s.En,Size=s.Size};
                for(int i=0;i<one.Map.Length;i++){
                    int src=s.Index(one.Fields[i]);one.Text[i]=s.Text[src];one.Frozen[i]=s.Frozen[src];
                    if(s.Outlined(src))one.Mask|=BigInteger.One<<i;
                }
                foreach(var part in s.CurrentPlate.Parts){
                    if(s.Angles.TryGetValue(part.Id,out var angle))one.Angles[part.Id]=angle;
                    if(s.HiddenArrows.Contains(part.Id))one.HiddenArrows.Add(part.Id);
                }
                s=one;
            }
            if(s.Ordinary&&s.Standalone&&s.CurrentPlate?.Sections?.Native==true){
                template=Studio.Clone(template);
                template.Plates[0].Sections.Native=false;
            }
            var bytes=Studio.Bytes(template);string hash=Studio.Hash(bytes);
            var blocks=(BlockTable)t.GetObject(br.Database.BlockTableId,OpenMode.ForRead);
            var name="XYD_RAIL_DEF_"+hash;
            ObjectId pointer;
            if(blocks.Has(name)){
                pointer=blocks[name];
                if(Studio.Hash(Get(t,t.GetObject(pointer,OpenMode.ForRead),out _))!=hash)throw new InvalidDataException("同名模板内容不符。");
            }else{
                Drawing.Write(blocks);var block=new BlockTableRecord{Name=name,Explodable=false};
                pointer=blocks.Add(block);t.AddNewlyCreatedDBObject(block,true);Put(t,block,bytes,ObjectId.Null);
            }
            s.RememberSize();
            var data=new Instance{Corners=s.Corners,Inset=s.Inset,Sizes=s.StateSizes,Wall=s.WallColor,Ratios=s.Ratios,Text=s.Text,Faces=s.Frozen,Cn=s.Cn,En=s.En,State=s.State,Size=s.Size,Mask=s.Mask.ToString(),
                Separate=s.Separate.ToString(),Tint=s.Tint,Wipe=s.Wipe,Routes=s.RouteData,Angles=s.Angles,Hidden=s.HiddenArrows.ToArray(),Radius=s.Radius,Hash=hash};
            Put(t,br,Studio.Bytes(data),pointer);
        }
        internal static Sign Load(BlockReference br){
            var t=br.Database.TransactionManager.TopTransaction;
            var data=Studio.Read<Instance>(Get(t,br,out var pointer));
            if(pointer.IsNull||pointer.IsErased)throw new InvalidDataException("图内模板引用已失效。");
            var bytes=Get(t,t.GetObject(pointer,OpenMode.ForRead),out _);
            if(Studio.Hash(bytes)!=data.Hash)throw new InvalidDataException("图内模板版本与实例不符。");
            var s=new Sign(Studio.Read<RailTemplate>(bytes)){Id=br.ObjectId,State=data.State,Text=data.Text,Frozen=data.Faces,
                Mask=BigInteger.Parse(data.Mask),Separate=BigInteger.Parse(data.Separate),Cn=data.Cn,En=data.En,
                Tint=data.Tint,Wipe=data.Wipe,Size=data.Size};
            // The additional duty-office state precedes existing user states. Shift just
            // their field and state indices, including the per-instance masks and sizes.
            if((s.Kind==13||s.Kind==14)&&s.BaseCount>4&&s.Text.Length==4+s.Fields.Count){
                int shift=s.BaseCount-4;
                s.Text=s.Text.Take(4).Concat(s.Map.Skip(4).Take(shift).Select(row=>row[3])).Concat(s.Text.Skip(4)).ToArray();
                s.Frozen=s.Frozen.Take(4).Concat(new string[shift]).Concat(s.Frozen.Skip(4)).ToArray();
                s.Mask=(s.Mask&15)|((s.Mask>>4)<<s.BaseCount);
                s.Separate=(s.Separate&3)|((s.Separate>>2)<<3);
                if(s.State>=2)s.State++;
                if(data.Sizes!=null)data.Sizes=data.Sizes.ToDictionary(k=>k.Key>=2?k.Key+1:k.Key,v=>v.Value);
            }
            if(s.Text.Length!=s.Map.Length||s.State<0||s.State>=s.Pages.Length||s.Frozen.Length!=s.Text.Length)
                throw new InvalidDataException("随图标识字段不匹配。");
            s.Corners=data.Corners;s.Inset=data.Inset;s.StateSizes=data.Sizes;s.WallColor=data.Wall??-1;
            s.ReadRoutes(data.Routes);
            s.Ratios=data.Ratios??s.Ratios;s.Radius=data.Radius??s.Radius;
            if(data.Hidden!=null)s.HiddenArrows.UnionWith(data.Hidden);
            foreach(var v in data.Angles)s.Angles[v.Key]=v.Value;
            return s;
        }
    }
}
