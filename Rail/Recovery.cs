using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.Geometry;
using Autodesk.AutoCAD.GraphicsInterface;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace XYDSignTool.Rail
{
    internal sealed partial class Sign
    {
        internal bool Ordinary;
        internal readonly Dictionary<int,LetterStyle> Styles=new Dictionary<int,LetterStyle>();
        internal IEnumerable<int> EditableSlots=>Indices.Where(i=>!Ordinary||Page(i)==State);
        internal string Face(int i)=>Frozen[i]??(Map[i][2].EndsWith("1")?En:Cn);
        internal void Restore(){
            foreach(var i in EditableSlots.Where(Outlined).ToArray()){
                if(Face(i)==(Map[i][2].EndsWith("1")?En:Cn))Frozen[i]=null;
                Mask&=~(System.Numerics.BigInteger.One<<i);
            }
        }
        // A static delivery contains only the evaluated page. Do not include
        // captions from the customer's other (possibly independent) states.
        internal string Snapshot(){
            if(Custom!=null)return StudioRecord.Key;
            if(!Ordinary)return Encode();
            var text=Text;var fonts=Frozen;
            try{
                Text=(string[])text.Clone(); Frozen=(string[])fonts.Clone();
                foreach(int i in Indices.Where(i=>Page(i)!=State)){
                    Text[i]=Map[i][3];Frozen[i]=null;
                }
                return Encode();
            }finally{Text=text;Frozen=fonts;}
        }
    }

    // ObjectIds and file-system-specific style handles are deliberately absent.
    // Local text transforms remain meaningful after copying/rotating a reference.
    internal sealed class LetterStyle
    {
        internal string Family,File,BigFile,Name;
        internal bool Bold,Italic,Vertical;
        internal int Charset,Pitch,Flags;
        internal double Size,Scale,Slant,Last;
        internal double X,Y,Z,Height,Width,Rotation,Oblique,Tracking;
        internal int Horizontal,VerticalMode;
        internal static LetterStyle Capture(Transaction tr,BlockReference br,AttributeReference a){
            var style=(TextStyleTableRecord)tr.GetObject(a.TextStyleId,OpenMode.ForRead);
            var face=style.Font;
            var p=a.Position.TransformBy(br.BlockTransform.Inverse());
            return new LetterStyle{
                Family=Sign.Family(face.TypeFace),Name=style.Name,File=Path.GetFileName(style.FileName??""),
                BigFile=Path.GetFileName(style.BigFontFileName??""),Bold=face.Bold,Italic=face.Italic,
                Vertical=style.IsVertical,Charset=face.CharacterSet,Pitch=face.PitchAndFamily,
                Size=style.TextSize,Scale=style.XScale,Slant=style.ObliquingAngle,Last=style.PriorSize,Flags=style.FlagBits,
                X=p.X,Y=p.Y,Z=p.Z,Height=a.Height/Math.Abs(br.ScaleFactors.Y),Width=a.WidthFactor,
                Rotation=a.Rotation-br.Rotation,Oblique=a.Oblique,Tracking=1,
                Horizontal=(int)a.HorizontalMode,VerticalMode=(int)a.VerticalMode
            };
        }
        internal void Write(BinaryWriter w){
            w.Write(Family??"");w.Write(Name);w.Write(File);w.Write(BigFile);
            w.Write(Bold);w.Write(Italic);w.Write(Vertical);w.Write(Charset);w.Write(Pitch);w.Write(Flags);
            foreach(double v in new[]{Size,Scale,Slant,Last,X,Y,Z,Height,Width,Rotation,Oblique,Tracking})w.Write(v);
            w.Write(Horizontal);w.Write(VerticalMode);
        }
        internal static LetterStyle Read(BinaryReader r)=>new LetterStyle{
            Family=r.ReadString(),Name=r.ReadString(),File=r.ReadString(),BigFile=r.ReadString(),
            Bold=r.ReadBoolean(),Italic=r.ReadBoolean(),Vertical=r.ReadBoolean(),Charset=r.ReadInt32(),
            Pitch=r.ReadInt32(),Flags=r.ReadInt32(),Size=r.ReadDouble(),Scale=r.ReadDouble(),Slant=r.ReadDouble(),
            Last=r.ReadDouble(),X=r.ReadDouble(),Y=r.ReadDouble(),Z=r.ReadDouble(),Height=r.ReadDouble(),
            Width=r.ReadDouble(),Rotation=r.ReadDouble(),Oblique=r.ReadDouble(),Tracking=r.ReadDouble(),
            Horizontal=r.ReadInt32(),VerticalMode=r.ReadInt32()
        };
        internal bool Matches(TextStyleTableRecord st){
            var f=st.Font;
            return Sign.Family(f.TypeFace)==Family&&f.Bold==Bold&&f.Italic==Italic&&f.CharacterSet==Charset&&
                f.PitchAndFamily==Pitch&&st.IsVertical==Vertical&&st.FlagBits==Flags&&st.TextSize==Size&&
                st.XScale==Scale&&st.ObliquingAngle==Slant;
        }
        internal void Apply(TextStyleTableRecord st){
            if(!string.IsNullOrEmpty(File)&&File==Path.GetFileName(File))st.FileName=File;
            if(!string.IsNullOrEmpty(BigFile)&&BigFile==Path.GetFileName(BigFile))st.BigFontFileName=BigFile;
            st.Font=new FontDescriptor(Family,Bold,Italic,Charset,Pitch);
            st.TextSize=Size;st.XScale=Scale;st.ObliquingAngle=Slant;st.PriorSize=Last;
            st.FlagBits=(byte)Flags;st.IsVertical=Vertical;
        }
    }

    internal static class Recovery
    {
        internal const string Key="XYD_RAIL_TEXT";
        static InvalidDataException Invalid()=>new InvalidDataException("铁路标识恢复记录损坏或与图形不符，已保留原图。请核对原始标识。");
        static string Stamp(Transaction t,BlockReference br){
            if(br.IsDynamicBlock)return Sign.Metadata(t.GetObject(br.DynamicBlockTableRecord,OpenMode.ForRead))??"";
            var line=new StringBuilder();
            foreach(ObjectId id in (BlockTableRecord)t.GetObject(br.BlockTableRecord,OpenMode.ForRead)){
                var e=(Entity)t.GetObject(id,OpenMode.ForRead);
                line.Append(e.GetRXClass().DxfName).Append('/');
                if(e is BlockReference child)line.Append(child.Name);
                if(e is AttributeDefinition att){line.Append(att.Tag);continue;}
                var bb=e.Bounds;
                if(bb.HasValue){
                    foreach(var p in new[]{bb.Value.MinPoint,bb.Value.MaxPoint})
                        line.Append(Sign.F(Math.Round(p.X,3))).Append(',').Append(Sign.F(Math.Round(p.Y,3))).Append('/');
                }
            }
            using(var hash=System.Security.Cryptography.SHA256.Create())
                return Convert.ToBase64String(hash.ComputeHash(Encoding.UTF8.GetBytes(line.ToString())));
        }
        internal static void Capture(Transaction t,BlockReference br,Sign s){
            if(s.Text.Length==0)return;
            var attrs=Sign.Attributes(t,br);
            foreach(int i in s.EditableSlots)
                if(!s.Outlined(i)&&attrs.TryGetValue(s.Map[i][1],out var a))
                    s.Styles[i]=LetterStyle.Capture(t,br,a);
        }
        internal static ObjectId Find(Transaction t,BlockReference br){
            if(br.ExtensionDictionary.IsNull)return ObjectId.Null;
            var dict=(DBDictionary)t.GetObject(br.ExtensionDictionary,OpenMode.ForRead);
            return dict.Contains(Key)?dict.GetAt(Key):ObjectId.Null;
        }
        internal static void Save(Transaction t,BlockReference br,Sign s){
            if(s.Custom!=null&&s.Ordinary&&s.CurrentPlate==null){
                // An extension can be displaying a stock state. Leave its other artwork out of the static deliverable.
                var original=new Sign(s.Kind){Ratios=s.Ratios,Ordinary=true,State=s.State,Size=s.Size,Tint=s.Tint,Wipe=s.Wipe,
                    Cn=s.Cn,En=s.En,Corners=s.Corners,Inset=s.Inset,Radius=s.Radius,WallColor=s.WallColor,Text=s.Text.Take(s.BaseCount).ToArray(),
                    Frozen=s.Frozen.Take(s.BaseCount).ToArray(),Separate=s.Separate&((System.Numerics.BigInteger.One<<s.Custom.Offset)-1)};
                original.Mask=s.Mask&original.Full;
                foreach(var a in s.Routes)original.Routes[a.Key]=a.Value;
                foreach(var st in s.Styles.Where(st=>st.Key<s.BaseCount))original.Styles[st.Key]=st.Value;
                s=original;
            }
            if(s.Ordinary&&s.CurrentPlate!=null&&!s.CurrentPlate.Parts.Any(p=>p.IsText))return;
            if(s.Custom!=null)StudioRecord.Save(t,br,s);
            if(s.Text.Length==0||!s.Ordinary&&s.Mask==0&&s.Styles.Count==0)return;
            var stream=new MemoryStream();
            using(var w=new BinaryWriter(stream,Encoding.UTF8,true)){
                w.Write(1);w.Write(s.Ordinary);w.Write(s.Snapshot());w.Write(Stamp(t,br));
                var items=s.Styles.Where(k=>!s.Ordinary||s.Page(k.Key)==s.State).ToArray();
                w.Write(items.Length);
                foreach(var pair in items){
                    int index=pair.Key;
                    if(s.Ordinary&&s.CurrentPlate!=null)index-=s.EditableSlots.First();
                    w.Write(index);pair.Value.Write(w);
                }
            }
            var data=stream.ToArray();
            if(data.Length>524288)throw Invalid();
            Drawing.Write(br);
            if(br.ExtensionDictionary.IsNull)br.CreateExtensionDictionary();
            var dict=(DBDictionary)t.GetObject(br.ExtensionDictionary,OpenMode.ForRead);
            Xrecord rec;
            if(dict.Contains(Key))rec=(Xrecord)t.GetObject(dict.GetAt(Key),OpenMode.ForWrite);
            else{
                Drawing.Write(dict);rec=new Xrecord();dict.SetAt(Key,rec);t.AddNewlyCreatedDBObject(rec,true);
            }
            using(var result=new ResultBuffer()){
                for(int off=0;off<data.Length;off+=127){
                    var bytes=new byte[Math.Min(127,data.Length-off)];
                    Buffer.BlockCopy(data,off,bytes,0,bytes.Length);
                    result.Add(new TypedValue(310,bytes));
                }
                rec.Data=result;
            }
        }
        internal static Sign Read(Transaction tr,BlockReference br,Sign current=null){
            var id=Find(tr,br);
            if(id.IsNull)return current;
            var x=(Xrecord)tr.GetObject(id,OpenMode.ForRead);
            using(var stream=new MemoryStream()){
                using(var data=x.Data){
                    if(data==null)throw Invalid();
                    foreach(TypedValue value in data){
                        if(value.TypeCode!=310||!(value.Value is byte[] bytes)||stream.Length+bytes.Length>524288)throw Invalid();
                        stream.Write(bytes,0,bytes.Length);
                    }
                }
                stream.Position=0;
                using(var r=new BinaryReader(stream)){
                    if(r.ReadInt32()!=1)throw Invalid();
                    bool ordinary=r.ReadBoolean();
                    if(ordinary==br.IsDynamicBlock)throw Invalid();
                    string meta=r.ReadString();
                    if(current!=null&&meta!=Sign.Metadata(br))throw Invalid();
                    var s=current??Sign.Decode(br,meta);
                    s.Ordinary=ordinary;
                    if(r.ReadString()!=Stamp(tr,br))throw Invalid();
                    int count=r.ReadInt32();
                    if(count<0||count>s.Map.Length)throw Invalid();
                    for(int i=0;i<count;i++){
                        int index=r.ReadInt32();
                        if(index<0||index>=s.Map.Length)throw Invalid();
                        s.Styles[index]=LetterStyle.Read(r);
                    }
                    if(stream.Position!=stream.Length)throw Invalid();
                    if(ordinary){
                        var attrs=Sign.Attributes(tr,br);
                        foreach(int i in s.EditableSlots.Where(i=>!s.Outlined(i))){
                            if(!attrs.TryGetValue(s.Map[i][1],out var a))throw Invalid();
                            s.Edit(i,a.TextString,false);
                        }
                    }
                    if(ordinary)Capture(tr,br,s);
                    return s;
                }
            }
        }
    }
}
