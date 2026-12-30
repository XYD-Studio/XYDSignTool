using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.Geometry;
using Autodesk.AutoCAD.Runtime;
using XYDSignTool.CdrImport;

public partial class CdrTests
{
    static readonly string[] Captions={"Left","Center","Right"};
    static void CreateAlignmentSample(string path)
    {
        dynamic app=Activator.CreateInstance(Type.GetTypeFromProgID("CorelDRAW.Application"));
        dynamic previous=app.Documents.Count>0 ? app.ActiveDocument : null;
        dynamic doc=app.CreateDocument();
        try
        {
            doc.Unit=3;
            dynamic layer=doc.ActiveLayer;
            for(int i=0;i<3;i++)
            {
                int mode=new[]{1,3,2}[i];
                double x=20+85*i;
                dynamic single=layer.CreateArtisticText(x,235d,Captions[i]);
                dynamic multi=layer.CreateArtisticText(x,205d,Captions[i]+" caption\rHi");
                dynamic frame=layer.CreateParagraphText(x-26,170d,x+26,130d,Captions[i]+" frame\rHi");
                foreach(dynamic s in new object[]{single,multi,frame})
                {
                    dynamic story=s.Text.Story;
                    story.Font="Arial";
                    story.Size=15f;
                    story.Alignment=mode;
                }
                frame.Text.Frame.VerticalAlignment=i;
                if(i==2) { single.RotationAngle=27d; multi.RotationAngle=27d; }
            }
            dynamic mixed=layer.CreateParagraphText(20d,100d,120d,60d,"First\rSecond\rThird");
            dynamic range=mixed.Text.Story;
            range.Font="Arial"; range.Size=15f; range.Alignment=1;
            range.Paragraphs[2].Alignment=3;
            range.Paragraphs[3].Alignment=2;
            foreach(int mode in new[]{4,5})
            {
                double x=mode==4?20:115;
                dynamic shape=layer.CreateParagraphText(x,55d,x+65,10d,"Align these words in a paragraph.\rText");
                dynamic story=shape.Text.Story;
                story.Font="Arial"; story.Size=15f; story.Alignment=mode;
            }
            doc.SaveAs(path,app.CreateStructSaveAsOptions());
        }
        finally
        {
            doc.Dirty=false;
            doc.Close();
            if(previous!=null) previous.Activate();
        }
    }

    [CommandMethod("XYD_CDR_ALIGNMENT")]
    public void CheckAlignment()
    {
        try
        {
            string source=FileIn("alignment-"+Guid.NewGuid().ToString("N")+".cdr");
            CreateAlignmentSample(source);
            var page=new CorelReader(CancellationToken.None,s=>{}).Read(source,1);
            Log(Path.GetFileName(source)+" "+page.Report);
            Check(!page.Fast && page.Items.Count(i=>i.Text!=null)==12,"CorelDRAW alignment sample");
            var mixed=page.Items.Single(i=>i.Text.Value.StartsWith("First"));
            Check(mixed.Text.LineAlignments.SequenceEqual(
                new[]{LabelAlignment.Left,LabelAlignment.Center,LabelAlignment.Right}),"read mixed paragraphs");
            Check(mixed.Paths.Count>0 && mixed.Bounds.H<25,"mixed text fitted to glyphs, not the empty frame");
            Run(page,"alignment",new Settings());
            using(var db=new Database(false,true))
            {
                db.ReadDwgFile(FileIn("alignment.dwg"),FileOpenMode.OpenForReadAndAllShare,true,"");
                db.CloseInput(true);
                var old=HostApplicationServices.WorkingDatabase;
                HostApplicationServices.WorkingDatabase=db;
                try
                {
                    using(var tr=db.TransactionManager.StartTransaction())
                    {
                        var entities=Entities(tr,db.CurrentSpaceId);
                        var notes=entities.OfType<MText>().ToList();
                        for(int i=0;i<3;i++)
                        {
                            string name=Captions[i];
                            var text=entities.OfType<DBText>().Single(t=>t.TextString==name);
                            var sourceItem=page.Items.Single(item=>item.Text.Value==name);
                            var mode=new[]{TextHorizontalMode.TextLeft,TextHorizontalMode.TextCenter,TextHorizontalMode.TextRight}[i];
                            Check(text.HorizontalMode==mode && Math.Abs(text.Rotation-sourceItem.Text.Angle)<1e-6,name+" TEXT justification and angle");
                            var axis=new V(Math.Cos(text.Rotation),Math.Sin(text.Rotation));
                            var pts=sourceItem.Paths.SelectMany(p=>p.Preview).Select(p=>p-new V(210,148.5));
                            var box=Box.Around(pts.Select(p=>new V(p.Dot(axis),p.Dot(axis.Left))));
                            var unrotate=Matrix3d.Rotation(-text.Rotation,Vector3d.ZAxis,Point3d.Origin);
                            text.UpgradeOpen();
                            text.TransformBy(unrotate);
                            var e=text.GeometricExtents;
                            var mid=e.MinPoint+(e.MaxPoint-e.MinPoint)*.5;
                            Check((box.Anchor(4)-new V(mid.X,mid.Y)).Length<.03,name+" TEXT position after reopen");
                            double Edge() => text.GeometricExtents.MinPoint.X*(1-i*.5)+text.GeometricExtents.MaxPoint.X*i*.5;
                            double original=Edge();
                            text.TextString+=" extended";
                            text.AdjustAlignment(db);
                            Check(Math.Abs(Edge()-original)<.04,name+" TEXT alignment fixed after editing");
                            var multi=notes.Single(t=>t.Text.Contains(name+" caption"));
                            var attachment=new[]{AttachmentPoint.MiddleLeft,AttachmentPoint.MiddleCenter,AttachmentPoint.MiddleRight}[i];
                            Check(multi.Attachment==attachment && Math.Abs(multi.Rotation-sourceItem.Text.Angle)<1e-6,
                                name+" artistic MTEXT attachment and angle");
                            var frame=notes.Single(t=>t.Text.Contains(name+" frame"));
                            var framePin=new[]{AttachmentPoint.TopLeft,AttachmentPoint.MiddleCenter,AttachmentPoint.BottomRight}[i];
                            Check(frame.Attachment==framePin && Math.Abs(frame.Width-52)<.01 &&
                                Math.Abs(frame.Location.X-(20+85*i+26*(i-1)-210))<.01,name+" paragraph frame anchor");
                        }
                        var different=notes.Single(t=>t.Text.Contains("First"));
                        var starts=new List<double>();
                        different.ExplodeFragments((fragment,data)=>{
                            starts.Add(fragment.Location.X-different.Location.X);
                            return MTextFragmentCallbackStatus.Continue;
                        });
                        Log(different.Contents+" width "+different.Width+" position "+different.Location+" offsets "+string.Join(", ",starts));
                        Check(starts.Count==3 && Math.Abs(starts[0])<1 && starts[1]>35 && starts[1]<50 && starts[2]>75,
                            "left, center and right rendered on separate lines of one MTEXT");
                        Check(notes.Any(t=>t.Contents.Contains(@"\pxqj;")) && notes.Any(t=>t.Contents.Contains(@"\pxqd;")),
                            "justified and distributed paragraph formatting");
                    }
                }
                finally { HostApplicationServices.WorkingDatabase=old; }
            }
        }
        catch(System.Exception ex) { Log("FAIL alignment "+ex); }
        Log("DONE");
    }
}
