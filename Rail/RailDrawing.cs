using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Threading.Tasks;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.Geometry;
using Autodesk.AutoCAD.GraphicsInterface;
using Db = Autodesk.AutoCAD.DatabaseServices;
using Exception=System.Exception;

namespace XYDSignTool.Rail
{
    internal sealed class Drawing
    {
        internal readonly Database Db;
        internal readonly Transaction Tr;
        internal Drawing(Database db,Transaction tr){Db=db;Tr=tr;}
        internal T Get<T>(ObjectId id) where T:DBObject => (T)Tr.GetObject(id,OpenMode.ForRead);
        internal static void Write(DBObject o){if(!o.IsWriteEnabled)o.UpgradeOpen();}
        void Register()
        {
            var table=Get<RegAppTable>(Db.RegAppTableId);
            if(table.Has(Sign.AppId))return;
            Write(table);var id=new RegAppTableRecord{Name=Sign.AppId};
            table.Add(id);Tr.AddNewlyCreatedDBObject(id,true);
        }
        internal IEnumerable<ObjectId> All()
        {
            var block=Autodesk.AutoCAD.Runtime.RXObject.GetClass(typeof(BlockReference));
            foreach(ObjectId id in Get<BlockTable>(Db.BlockTableId)){
                var b=Get<BlockTableRecord>(id);
                if(!b.IsLayout||b.IsFromExternalReference)continue;
                foreach(ObjectId item in b)
                    if(item.ObjectClass==block&&Sign.Metadata(Get<BlockReference>(item))!=null)yield return item;
            }
        }
        internal Sign Load(ObjectId id,bool reconcile=true)
        {
            var br=Tr.GetObject(id,OpenMode.ForRead) as BlockReference;
            var s=Sign.Read(br);if(s==null)return null;
            if(reconcile)s.Reconcile(Tr,br,out _);
            else s.Parameters(br,false);
            return s;
        }
        internal void CurrentFonts(Sign s)
        {
            var table=Get<TextStyleTable>(Db.TextStyleTableId);
            foreach(var name in new[]{Sign.Chinese,Sign.English})if(table.Has(name)){
                var style=Get<TextStyleTableRecord>(table[name]);
                string face=style.Font.TypeFace;
                if(string.IsNullOrWhiteSpace(face))continue;
                if(name==Sign.Chinese)s.Cn=face=="HYZhongHeiJ"?Sign.DefaultCn:face;
                else s.En=face;
            }
        }
        void Style(string name,string family,bool cn)
        {
            var table=Get<TextStyleTable>(Db.TextStyleTableId);
            TextStyleTableRecord st;
            if(!table.Has(name)){
                Write(table);st=new TextStyleTableRecord{Name=name};table.Add(st);Tr.AddNewlyCreatedDBObject(st,true);
            }else st=Get<TextStyleTableRecord>(table[name]);
            string file=null;
            if(family==Sign.DefaultCn){
                file=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),@"Microsoft\Windows\Fonts\f017.ttf");
                if(!File.Exists(file))file="f017.ttf";
            }else if(family==Sign.DefaultEn)file="arial.ttf";
            if(st.Font.TypeFace==family && (file==null||st.FileName==file))return;
            Write(st);
            if(file!=null)st.FileName=file;
            st.Font=new FontDescriptor(family,false,false,cn?134:0,34);
        }
        internal void Styles(Sign s){Style(Sign.Chinese,s.Cn,true);Style(Sign.English,s.En,false);}
        sealed class Job
        {
            internal string Name,Path;
            internal Sign Model;
            internal ObjectId Definition;
        }
        ObjectId Import(Job j)
        {
            using(var src=new Database(false,true)){
                src.DxfIn(j.Path,j.Path+".log");
                using(var t=src.TransactionManager.StartTransaction()){
                    var source=((BlockTable)t.GetObject(src.BlockTableId,OpenMode.ForRead))[j.Name];
                    using(var map=new IdMapping()){
                        src.WblockCloneObjects(new ObjectIdCollection(new[]{source}),Db.BlockTableId,map,DuplicateRecordCloning.Ignore,false);
                        var def=Get<BlockTableRecord>(map[source].Value);
                        if(!def.IsDynamicBlock||def.Explodable||def.BlockScaling!=BlockScaling.Uniform)
                            throw new InvalidDataException(j.Name+" 动态图块校验失败");
                        if(j.Model.Wipe&&!def.Cast<ObjectId>().Any(i=>Tr.GetObject(i,OpenMode.ForRead) is Wipeout))
                            throw new InvalidDataException("CAD 未能读取原生 WIPEOUT 遮罩");
                        Write(def);Sign.Mark(def,j.Model.Signature);
                        t.Commit();
                        return def.ObjectId;
                    }
                }
            }
        }
        static void EnsureWipeout()
        {
            // Loading the image object enabler before DXFIN prevents proxy wipeouts.
            using(var mask=new Wipeout()){}
        }
        internal Dictionary<string,ObjectId> Prepare(IEnumerable<Sign> input,Action progress=null)
        {
            var models=input.GroupBy(s=>s.Key).Select(g=>g.First()).ToList();
            var result=new Dictionary<string,ObjectId>();
            if(models.Count==0)return result;
            Register();
            if(models.Any(m=>m.Wipe))EnsureWipeout();
            var live=models.FirstOrDefault(s=>s.Mask!=s.Full);
            if(live!=null)Styles(live);
            var names=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var known=new Dictionary<string,ObjectId>();
            foreach(ObjectId id in Get<BlockTable>(Db.BlockTableId)){
                var def=Get<BlockTableRecord>(id);names.Add(def.Name);
                if(def.IsAnonymous||def.IsLayout||!def.IsDynamicBlock||def.IsFromExternalReference)continue;
                string key=Sign.Metadata(def);if(key!=null)known[key]=id;
            }
            var todo=new List<Job>();
            var dir=Path.Combine(Path.GetTempPath(),"XYD-"+Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try{
                int[] counter=new int[Sign.Names.Length];
                foreach(var s in models){
                    s.Validate();
                    if(known.TryGetValue(s.Signature,out var id)){result[s.Key]=id;continue;}
                    string root=Sign.Names[s.Kind],name=root;
                    while(!names.Add(name))name=root+"_"+(++counter[s.Kind]).ToString("000");
                    todo.Add(new Job{Model=s,Name=name,Path=Path.Combine(dir,todo.Count+".dxf")});
                }
                // No AutoCAD objects on workers. Bound both scratch storage and parallelism.
                int threads=Math.Min(4,Math.Max(1,Environment.ProcessorCount/2));
                for(int i=0;i<todo.Count;i+=12){
                    var chunk=todo.GetRange(i,Math.Min(12,todo.Count-i));
                    Parallel.ForEach(chunk,new ParallelOptions{MaxDegreeOfParallelism=threads},j=>Native.Build(j.Model,j.Name,j.Path));
                    foreach(var j in chunk){
                        progress?.Invoke();
                        j.Definition=Import(j);result[j.Model.Key]=j.Definition;
                        File.Delete(j.Path);
                    }
                }
                return result;
            }finally{try{Directory.Delete(dir,true);}catch(IOException){}catch(UnauthorizedAccessException){}}
        }
        internal BlockReference Place(Sign s,ObjectId def,Point3d point,ObjectId space)
        {
            s.Validate();
            var master=Get<BlockTableRecord>(def);
            var owner=Get<BlockTableRecord>(space);Write(owner);
            var br=new BlockReference(point,def);
            br.SetDatabaseDefaults(Db);
            BlockReference old=null;
            if(!s.Id.IsNull){
                old=Get<BlockReference>(s.Id);
                br.SetPropertiesFrom(old);
                br.Normal=old.Normal;br.Rotation=old.Rotation;br.ScaleFactors=old.ScaleFactors;br.Position=old.Position;
            }
            owner.AppendEntity(br);Tr.AddNewlyCreatedDBObject(br,true);
            foreach(ObjectId id in master){
                if(!(Tr.GetObject(id,OpenMode.ForRead) is AttributeDefinition ad)||ad.Constant)continue;
                var at=new AttributeReference();
                at.SetAttributeFromBlock(ad,br.BlockTransform);at.TextString=ad.TextString;
                br.AttributeCollection.AppendAttribute(at);Tr.AddNewlyCreatedDBObject(at,true);
                at.AdjustAlignment(Db);
            }
            s.Parameters(br,true);s.Update(Tr,br);
            if(old!=null) {
                var order=Get<DrawOrderTable>(owner.DrawOrderTableId);
                Write(order);order.SwapOrder(old.ObjectId,br.ObjectId);
                Write(old);old.Erase();
            }
            s.Id=br.ObjectId;
            return br;
        }
        internal void Replace(IList<Sign> batch,Action tick=null)
        {
            var defs=Prepare(batch,tick);
            foreach(var s in batch){
                tick?.Invoke();
                var br=Get<BlockReference>(s.Id);
                Place(s,defs[s.Key],br.Position,br.OwnerId);
            }
        }
        internal int PlaceLibrary(Point3d start,Action tick=null)
        {
            var signs=Enumerable.Range(0,Sign.Names.Length).Select(i=>new Sign(i)).ToList();
            foreach(var s in signs)CurrentFonts(s);
            var defs=Prepare(signs,tick);
            int n=0;
            foreach(var s in signs){
                for(int i=0;i<Sign.States[s.Kind].Length;i++){
                    tick?.Invoke();
                    s.Id=ObjectId.Null;s.State=i;
                    s.DefaultDimensions();
                    var pt=start+new Vector3d(n%4*10300,-n/4*1750,0);
                    if(s.Mode=="floor")pt+=new Vector3d(0,-650,0);
                    Place(s,defs[s.Key],pt,Db.CurrentSpaceId);
                    n++;
                }
            }
            return n;
        }
        internal void Refresh(IEnumerable<ObjectId> ids,bool upgrade=false)
        {
            var batch=new List<Sign>();
            foreach(var id in ids){
                if(!id.IsValid||id.IsErased||id.IsEffectivelyErased||id.Database!=Db)continue;
                var br=Tr.GetObject(id,OpenMode.ForRead) as BlockReference;
                var s=Sign.Read(br);
                if(s==null)continue;
                bool changed=s.Reconcile(Tr,br,out bool rebuild);
                if(!changed&&!(upgrade&&s.Legacy))continue;
                if(rebuild||s.Legacy)batch.Add(s);else s.Update(Tr,br);
            }
            Replace(batch);
        }
    }
}
