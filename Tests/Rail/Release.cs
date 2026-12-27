using System;
using System.IO;
using System.Linq;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.Geometry;
using Autodesk.AutoCAD.Runtime;

public class RailRelease
{
    [CommandMethod("XYDRAILPROOF")]
    public static void Proof()
    {
        var dir=Path.GetDirectoryName(typeof(RailRelease).Assembly.Location);
        var report=Path.Combine(dir,"proof.txt");
        File.WriteAllText(report,"DWG sample checks\n");
        foreach(var name in new[]{"samples","color","outline","both","both_t3"}){
            try{
                using(var db=new Database(false,true)){
                    db.ReadDwgFile(Path.Combine(dir,name+".dwg"),FileOpenMode.OpenForReadAndAllShare,true,"");
                    db.CloseInput(true);
                    using(var tr=db.TransactionManager.StartTransaction()){
                        var vpt=(ViewportTable)tr.GetObject(db.ViewportTableId,OpenMode.ForRead);
                        var v=(ViewportTableRecord)tr.GetObject(vpt["*Active"],OpenMode.ForWrite);
                        File.AppendAllText(report,name+" "+db.OriginalFileVersion+" view "+v.CenterPoint+" "+v.Width+" "+v.Height+"\n");
                        v.CenterPoint=new Point2d(8675,-3400);v.Height=12950;v.Width=22900;v.GridEnabled=false;
                        tr.Commit();
                    }
                    if(name!="both_t3")db.SaveAs(Path.Combine(dir,name+"-view.dwg"),DwgVersion.AC1032);
                    using(var tr=db.TransactionManager.StartTransaction()){
                        var b=(BlockTableRecord)tr.GetObject(SymbolUtilityServices.GetBlockModelSpaceId(db),OpenMode.ForRead);
                        int count=0;
                        foreach(ObjectId id in b){
                            var br=tr.GetObject(id,OpenMode.ForRead) as BlockReference;
                            if(br==null)continue;
                            var def=(BlockTableRecord)tr.GetObject(br.DynamicBlockTableRecord,OpenMode.ForRead);
                            if(!br.IsDynamicBlock||def.Explodable||def.BlockScaling!=BlockScaling.Uniform)throw new InvalidDataException("protection");
                            using(var data=br.GetXDataForApplication("XYD_RAIL_V2"))
                                if(data==null)throw new InvalidDataException("metadata");
                            br.UpgradeOpen();
                            var state=br.DynamicBlockReferencePropertyCollection.Cast<DynamicBlockReferenceProperty>().Single(p=>p.PropertyName=="标识状态");
                            var vs=state.GetAllowedValues();var old=state.Value;state.Value=vs[(Array.IndexOf(vs,old)+1)%vs.Length];state.Value=old;
                            foreach(DynamicBlockReferenceProperty p in br.DynamicBlockReferencePropertyCollection){
                                if(!p.PropertyName.EndsWith("横向图长"))continue;
                                double w=(double)p.Value;p.Value=w*.65;p.Value=w;
                            }
                            if(!Equals(state.Value,old))throw new InvalidDataException("visibility");
                            count++;
                        }
                        File.AppendAllText(report,"reopened references "+count+"\n");
                        tr.Abort();
                    }
                }
            }catch(System.Exception e){File.AppendAllText(report,e.ToString()+"\n");}
        }
    }
}
