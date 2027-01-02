using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.Geometry;

namespace XYDSignTool.Rail
{
    internal sealed partial class Drawing
    {
        const string RowApp="XYD_RAIL_COACH_ROW";
        internal static bool IsCoachRow(BlockTableRecord b){
            using(var tag=b.GetXDataForApplication(RowApp))return tag!=null;
        }
        ObjectId NewCoachRow(string title){
            var reg=Get<RegAppTable>(Db.RegAppTableId);
            if(!reg.Has(RowApp)){
                Write(reg);var app=new RegAppTableRecord{Name=RowApp};
                reg.Add(app);Tr.AddNewlyCreatedDBObject(app,true);
            }
            var table=Get<BlockTable>(Db.BlockTableId);
            string stem="XYD-车厢位置标-"+title,name=stem;int i=0;
            while(table.Has(name))name=stem+"_"+(++i).ToString("000");
            Write(table);
            var row=new BlockTableRecord{Name=name,Units=UnitsValue.Millimeters,
                Explodable=false,BlockScaling=BlockScaling.Uniform};
            var id=table.Add(row);Tr.AddNewlyCreatedDBObject(row,true);
            using(var tag=new ResultBuffer(new TypedValue(1001,RowApp),new TypedValue(1000,"1")))row.XData=tag;
            return id;
        }
        IEnumerable<ObjectId> Members(ObjectId id){
            foreach(ObjectId item in Get<BlockTableRecord>(id)){
                if(Get<Entity>(item) is BlockReference br&&Sign.Metadata(br)!=null)yield return item;
            }
        }
        internal Sign ChooseCoach(BlockReference row,Func<string[],int> choose){
            var members=Members(row.BlockTableRecord).Select(id=>Get<BlockReference>(id))
                .OrderBy(b=>b.Position.X).ToArray();
            if(members.Length==0)throw new ArgumentException("此编组没有可编辑的车厢位置标。");
            string Label(BlockReference member,int i){
                var s=Sign.Read(member);
                return (i+1)+"　"+s.Pages[s.State];
            }
            int index=choose(members.Select(Label).ToArray());
            if(index<0)throw new OperationCanceledException();
            var sign=Load(members[index].ObjectId);
            sign.CoachContainer=row.ObjectId;
            return sign;
        }

        // Delay isolation until the user commits. Copying a member to the editor
        // or dismissing either dialog must not change the selected row.
        internal void IsolateCoach(Sign sign){
            if(sign.CoachContainer.IsNull)return;
            var br=Get<BlockReference>(sign.CoachContainer);
            var row=Get<BlockTableRecord>(br.BlockTableRecord);
            Write(br);
            var references=row.GetBlockReferenceIds(true,true);
            if(br.IsNewObject||references.Count!=1||references[0]!=br.ObjectId){
                var copy=NewCoachRow("编组");
                using(var map=new IdMapping()){
                    Db.DeepCloneObjects(new ObjectIdCollection(row.Cast<ObjectId>().ToArray()),copy,map,false);
                    sign.Id=map[sign.Id].Value;
                }
                br.BlockTableRecord=copy;
            }
            br.RecordGraphicsModified(true);
        }

        internal IEnumerable<ObjectId> SelectedRows(IEnumerable<ObjectId> selection,bool wipe,bool add){
            foreach(var id in selection){
                var br=Get<BlockReference>(id);
                if(br.IsDynamicBlock){yield return id;continue;}
                var row=Get<BlockTableRecord>(br.BlockTableRecord);
                if(!IsCoachRow(row))continue;
                // A copied row may share a definition with an unselected row.
                var members=Members(row.ObjectId).ToArray();
                if(!members.Any(m=>{
                    var s=Sign.Read(Get<BlockReference>(m));return (wipe?s.Wipe:s.Tint)!=add;
                }))continue;
                if(row.GetBlockReferenceIds(true,true).Count>1){
                    var copy=NewCoachRow("编组");
                    using(var map=new IdMapping())
                        Db.DeepCloneObjects(new ObjectIdCollection(row.Cast<ObjectId>().ToArray()),copy,map,false);
                    Write(br);br.BlockTableRecord=copy;
                    members=Members(copy).ToArray();
                }
                foreach(var m in members)yield return m;
            }
        }

