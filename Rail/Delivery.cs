using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using Autodesk.AutoCAD.DatabaseServices;

namespace XYDSignTool.Rail
{
    internal static class Delivery
    {
        internal static int Copy(Database source,string name,bool curves,Action tick=null,bool? color=null,bool freeze=false,Action<int> onRecords=null)
        {
            name=Path.GetFullPath(name);
            if(!string.IsNullOrEmpty(source.Filename)&&string.Equals(name,Path.GetFullPath(source.Filename),StringComparison.OrdinalIgnoreCase))
                throw new IOException("请另选文件名，不能覆盖原图");
            string temp=Path.Combine(Path.GetDirectoryName(name),".rail-"+Guid.NewGuid().ToString("N")+".dwg");
            int count,records=0;
            try{
                using(var copy=source.Wblock()){
                    BatchPlotSession.ResolveReferences(copy,source,string.IsNullOrWhiteSpace(source.Filename)?"":Path.GetDirectoryName(source.Filename));
                    using(var tr=copy.TransactionManager.StartTransaction()){
                        var d=new Drawing(copy,tr);
                        var batch=new List<Sign>();
                        var ids=d.All(curves).ToList();
                        count=ids.Count;
                        if(count==0)throw new InvalidOperationException("当前图纸没有铁路模块标识");
                        foreach(var id in ids){
                            tick?.Invoke();
                            var br=d.Get<BlockReference>(id);
                            var s=br.IsDynamicBlock?d.Load(id):Recovery.Read(tr,br);
                            if(s.Text.Length>0){
                                if(!freeze||s.Custom==null||s.CurrentPlate!=null&&s.CurrentPlate.Parts.Any(x=>x.IsText)||s.CurrentPlate==null&&s.BaseCount>0)
                                    records++;
                                // Upgrade already outlined pre-XRecord references in the copy only.
                                if(curves&&s.Mask==s.Full&&!s.Legacy&&Recovery.Find(tr,br).IsNull)
                                    Recovery.Save(tr,br,s);
                            }
                            if(s.Legacy||(curves&&s.Mask!=s.Full)||(color.HasValue&&color!=s.Tint)){
                                if(color.HasValue)s.Tint=color.Value;
                                if(curves)s.Mask=s.Full;
                                batch.Add(s);
                            }
                        }
                        d.Replace(batch,tick);
                        tr.Commit();
                    }
                    if(freeze)FinalState.Flatten(copy,tick);
                    // Purge only our obsolete rail masters, never drawing-wide styles or user blocks.
                    using(var tr=copy.TransactionManager.StartTransaction()){
                        var d=new Drawing(copy,tr);
                        var stale=new ObjectIdCollection();
                        foreach(ObjectId id in d.Get<BlockTable>(copy.BlockTableId)){
                            var b=d.Get<BlockTableRecord>(id);
                            if(!b.IsLayout&&!b.IsAnonymous&&!b.IsFromExternalReference&&Sign.Metadata(b)!=null&&
                               b.GetBlockReferenceIds(false,true).Count==0)stale.Add(id);
                        }
                        copy.Purge(stale);
                        foreach(ObjectId id in stale)tr.GetObject(id,OpenMode.ForWrite).Erase();
                        var templates=new ObjectIdCollection();
                        foreach(ObjectId id in d.Get<BlockTable>(copy.BlockTableId)){
                            var b=d.Get<BlockTableRecord>(id);
                            if(b.Name.StartsWith("XYD_RAIL_DEF_",StringComparison.Ordinal)&&!b.ExtensionDictionary.IsNull&&
                                d.Get<DBDictionary>(b.ExtensionDictionary).Contains(StudioRecord.Key))templates.Add(id);
                        }
                        copy.Purge(templates);
                        foreach(ObjectId id in templates)tr.GetObject(id,OpenMode.ForWrite).Erase();
                        tr.Commit();
                    }
                    copy.UpdateExt(true);
                    copy.SaveAs(temp,DwgVersion.AC1032);
                }
                if(freeze)FinalState.Verify(temp,count,records);
                else if(curves)Verify(temp,count);
                onRecords?.Invoke(records);
                tick?.Invoke();
                if(File.Exists(name))File.Replace(temp,name,null);else File.Move(temp,name);
                return count;
            }finally{if(File.Exists(temp))File.Delete(temp);}
        }
        internal static void Verify(string path,int expected)
        {
            using(var db=new Database(false,true)){
                db.ReadDwgFile(path,FileOpenMode.OpenForReadAndAllShare,true,"");db.CloseInput(true);
                using(var tr=db.TransactionManager.StartTransaction()){
                    var d=new Drawing(db,tr);int count=0;
                    foreach(var id in d.All(true)){
                        var br=d.Get<BlockReference>(id);
                        if(!br.IsDynamicBlock){
                            var flat=Recovery.Read(tr,br);
                            if(flat==null||flat.EditableSlots.Any(i=>!flat.Outlined(i))||br.AttributeCollection.Count!=0)
                                throw new InvalidDataException("普通标识仍有未转曲文字");
                            count++;
                            continue;
                        }
                        var s=Sign.Read(br);
                        if(s.Text.Length>0&&Recovery.Find(tr,br).IsNull)throw new InvalidDataException("缺少标识文字恢复记录");
                        Recovery.Read(tr,br,s);
                        if(s.Mask!=s.Full)throw new InvalidDataException("转曲或动态功能不完整");
                        var b=d.Get<BlockTableRecord>(br.DynamicBlockTableRecord);
                        if(b.Explodable||b.BlockScaling!=BlockScaling.Uniform||
                           Sign.Attributes(tr,br).Keys.Any(tag=>tag!=Sign.SeparateTag&&!Sign.Tags.Contains(tag)))
                            throw new InvalidDataException("转曲副本仍含可见文字或图块保护失效");
                        var p=br.DynamicBlockReferencePropertyCollection.Cast<DynamicBlockReferenceProperty>();
                        if(p.Single(x=>x.PropertyName=="标识状态").GetAllowedValues().Length!=s.Pages.Length)
                            throw new InvalidDataException("状态不完整");
                        count++;
                    }
                    if(count!=expected)throw new InvalidDataException("交付图标识数量不一致");
                    tr.Commit();
                }
            }
        }
    }
}
