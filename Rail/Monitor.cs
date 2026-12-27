using System;
using System.Linq;
using System.Collections.Generic;
using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.DatabaseServices;
using Ap=Autodesk.AutoCAD.ApplicationServices.Core.Application;

namespace XYDSignTool.Rail
{
    internal static class Monitor
    {
        static readonly Dictionary<Document,HashSet<ObjectId>> pending=new Dictionary<Document,HashSet<ObjectId>>();
        internal static bool Busy;
        internal static void Start()
        {
            var docs=Ap.DocumentManager;
            docs.DocumentCreated+=Created;
            docs.DocumentToBeDestroyed+=Closing;
            foreach(Document doc in docs)Attach(doc);
            Ap.Idle+=Idle;
        }
        internal static void Stop()
        {
            Ap.Idle-=Idle;
            var docs=Ap.DocumentManager;
            docs.DocumentCreated-=Created;
            docs.DocumentToBeDestroyed-=Closing;
            foreach(var doc in pending.Keys.ToArray())Detach(doc);
        }
        static void Created(object sender,DocumentCollectionEventArgs e)=>Attach(e.Document);
        static void Closing(object sender,DocumentCollectionEventArgs e)=>Detach(e.Document);
        static void Attach(Document doc)
        {
            if(doc==null||pending.ContainsKey(doc))return;
            pending.Add(doc,new HashSet<ObjectId>());
            doc.Database.ObjectModified+=Changed;
            doc.CommandEnded+=Finished;
            doc.CommandCancelled+=Cancelled;
            doc.CommandFailed+=Cancelled;
        }
        static void Detach(Document doc)
        {
            if(!pending.Remove(doc))return;
            doc.Database.ObjectModified-=Changed;
            doc.CommandEnded-=Finished;
            doc.CommandCancelled-=Cancelled;
            doc.CommandFailed-=Cancelled;
        }
        static void Changed(object sender,ObjectEventArgs e)
        {
            if(Busy)return;
            try{
                var id=ObjectId.Null;
                if(e.DBObject is AttributeReference a)id=a.OwnerId;
                else if(e.DBObject is BlockReference br)id=br.ObjectId;
                if(id.IsNull||e.DBObject.IsUndoing)return;
                var doc=Ap.DocumentManager.MdiActiveDocument;
                if(doc!=null&&doc.Database==e.DBObject.Database&&pending.TryGetValue(doc,out var set))set.Add(id);
            }catch(Autodesk.AutoCAD.Runtime.Exception){}
        }
        static void Cancelled(object sender,CommandEventArgs e)
        {
            if(pending.TryGetValue((Document)sender,out var q))q.Clear();
        }
        static void Finished(object sender,CommandEventArgs e)
        {
            string cmd=e.GlobalCommandName.ToUpperInvariant();
            if(cmd=="U"||cmd=="UNDO"||cmd=="REDO"||cmd=="MREDO"||cmd=="OOPS"){Cancelled(sender,e);return;}
            Flush((Document)sender);
        }
        static void Idle(object sender,EventArgs e)
        {
            if(Busy)return;
            var doc=Ap.DocumentManager.MdiActiveDocument;
            if(doc!=null&&pending.TryGetValue(doc,out var set)&&set.Count!=0&&doc.Editor.IsQuiescent)Flush(doc);
        }
        static void Flush(Document doc)
        {
            if(Busy||doc!=Ap.DocumentManager.MdiActiveDocument||!pending.TryGetValue(doc,out var q)||q.Count==0)return;
            var ids=q.ToArray();q.Clear();Busy=true;
            try{
                using(doc.LockDocument())
                using(var tr=doc.Database.TransactionManager.StartTransaction()){
                    new Drawing(doc.Database,tr).Refresh(ids);
                    tr.Commit();
                }
            }catch(System.Exception ex){
                doc.Editor.WriteMessage("\n铁路标识未能刷新，修正后请运行 XYD_RAIL_REFRESH。"+ex.GetBaseException().Message);
            }finally{Busy=false;}
        }
    }
}
