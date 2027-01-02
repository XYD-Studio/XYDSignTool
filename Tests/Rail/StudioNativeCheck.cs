// Compile this separately with only Autodesk references. Never link it to the plugin.
using System;
using System.IO;
using System.Linq;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.Runtime;
using Ap=Autodesk.AutoCAD.ApplicationServices.Core.Application;

public class StudioNativeCheck
{
    static string Folder=>Path.GetDirectoryName(typeof(StudioNativeCheck).Assembly.Location);
    static void Log(string message)=>File.AppendAllText(Path.Combine(Folder,"native.txt"),message+"\n");
    static void Check(bool ok,string reason){if(!ok)throw new InvalidDataException(reason);}
    [CommandMethod("XYDNATIVEONLY")]
    public void Execute(){
        File.WriteAllText(Path.Combine(Folder,"native.txt"),"");
        try{
            Check(!AppDomain.CurrentDomain.GetAssemblies().Any(a=>a.GetType("XYDSignTool.Rail.Sign",false)!=null),"XYD is already loaded");
            var db=Ap.DocumentManager.MdiActiveDocument.Database;
            int n=0;
            using(var t=db.TransactionManager.StartTransaction()){
                foreach(ObjectId id in (BlockTableRecord)t.GetObject(SymbolUtilityServices.GetBlockModelSpaceId(db),OpenMode.ForRead)){
                    if(!(t.GetObject(id,OpenMode.ForRead) is BlockReference br)||!br.IsDynamicBlock)continue;
                    br.UpgradeOpen();
                    var props=br.DynamicBlockReferencePropertyCollection.Cast<DynamicBlockReferenceProperty>().ToArray();
                    var state=props.Single(p=>p.PropertyName=="标识状态");
                    bool screen=props.Any(p=>p.PropertyName=="单牌横向图长");
                    var width=props.Single(p=>p.PropertyName==(screen?"单牌":"外框")+"横向图长");
                    var height=props.Single(p=>p.PropertyName==(screen?"单牌":"外框")+"纵向图长");
                    var selected=state.Value;
                    var list=state.GetAllowedValues();Check(list.Length>=1,"missing state");
                    foreach(var value in list){
                        state.Value=value;
                        Check(state.Value.Equals(value),"invalid state");
                    }
                    state.Value=selected;
                    if(screen){
                        double Span(){var b=br.GeometricExtents;return b.MaxPoint.X-b.MinPoint.X;}
                        var display=props.Single(p=>p.PropertyName=="屏幕横向图长");
                        double before=Span(),board=(double)width.Value;
                        display.Value=(double)display.Value+210;
                        Check(Span()>before+200&&(double)width.Value==board,"screen stretch changed static width or failed "+before+" -> "+Span());
                        before=Span();
                        width.Value=board+120;
                        Check(Span()>before+110,"static stretch failed");
                        Log("PASS "+br.Handle+"  "+list.Length+" states, independent screen and board grips");
                        n++;continue;
                    }
                    width.Value=(double)width.Value+220;
                    height.Value=(double)height.Value+120;
                    var ext=br.GeometricExtents;
                    Check(Math.Abs(ext.MaxPoint.X-ext.MinPoint.X-(double)width.Value)<.1,"width mismatch "+ext);
                    Check(Math.Abs(ext.MaxPoint.Y-ext.MinPoint.Y-(double)height.Value)<.1,"height mismatch "+ext);
                    Log("PASS "+br.Handle+"  "+list.Length+" states, native stretch "+width.Value+" x "+height.Value);
                    n++;
                }
                Check(n>0,"no dynamic block");t.Commit();
            }
            using(var copy=db.Wblock())copy.SaveAs(Path.Combine(Folder,"native-grips.dwg"),DwgVersion.AC1032);
            Log("COMPLETE "+n);
        }catch(System.Exception ex){Log("FAIL "+ex);}
    }
}
