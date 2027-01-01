using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using Autodesk.AutoCAD.DatabaseServices;

namespace XYDSignTool.Rail
{
    // Flatten exports and rebuild isolated instances after an explicit edit.
    // Copy the evaluated visible representation, not the dynamic authoring record.
    internal static class FinalState
    {
        const string Marker="XYD_RAIL_DELIVERED";
        static ObjectId MakeDefinition(Drawing d,BlockReference source,Sign sign,ref int serial)
        {
            var blocks=d.Get<BlockTable>(d.Db.BlockTableId);
            string name;
            do{name=sign.Title+"_"+Guid.NewGuid().ToString("N").Substring(0,12)+"_"+(++serial).ToString("000");}while(blocks.Has(name));
            Drawing.Write(blocks);
            var frozen=new BlockTableRecord{Name=name,Units=UnitsValue.Millimeters,
                Explodable=false,BlockScaling=BlockScaling.Uniform};
            var result=blocks.Add(frozen);d.Tr.AddNewlyCreatedDBObject(frozen,true);
            using(var tag=new ResultBuffer(new TypedValue(1001,Marker),new TypedValue(1000,"Final-1")))frozen.XData=tag;

            var current=d.Get<BlockTableRecord>(source.BlockTableRecord);
            foreach(ObjectId id in current){
                var entity=d.Get<Entity>(id);
                if(!entity.Visible||entity is DBPoint)continue;
                if(entity is AttributeDefinition ad){
                    if(!sign.EditableSlots.Any(i=>!sign.Outlined(i)&&sign.Page(i)==sign.State&&sign.Map[i][1]==ad.Tag))continue;
                }else if(entity is DBText||entity is MText||entity is ProxyEntity)
                    throw new InvalidDataException("最终状态含未转曲文字或代理图元");
                var copy=(Entity)entity.Clone();
                frozen.AppendEntity(copy);d.Tr.AddNewlyCreatedDBObject(copy,true);
                using(var rep=copy.GetXDataForApplication("AcDbBlockRepETag"))
                    if(rep!=null)using(var stripped=new ResultBuffer(new TypedValue(1001,"AcDbBlockRepETag")))copy.XData=stripped;
            }
            if(!frozen.Cast<ObjectId>().Any())throw new InvalidDataException("标识没有可见图形");
            return result;
        }
        internal static BlockReference Refreeze(Drawing d,BlockReference source,Sign sign){
            int serial=0;
            var def=MakeDefinition(d,source,sign,ref serial);
            var owner=d.Get<BlockTableRecord>(source.OwnerId);Drawing.Write(owner);
            var target=new BlockReference(source.Position,def);
            target.SetDatabaseDefaults(d.Db);target.SetPropertiesFrom(source);
            target.Normal=source.Normal;target.Rotation=source.Rotation;
            target.ScaleFactors=source.ScaleFactors;target.Position=source.Position;
            owner.AppendEntity(target);d.Tr.AddNewlyCreatedDBObject(target,true);
            foreach(ObjectId child in d.Get<BlockTableRecord>(def)){
                if(!(d.Tr.GetObject(child,OpenMode.ForRead) is AttributeDefinition ad))continue;
                var attr=new AttributeReference();attr.SetAttributeFromBlock(ad,target.BlockTransform);
                attr.TextString=ad.TextString;target.AttributeCollection.AppendAttribute(attr);
                d.Tr.AddNewlyCreatedDBObject(attr,true);attr.AdjustAlignment(d.Db);
            }
            var order=d.Get<DrawOrderTable>(owner.DrawOrderTableId);Drawing.Write(order);
            order.SwapOrder(source.ObjectId,target.ObjectId);
            Recovery.Capture(d.Tr,target,sign);Recovery.Save(d.Tr,target,sign);
            Drawing.Write(source);source.Erase();sign.Id=target.ObjectId;
            return target;
        }
        internal static void Flatten(Database db,Action tick)
        {
            using(var tr=db.TransactionManager.StartTransaction()){
                var d=new Drawing(db,tr);
                var table=d.Get<RegAppTable>(db.RegAppTableId);
                if(!table.Has(Marker)){
                    Drawing.Write(table);
                    var reg=new RegAppTableRecord{Name=Marker};table.Add(reg);tr.AddNewlyCreatedDBObject(reg,true);
                }
                var serial=new int[Sign.Names.Length];
                var defs=new Dictionary<string,ObjectId>();
                foreach(var id in d.All().ToList()){
                    tick?.Invoke();
                    var old=d.Get<BlockReference>(id);
                    var s=d.Load(id,false);
                    if(s.Mask!=s.Full)throw new InvalidDataException("最终状态仅接受已转曲的标识");
                    var key=s.Signature+"|"+s.State+"|"+string.Join(",",s.Size.Select(Sign.F));
                    if(!defs.TryGetValue(key,out var def))
                        defs.Add(key,def=MakeDefinition(d,old,s,ref serial[s.Kind]));
                    var owner=d.Get<BlockTableRecord>(old.OwnerId);Drawing.Write(owner);
                    var br=new BlockReference(old.Position,def);
                    br.SetDatabaseDefaults(db);br.SetPropertiesFrom(old);
                    br.Normal=old.Normal;br.Rotation=old.Rotation;br.ScaleFactors=old.ScaleFactors;br.Position=old.Position;
                    owner.AppendEntity(br);tr.AddNewlyCreatedDBObject(br,true);
                    s.Ordinary=true;
                    Recovery.Save(tr,br,s);
                    var order=d.Get<DrawOrderTable>(owner.DrawOrderTableId);
                    Drawing.Write(order);order.SwapOrder(id,br.ObjectId);
                    Drawing.Write(old);old.Erase();
                }
                tr.Commit();
            }
        }
        internal static void Verify(string file,int expected,int expectedRecords=-1)
        {
            using(var db=new Database(false,true)){
                db.ReadDwgFile(file,FileOpenMode.OpenForReadAndAllShare,true,"");db.CloseInput(true);
                using(var tr=db.TransactionManager.StartTransaction()){
                    var d=new Drawing(db,tr);int count=0,records=0;
                    if(d.All().Any())throw new InvalidDataException("仍存在可编辑的铁路标识");
                    foreach(ObjectId layout in d.Get<BlockTable>(db.BlockTableId)){
                        var space=d.Get<BlockTableRecord>(layout);
                        if(!space.IsLayout&&!Drawing.IsCoachRow(space))continue;
                        foreach(ObjectId id in space){
                            if(!(tr.GetObject(id,OpenMode.ForRead) is BlockReference br))continue;
                            var b=d.Get<BlockTableRecord>(br.BlockTableRecord);
                            using(var data=b.GetXDataForApplication(Marker))if(data==null)continue;
                            if(br.IsDynamicBlock||b.Explodable||br.AttributeCollection.Count!=0)
                                throw new InvalidDataException("最终状态仍有动态参数或属性");
                            foreach(ObjectId child in b){
                                var e=d.Get<Entity>(child);
                                if(!e.Visible||e is DBText||e is MText||e is ProxyEntity||e is BlockReference r&&r.IsDynamicBlock)
                                    throw new InvalidDataException("普通块存在隐藏对象、代理或可编辑文字");
                            }
                            var saved=Recovery.Read(tr,br);
                            if(saved!=null){
                                if(saved.EditableSlots.Any(i=>!saved.Outlined(i)))throw new InvalidDataException("普通标识转曲记录不完整");
                                records++;
                            }
                            count++;
                        }
                    }
                    if(expectedRecords>=0&&records!=expectedRecords)
                        throw new InvalidDataException("最终状态文字恢复记录数量不符 "+records+"/"+expectedRecords);
                    if(count<expected)throw new InvalidDataException("最终状态标识数量不符 "+count+"/"+expected);
                    tr.Commit();
                }
            }
        }
    }
}
