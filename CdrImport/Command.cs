using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Forms;
using Autodesk.AutoCAD.EditorInput;
using Autodesk.AutoCAD.Geometry;
using Autodesk.AutoCAD.GraphicsInterface;
using Autodesk.AutoCAD.Runtime;
using Cad=Autodesk.AutoCAD.ApplicationServices.Application;

namespace XYDSignTool.CdrImport
{
    public sealed class ImportCommand
    {
        [CommandMethod("XYD_CDRIMPORT",CommandFlags.NoBlockEditor)]
        public void Import()
        {
            var doc=Cad.DocumentManager.MdiActiveDocument;
            if (doc==null) return;
            var editor=doc.Editor;
            try
            {
                string file;
                using (var picker=new OpenFileDialog {Title="选择 CorelDRAW 文件",Filter="CorelDRAW 文件 (*.cdr)|*.cdr",RestoreDirectory=true})
                {
                    if (picker.ShowDialog()!=DialogResult.OK) return;
                    file=picker.FileName;
                }
                using (var dialog=new ImportDialog(file))
                {
                    if (Cad.ShowModalDialog(dialog)!=DialogResult.OK) return;
                    var items=dialog.Selection;
                    if(items.Count==0) return;
                    var options=dialog.Options;
                    var jig=new Placement(items,options,editor.CurrentUserCoordinateSystem);
                    if (editor.Drag(jig).Status!=PromptStatus.OK) return;
                    var drawing=new Drawing(doc.Database,options);
                    drawing.Insert(items,jig.Transform);
                    editor.WriteMessage("\n导入 CDR 完成。"+drawing.Report);
                    if (dialog.Report.Length>0) editor.WriteMessage("\n所选页　"+dialog.Report);
                    editor.Regen();
                }
            }
            catch (System.Exception ex)
            {
                editor.WriteMessage("\n导入 CDR 时出错。"+ex.GetBaseException().Message);
            }
        }

        private sealed class Placement : DrawJig
        {
            private readonly List<Point3dCollection> lines=new List<Point3dCollection>();
            private readonly Matrix3d axes;
            private Point3d? point;
            internal Matrix3d Transform => Matrix3d.Displacement((point??Point3d.Origin)-Point3d.Origin)*axes;

            internal Placement(List<Item> items,Settings settings,Matrix3d ucs)
            {
                var cs=ucs.CoordinateSystem3d;
                axes=Matrix3d.AlignCoordinateSystem(Point3d.Origin,Vector3d.XAxis,Vector3d.YAxis,Vector3d.ZAxis,
                    Point3d.Origin,cs.Xaxis,cs.Yaxis,cs.Zaxis);
                Box box=Artwork.Bounds(items);
                V anchor=box.Anchor(settings.Anchor);
                void Add(IEnumerable<V> path)
                {
                    var points=new Point3dCollection();
                    foreach(var p in path) points.Add(new Point3d((p.X-anchor.X)*settings.Scale,(p.Y-anchor.Y)*settings.Scale,0));
                    if(points.Count>1) lines.Add(points);
                }
                Add(box.Corners.Concat(new[]{box.Min}));
                int budget=3000;
                foreach (var item in items.OrderByDescending(i=>i.Bounds.W*i.Bounds.H))
                {
                    if (item.Text!=null)
                    {
                        Add(item.Bounds.Corners.Concat(new[]{item.Bounds.Min}));
                        budget-=5;
                    }
                    else foreach(var path in item.Paths)
                    {
                        if (budget<=0) return;
                        int skip=Math.Max(1,path.Preview.Count/80);
                        Add(path.Preview.Where((p,i)=>i%skip==0 || i==path.Preview.Count-1));
                        budget-=path.Preview.Count/skip+1;
                    }
                    if(budget<=0) break;
                }
            }

            protected override SamplerStatus Sampler(JigPrompts prompts)
            {
                var result=prompts.AcquirePoint(new JigPromptPointOptions("\n指定 CDR 插入点（Esc 取消）")
                    {UserInputControls=UserInputControls.Accept3dCoordinates|UserInputControls.GovernedByOrthoMode});
                if (result.Status!=PromptStatus.OK) return SamplerStatus.Cancel;
                if (point.HasValue && result.Value.IsEqualTo(point.Value)) return SamplerStatus.NoChange;
                point=result.Value;
                return SamplerStatus.OK;
            }

            protected override bool WorldDraw(WorldDraw draw)
            {
                var g=draw.Geometry;
                g.PushModelTransform(Transform);
                try { foreach (var line in lines) g.Polyline(line,Vector3d.ZAxis,IntPtr.Zero); }
                finally { g.PopModelTransform(); }
                return true;
            }
        }
    }
}
