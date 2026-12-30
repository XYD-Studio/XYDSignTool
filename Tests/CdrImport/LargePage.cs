using System;
using System.IO;
using System.Diagnostics;
using System.Linq;
using System.Windows.Forms;
using System.Drawing;
using System.Threading;
using XYDSignTool.CdrImport;

class LargePage
{
    [STAThread] static int Main()
    {
        var watch=Stopwatch.StartNew();
        try
        {
            var stop=new CancellationTokenSource();
            var page=new CorelReader(stop.Token,s=>{
                if(s.Contains("逐项")){Console.WriteLine(s);stop.Cancel();}
                if(!s.Contains(" / ") || s.Contains("　1 /") || s.Contains("　201 /"))
                    Console.WriteLine(watch.Elapsed+" "+s);
            }).Read("railway.cdr",1);
            Console.WriteLine(watch.Elapsed+" fast="+page.Fast+" items="+page.Items.Count+" labels="+page.Items.Count(i=>i.Text!=null)+" "+page.Report);
            Console.WriteLine("Groups "+page.Items.Select(i=>i.Group).Where(i=>i!=0).Distinct().Count());
            foreach(var i in page.Items.Where(i=>i.Text!=null).Take(6))
                Console.WriteLine(i.Text.Value+" "+i.Text.Font+" "+i.Bounds.W+" x "+i.Bounds.H);
            using (var view=new Preview { Width=1440,Height=1000 })
            using (var bmp=new Bitmap(view.Width,view.Height))
            {
                view.ShowPage(page);
                view.DrawToBitmap(bmp,view.ClientRectangle);
                Console.WriteLine("preview "+watch.Elapsed);
                bmp.Save("rail-preview.png");
            }
            var again=Stopwatch.StartNew();
            var cached=new CorelReader(stop.Token,s=>{}).Read("railway.cdr",1);
            using(var view=new Preview {Width=1440,Height=1000})
            using(var bmp=new Bitmap(view.Width,view.Height))
            {
                view.ShowPage(cached);
                view.DrawToBitmap(bmp,view.ClientRectangle);
            }
            Console.WriteLine("cached preview "+again.Elapsed);
            if(cached!=page || !page.Fast || page.Items.Count(i=>i.Text!=null)!=438) throw new Exception("large page mismatch");
            Console.WriteLine("PASS railway");
            return 0;
        }
        catch(Exception ex){Console.WriteLine(ex.ToString());return 1;}
    }
}
