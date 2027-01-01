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
    internal sealed partial class Drawing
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
        internal IEnumerable<ObjectId> All(bool includeOrdinary=false)
        {
            var block=Autodesk.AutoCAD.Runtime.RXObject.GetClass(typeof(BlockReference));
            var seen=new HashSet<ObjectId>();
            foreach(ObjectId id in Get<BlockTable>(Db.BlockTableId)){
                var b=Get<BlockTableRecord>(id);
                if(!b.IsLayout||b.IsFromExternalReference)continue;
                foreach(ObjectId item in b){
                    if(item.ObjectClass!=block)continue;
                    var br=Get<BlockReference>(item);
                    if(Sign.Metadata(br)!=null||includeOrdinary&&!br.IsDynamicBlock&&!Recovery.Find(Tr,br).IsNull)yield return item;
                    else if(!br.IsDynamicBlock&&IsCoachRow(Get<BlockTableRecord>(br.BlockTableRecord))&&seen.Add(br.BlockTableRecord))
                        foreach(var child in Members(br.BlockTableRecord))yield return child;
                }
            }
        }
        internal Sign Load(ObjectId id,bool reconcile=true)
        {
            var br=Tr.GetObject(id,OpenMode.ForRead) as BlockReference;
            var s=Sign.Read(br);if(s==null)return null;
            Recovery.Read(Tr,br,s);
            Recovery.Capture(Tr,br,s);
            if(reconcile)s.Reconcile(Tr,br,out _);
            else s.Parameters(br,false);
            return s;
        }
        const string DefaultsKey="XYD_RAIL_INSERT_FONTS";
        internal void CurrentFonts(Sign s)
        {
            if(s.Map.Length==0)return;
            var root=Get<DBDictionary>(Db.NamedObjectsDictionaryId);
            if(root.Contains(DefaultsKey)){
                using(var data=Get<Xrecord>(root.GetAt(DefaultsKey)).Data){
                    var values=data.AsArray();
                    s.Cn=(string)values[0].Value;s.En=(string)values[1].Value;
                }
                return;
            }
            // V2.2 stored drawing-wide changes directly on the two shared styles.
            var table=Get<TextStyleTable>(Db.TextStyleTableId);
            string Read(string name)=>table.Has(name)?Sign.Family(Get<TextStyleTableRecord>(table[name]).Font.TypeFace):null;
            var cn=Read(Sign.Chinese);var en=Read(Sign.English);
            if(!string.IsNullOrWhiteSpace(cn)&&cn!=Sign.DefaultCn)s.Cn=cn;
            if(!string.IsNullOrWhiteSpace(en))s.En=en;
        }
        void SaveDefaults(string cn,string en)
        {
            var root=Get<DBDictionary>(Db.NamedObjectsDictionaryId);
            Xrecord x;
            if(root.Contains(DefaultsKey)){x=Get<Xrecord>(root.GetAt(DefaultsKey));Write(x);}
            else{
                Write(root);x=new Xrecord();root.SetAt(DefaultsKey,x);Tr.AddNewlyCreatedDBObject(x,true);
            }
            using(var data=new ResultBuffer(new TypedValue(1,cn),new TypedValue(1,en)))x.Data=data;
        }
        internal int ApplyFonts(IEnumerable<Sign> targets,string cn,string en,string source,bool remember,Action tick=null)
        {
            var work=targets.Where(s=>s.ChangeFonts(cn,en,source)).ToList();
            Replace(work,tick);
            if(remember&&source==null)SaveDefaults(cn,en);
            return work.Count;
        }
        // Never mutate a shared style. Rename the source DXF styles before cloning
        // so DuplicateRecordCloning.Ignore binds every attribute to its own family.
        string Style(string name,string family,bool cn,LetterStyle snapshot=null)
        {
            var table=Get<TextStyleTable>(Db.TextStyleTableId);
            string stem=name+"-"+string.Concat(family.Select(c=>char.IsLetterOrDigit(c)?c:'_'));
            string key=family==(cn?Sign.DefaultCn:Sign.DefaultEn)?name:stem;
            int suffix=0;
            while(table.Has(key)){
                var existing=Get<TextStyleTableRecord>(table[key]);
                if(snapshot!=null?snapshot.Matches(existing):string.Equals(Sign.Family(existing.Font.TypeFace),Sign.Family(family),StringComparison.OrdinalIgnoreCase))return existing.Name;
                key=stem+"_"+(++suffix);
            }
            Write(table);
            var st=new TextStyleTableRecord{Name=key};table.Add(st);Tr.AddNewlyCreatedDBObject(st,true);
            string file=family==Sign.DefaultCn?"f017.ttf":family==Sign.BusinessCn?"SIMYOU.TTF":family==Sign.DefaultEn?"arial.ttf":null;
            if(file!=null){
                string local=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),@"Microsoft\Windows\Fonts",file);
                st.FileName=File.Exists(local)?local:file;
            }
            st.Font=new FontDescriptor(family,false,false,cn?134:0,34);
            if(snapshot!=null)snapshot.Apply(st);
            return key;
        }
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
                    var styles=(TextStyleTable)t.GetObject(src.TextStyleTableId,OpenMode.ForRead);
                    void Bind(string name,string family,bool cn){
                        var key=Style(name,family,cn);
                        if(name!=key)((TextStyleTableRecord)t.GetObject(styles[name],OpenMode.ForWrite)).Name=key;
                    }
                    if(j.Model.HasLive(false))Bind(Sign.Chinese,j.Model.Cn,true);
                    if(j.Model.HasLive(true))Bind(Sign.English,j.Model.En,false);
                    var source=((BlockTable)t.GetObject(src.BlockTableId,OpenMode.ForRead))[j.Name];
                    using(var map=new IdMapping()){
                        src.WblockCloneObjects(new ObjectIdCollection(new[]{source}),Db.BlockTableId,map,DuplicateRecordCloning.Ignore,false);
                        var def=Get<BlockTableRecord>(map[source].Value);
                        if(!def.IsDynamicBlock||def.Explodable||def.BlockScaling!=BlockScaling.Uniform)
                            throw new InvalidDataException(j.Name+" 动态图块校验失败");
                        if(j.Model.Wipe&&!def.Cast<ObjectId>().Any(i=>Tr.GetObject(i,OpenMode.ForRead) is Wipeout))
                            throw new InvalidDataException("CAD 未能读取原生 WIPEOUT 遮罩");
                        // Two slots can have different frozen faces after partial
                        // outlining followed by a language-wide font change.
                        foreach(ObjectId child in def){
                            if(!(Tr.GetObject(child,OpenMode.ForRead) is AttributeDefinition ad))continue;
                            int slot=Array.FindIndex(j.Model.Map,m=>m[1]==ad.Tag);
                            if(slot<0||j.Model.Outlined(slot))continue;
                            bool chinese=j.Model.Map[slot][2].EndsWith("0");
                            var face=j.Model.Face(slot);
                            j.Model.Styles.TryGetValue(slot,out var style);
                            if(style!=null&&style.Family!=face)style=null;
                            if(style==null&&j.Model.Frozen[slot]==null)continue;
                            string chosen=Style(chinese?Sign.Chinese:Sign.English,face,chinese,style);
                            Write(ad);ad.TextStyleId=Get<TextStyleTable>(Db.TextStyleTableId)[chosen];
                        }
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
                    string root=s.Title;
                    // A clipboard clone must never bind an unrelated same-name definition.
                    root+="_"+Studio.Hash(System.Text.Encoding.UTF8.GetBytes(s.Signature)).Substring(0,12);
                    string name=root;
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
            // A mixed-size number is drawn with outlines. Keep its editable attribute too.
            foreach(int i in s.Indices.Where(i=>i<s.BaseCount&&!s.Outlined(i)&&s.Map[i][1].Contains("编号")&&Proportions.Tail(s.Text[i]))){
                var field=new AttributeReference{Tag=s.Map[i][1],TextString=s.Text[i],Invisible=true,Height=1,Position=br.Position};
                br.AttributeCollection.AppendAttribute(field);Tr.AddNewlyCreatedDBObject(field,true);
            }
            bool ordinary=s.Ordinary;
            s.Ordinary=false;
            s.Parameters(br,true);s.Update(Tr,br);
            s.Ordinary=ordinary;
            if(old!=null) {
                var order=Get<DrawOrderTable>(owner.DrawOrderTableId);
                Write(order);order.SwapOrder(old.ObjectId,br.ObjectId);
                Write(old);old.Erase();
            }
            s.Id=br.ObjectId;
            if(ordinary)return FinalState.Refreeze(this,br,s);
            return br;
        }
        internal void Replace(IList<Sign> batch,Action tick=null)
        {
            if(batch.Count==0)return;
            var pending=WithCoachCache(batch,tick);
            var defs=Prepare(pending,tick);
            foreach(var s in pending){
                tick?.Invoke();
                var br=Get<BlockReference>(s.Id);
                Place(s,defs[s.Key],br.Position,br.OwnerId);
            }
            // Static edits briefly evaluate a dynamic definition. Only discard
            // newly created, unreferenced definitions from this transaction.
            if(pending.Any(s=>s.Ordinary)){
                var unused=new ObjectIdCollection();
                foreach(var id in defs.Values.Distinct()){
                    var master=Get<BlockTableRecord>(id);
                    if(master.IsNewObject&&master.GetBlockReferenceIds(false,true).Count==0)unused.Add(id);
                }
                if(unused.Count==0)return;
                Db.Purge(unused);
                foreach(ObjectId id in unused)Tr.GetObject(id,OpenMode.ForWrite).Erase();
            }
        }
        internal int PlaceCoaches(Sign s,Point3d origin,IEnumerable<int> rows,double gap)
        {
            var def=Prepare(new[]{s})[s.Key];
            int count=0,y=0;
            var groups=s.Pages.Select((v,i)=>new {Name=v.Split('·')[0],Page=i}).GroupBy(v=>v.Name).ToArray();
            foreach(int row in rows.Distinct().OrderBy(r=>r)){
                var container=NewCoachRow(groups[row].Key.Trim());
                int x=0;
                foreach(var item in groups[row]){
                    s.Id=ObjectId.Null;s.State=item.Page;
                    Place(s,def,new Point3d(x++*(s.Size[0]+gap),0,0),container);
                    count++;
                }
                var space=Get<BlockTableRecord>(Db.CurrentSpaceId);Write(space);
                var br=new BlockReference(origin+new Vector3d(0,-y*(s.Size[1]+gap),0),container);
                br.SetDatabaseDefaults(Db);space.AppendEntity(br);Tr.AddNewlyCreatedDBObject(br,true);
                y++;
            }
            return count;
        }
        internal int PlaceLibrary(Point3d start,Action tick=null)
        {
            var signs=Sign.Samples().ToList();
            foreach(var s in signs)CurrentFonts(s);
            var defs=Prepare(signs,tick);
            int n=0;
            foreach(var s in signs){
                tick?.Invoke();
                var pt=start+new Vector3d(n%8*11000,-n/8*3100,0);
                Place(s,defs[s.Key],pt,Db.CurrentSpaceId);
                n++;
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
                Recovery.Read(Tr,br,s);
                bool changed=s.Reconcile(Tr,br,out bool rebuild);
                if(upgrade&&s.RevisedLayout&&(s.CorrectCaptions()||
                    Sign.Metadata(Get<BlockTableRecord>(br.DynamicBlockTableRecord))!=s.Signature))
                    rebuild=changed=true;
                if(!changed&&!(upgrade&&s.Legacy))continue;
                if(rebuild||s.Legacy)batch.Add(s);else s.Update(Tr,br);
            }
            Replace(batch);
        }
    }
}