        // Load the evaluated native states in one clone operation. Replaying an
        // 82-way visibility action for every position is very costly on large sheets.
        IList<Sign> WithCoachCache(IList<Sign> batch,Action tick)
        {
            var rows=batch.Where(s=>s.Custom==null&&!s.RoundCorners&&s.Inset==null&&s.Mode=="coach"&&s.Size[0]==300&&s.Size[1]==200&&s.Size[4]==100
                &&s.Cn==Sign.DefaultCn&&s.En==Sign.DefaultEn&&!s.Id.IsNull).ToList();
            if(rows.Count<6)return batch;
            int Index(Sign s)=>s.State+Sign.States[s.Kind].Length*s.Appearance;
            var done=new HashSet<Sign>();
            using(var src=new Database(false,true)){
                var path=Path.Combine(Path.GetTempPath(),"XYD-"+Guid.NewGuid().ToString("N")+".dwg");
                using(var data=typeof(Drawing).Assembly.GetManifestResourceStream("XYDSignTool.Rail.CoachStates")){
                    if(data==null)return batch;
                    try{
                        using(var stream=new FileStream(path,FileMode.CreateNew,FileAccess.Write))data.CopyTo(stream);
                        src.ReadDwgFile(path,FileOpenMode.OpenForReadAndAllShare,true,"");
                        src.CloseInput(true);
                    }finally{if(File.Exists(path))File.Delete(path);}
                }
                using(var tx=src.TransactionManager.StartTransaction()){
                    var source=new Drawing(src,tx);
                    var states=source.All().Select(id=>Sign.Read(source.Get<BlockReference>(id))).ToDictionary(Index);
                    if(rows.Any(s=>!states.ContainsKey(Index(s))))return batch;
                    var target=Get<BlockTable>(Db.BlockTableId);
                    var definitions=target.Cast<ObjectId>().Select(id=>Get<BlockTableRecord>(id)).ToArray();
                    var used=new HashSet<string>(definitions.Select(b=>b.Name),StringComparer.OrdinalIgnoreCase);
                    var samples=states.Values.GroupBy(s=>s.Appearance).Select(g=>g.First()).ToList();
                    foreach(var s in samples){
                        var block=source.Get<BlockTableRecord>(source.Get<BlockReference>(s.Id).DynamicBlockTableRecord);
                        Write(block);block.Name="XYD_"+Guid.NewGuid().ToString("N");
                    }
                    foreach(var s in samples){
                        var block=source.Get<BlockTableRecord>(source.Get<BlockReference>(s.Id).DynamicBlockTableRecord);
                        if(Sign.Metadata(block)!=s.Signature)return batch;
                        var signature=s.Signature;
                        var same=definitions.FirstOrDefault(b=>!b.IsAnonymous&&b.IsDynamicBlock&&!b.IsFromExternalReference&&Sign.Metadata(b)==signature);
                        string name=same?.Name??Sign.Names[s.Kind]+"_编组"+(s.Tint?"彩":"线")+(s.Wipe?"":"无罩");
                        if(same==null)while(!used.Add(name))name+="_";
                        block.Name=name;
                    }
                    foreach(var space in rows.GroupBy(s=>Get<BlockReference>(s.Id).OwnerId)){
                        foreach(var pack in space.GroupBy(Index).SelectMany(g=>g.Select((s,i)=>new {s,i})).GroupBy(v=>v.i)){
                            var pairs=pack.Select(v=>new {Model=v.s,Id=states[Index(v.s)].Id}).ToList();
                            tick?.Invoke();
                            using(var map=new IdMapping()){
                                src.WblockCloneObjects(new ObjectIdCollection(pairs.Select(p=>p.Id).ToArray()),space.Key,map,DuplicateRecordCloning.Ignore,false);
                                var order=Get<DrawOrderTable>(Get<BlockTableRecord>(space.Key).DrawOrderTableId);Write(order);
                                foreach(var item in pairs){
                                    tick?.Invoke();
                                    var s=item.Model;
                                    var old=Get<BlockReference>(s.Id);
                                    var br=Get<BlockReference>(map[item.Id].Value);
                                    if(!br.IsDynamicBlock||Sign.Metadata(Get<BlockTableRecord>(br.DynamicBlockTableRecord))!=s.Signature)
                                        throw new InvalidDataException("车厢位置标的动态定义不符");
                                    Write(br);br.SetPropertiesFrom(old);
                                    br.Normal=old.Normal;br.Rotation=old.Rotation;br.ScaleFactors=old.ScaleFactors;br.Position=old.Position;
                                    s.Save(br);
                                    order.SwapOrder(s.Id,br.ObjectId);Write(old);old.Erase();
                                    s.Id=br.ObjectId;done.Add(s);
                                }
                            }
                        }
                    }
                    tx.Commit();
                }
            }
            return batch.Where(s=>!done.Contains(s)).ToList();
        }
    }
}
