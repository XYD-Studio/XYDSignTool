using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using Autodesk.AutoCAD.DatabaseServices;

namespace XYDSignTool.Rail
{
    // Only ever called on the export database, after all text is converted to geometry.
    // Copy the evaluated visible representation, not the dynamic authoring record.
    internal static class FinalState
    {
        const string Marker="XYD_RAIL_DELIVERED";
        static ObjectId MakeDefinition(Drawing d,BlockReference source,Sign sign,ref int serial)
        {
            var blocks=d.Get<BlockTable>(d.Db.BlockTableId);
            string name;
            do{name=Sign.Names[sign.Kind]+"_"+(++serial).ToString("000");}while(blocks.Has(name));
            Drawing.Write(blocks);
            var frozen=new BlockTableRecord{Name=name,Units=UnitsValue.Millimeters,
                Explodable=false,BlockScaling=BlockScaling.Uniform};
            var result=blocks.Add(frozen);d.Tr.AddNewlyCreatedDBObject(frozen,true);
            using(var tag=new ResultBuffer(new TypedValue(1001,Marker),new TypedValue(1000,"Final-1")))frozen.XData=tag;

            var current=d.Get<BlockTableRecord>(source.BlockTableRecord);
            foreach(ObjectId id in current){
                var entity=d.Get<Entity>(id);
                if(!entity.Visible||entity is AttributeDefinition||entity is DBPoint)continue;
                if(entity is DBText||entity is MText||entity is ProxyEntity)
                    throw new InvalidDataException("最终状态含未转曲文字或代理图元");
                var copy=(Entity)entity.Clone();
                frozen.AppendEntity(copy);d.Tr.AddNewlyCreatedDBObject(copy,true);
                using(var rep=copy.GetXDataForApplication("AcDbBlockRepETag"))
                    if(rep!=null)using(var stripped=new ResultBuffer(new TypedValue(1001,"AcDbBlockRepETag")))copy.XData=stripped;
            }
            if(!frozen.Cast<ObjectId>().Any())throw new InvalidDataException("标识没有可见图形");
            return result;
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
                    var order=d.Get<DrawOrderTable>(owner.DrawOrderTableId);
                    Drawing.Write(order);order.SwapOrder(id,br.ObjectId);
                    Drawing.Write(old);old.Erase();
                }
                tr.Commit();
            }
        }
        internal static void Verify(string file,int expected)
        {
            using(var db=new Database(false,true)){
                db.ReadDwgFile(file,FileOpenMode.OpenForReadAndAllShare,true,"");db.CloseInput(true);
                using(var tr=db.TransactionManager.StartTransaction()){
                    var d=new Drawing(db,tr);int count=0;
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
                            count++;
                        }
                    }
                    if(count<expected)throw new InvalidDataException("最终状态标识数量不符 "+count+"/"+expected);
                    tr.Commit();
                }
            }
        }
    }
}
