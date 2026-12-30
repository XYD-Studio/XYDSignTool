using System;
using System.IO;
using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.PlottingServices;
using Autodesk.AutoCAD.Runtime;
public class CheckPlot
{
    [CommandMethod("XYD_CDR_PLOT")]
    public void PrintSample()
    {
        var doc=Application.DocumentManager.MdiActiveDocument;
        var path=Environment.GetEnvironmentVariable("XYD_PLOT_RESULT");
        if(string.IsNullOrWhiteSpace(path))return;
        try
        {
            doc.Editor.Command("_.ZOOM","_Extents");
            using(var tr=doc.Database.TransactionManager.StartTransaction())
            using(var settings=new PlotSettings(true))
            using(var info=new PlotInfo())
            {
                var layout=(Layout)tr.GetObject(LayoutManager.Current.GetLayoutId(LayoutManager.Current.CurrentLayout),OpenMode.ForRead);
                settings.CopyFrom(layout);
                var v=PlotSettingsValidator.Current;
                v.SetPlotConfigurationName(settings,"DWG To PDF.pc3","ISO_A3_(297.00_x_420.00_MM)");
                v.RefreshLists(settings);
                v.SetPlotRotation(settings,PlotRotation.Degrees090);
                v.SetPlotType(settings,Autodesk.AutoCAD.DatabaseServices.PlotType.Extents);
                v.SetUseStandardScale(settings,true);
                v.SetStdScaleType(settings,StdScaleType.ScaleToFit);
                v.SetPlotCentered(settings,true);
                settings.PlotPlotStyles=false;
                info.Layout=layout.ObjectId; info.OverrideSettings=settings;
                new PlotInfoValidator{MediaMatchingPolicy=MatchingPolicy.MatchEnabled}.Validate(info);
                using(var engine=PlotFactory.CreatePublishEngine())
                using(var page=new PlotPageInfo())
                {
                    engine.BeginPlot(null,null);
                    engine.BeginDocument(info,doc.Name,null,1,true,path);
                    engine.BeginPage(page,info,true,null);
                    engine.BeginGenerateGraphics(null);
                    engine.EndGenerateGraphics(null);
                    engine.EndPage(null);
                    engine.EndDocument(null);
                    engine.EndPlot(null);
                }
                var styles=(TextStyleTable)tr.GetObject(doc.Database.TextStyleTableId,OpenMode.ForRead);
                foreach(ObjectId id in styles)
                {
                    var st=(TextStyleTableRecord)tr.GetObject(id,OpenMode.ForRead);
                    if(st.Name.StartsWith("XYD_CDR"))File.AppendAllText(path+".log",st.Name+" "+st.FileName+" "+st.Font.TypeFace+" "+st.Font.CharacterSet+"\n");
                }
            }
        }
        catch(System.Exception ex){ File.AppendAllText(path+".log",ex.ToString()); }
    }
}
