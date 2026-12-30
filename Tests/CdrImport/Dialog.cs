using System;
using System.IO;
using System.Drawing;
using System.Windows.Forms;
using System.Reflection;
using System.Linq;
using System.Threading;
using XYDSignTool.CdrImport;
class TestDialog
{
    static T Field<T>(object o,string name) => (T)o.GetType().GetField(name,BindingFlags.Instance|BindingFlags.NonPublic).GetValue(o);
    static void Check(bool ok,string msg){ if (!ok) throw new Exception(msg); Console.WriteLine("PASS "+msg); }
    [STAThread] static void Main()
    {
        Application.EnableVisualStyles();
        try
        {
            string missing=Guid.NewGuid().ToString("N")+".cdr";
            try { new CorelReader(CancellationToken.None,s=>{}).Read(missing,1); throw new Exception("missing file"); }
            catch(FileNotFoundException){Check(true,"missing CDR file handled");}
            var art=new CorelReader(CancellationToken.None,s=>{}).Read("parking.cdr",1);
            using(var dialog=new ImportDialog("测试用.cdr"))
            {
                var size=Field<TextBox[]>(dialog,"dimensions");
                var pages=Field<ComboBox>(dialog,"pages");
                dialog.Opacity=0;
                dialog.ShowInTaskbar=false;
                Field<System.Collections.Generic.Dictionary<int,Artwork>>(dialog,"cache")[1]=art;
                dialog.Show();
                Application.DoEvents();
                typeof(ImportDialog).GetMethod("Display",BindingFlags.Instance|BindingFlags.NonPublic).Invoke(dialog,new[]{art});
                size[1].Text="3000";
                Check(Math.Abs(dialog.Options.Scale*Artwork.Bounds(art.Items).W-3000)<.001,"linked width");
                size[2].Text="1800";
                Check(Math.Abs(dialog.Options.Scale*Artwork.Bounds(art.Items).H-1800)<.001,"linked height");
                size[0].Text="-1";
                Check(!Field<Button>(dialog,"ok").Enabled,"reject negative");
                size[0].Text="1";
                Check(Field<Button>(dialog,"ok").Enabled && dialog.Selection.Count==art.Items.Count,"all page");
                using(var bmp=new Bitmap(dialog.Width,dialog.Height)){dialog.DrawToBitmap(bmp,new Rectangle(Point.Empty,dialog.Size));bmp.Save("dialog.png");}
                var preview=Field<Preview>(dialog,"preview");
                var down=typeof(Preview).GetMethod("OnMouseDown",BindingFlags.Instance|BindingFlags.NonPublic);
                var up=typeof(Preview).GetMethod("OnMouseUp",BindingFlags.Instance|BindingFlags.NonPublic);
                MouseEventArgs At(int x,int y)=>new MouseEventArgs(MouseButtons.Left,1,x*preview.Width/484,y*preview.Height/375,0);
                down.Invoke(preview,new object[]{At(75,73)});
                up.Invoke(preview,new object[]{At(139,171)});
                int contained=preview.Selected.Count;
                down.Invoke(preview,new object[]{At(139,171)});
                up.Invoke(preview,new object[]{At(75,73)});
                Check(contained>0 && contained<preview.Selected.Count && preview.Selected.Count<art.Items.Count,"real preview window and crossing");
                preview.SelectAll();
                dialog.Controls.OfType<RadioButton>().First(r=>r.AccessibleName=="右上角").Checked=true;
                Check(dialog.Options.Anchor==2 && preview.AnchorIndex==2,"anchor selection");
                preview.Selected.Clear();
                preview.Selected.Add(new Item { Text=new LabelData { Font="XYD Missing Font 999" } });
                using(var timer=new System.Windows.Forms.Timer { Interval=100 })
                {
                    timer.Tick+=(s,e)=>{
                        var f=Application.OpenForms.Cast<Form>().FirstOrDefault(q=>q.Text=="选择替代字体");
                        if(f==null)return;
                        f.Controls.OfType<ComboBox>().First().SelectedItem="Arial";
                        ((Button)f.AcceptButton).PerformClick();
                    };
                    timer.Start();
                    typeof(ImportDialog).GetMethod("ResolveFonts",BindingFlags.Instance|BindingFlags.NonPublic).Invoke(dialog,null);
                    Check(dialog.Options.FontFor("XYD Missing Font 999")=="Arial","font substitution");
                }
                dialog.Close();
            }
            dynamic c=Activator.CreateInstance(Type.GetTypeFromProgID("CorelDRAW.Application"));
            dynamic previous=c.Documents.Count>0 ? c.ActiveDocument : null;
            dynamic d=c.CreateDocument();
            string file=Path.GetFullPath("two-"+Guid.NewGuid().ToString("N")+".cdr");
            try
            {
                d.Unit=3;
                d.ActiveLayer.CreateRectangle2(10d,10d,30d,8d);
                d.AddPages(1); d.Pages[2].Activate();
                d.ActiveLayer.CreateEllipse2(50d,60d,10d,10d);
                d.ActiveLayer.CreateLineSegment(5d,9d,33d,9d).Outline.Width=1.5;
                d.SaveAs(file,c.CreateStructSaveAsOptions());
                d.ActiveLayer.CreateLineSegment(1d,2d,3d,4d);
                var p1=new CorelReader(CancellationToken.None,s=>{}).Read(file,1);
                var p2=new CorelReader(CancellationToken.None,s=>{}).Read(file,2);
                Check(p1.Count==2&&p1.Items.Count==1&&p2.Items.Count==2&&p2.Items.Any(i=>i.Width==1.5),"two pages with wide line");
                Check(d.Dirty && d.ActivePage.Shapes.Count==3 && c.ActiveDocument.FullFileName==file,"preserve unsaved changes");
                var token=new CancellationTokenSource();
                try { new CorelReader(token.Token,s=>{if(s.Contains(" / "))token.Cancel();}).Read(file,2); throw new Exception("cancel"); }
                catch(OperationCanceledException) { Check(c.ActiveDocument.FullFileName==file && d.Dirty,"cancel after read begins"); }
            }
            finally { d.Dirty=false; d.Close(); if(previous!=null)previous.Activate(); }
        }
        catch(Exception ex){Console.WriteLine("FAIL "+ex);Environment.ExitCode=1;}
    }
}
