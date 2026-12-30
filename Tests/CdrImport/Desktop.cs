using System;
using System.IO;
using System.Text;
using System.Linq;
using System.Runtime.InteropServices;
using System.Collections.Generic;
using System.Diagnostics;
using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.EditorInput;
using Autodesk.AutoCAD.Geometry;
using Autodesk.AutoCAD.Runtime;
using Exception=System.Exception;
public class Desktop
{
    static readonly string Root=Environment.GetEnvironmentVariable("XYD_CDR_DESKTOP");
    static void Log(string s) => File.AppendAllText(Path.Combine(Root,"desktop.log"),s+"\n");
    [DllImport("user32.dll")] static extern bool EnumChildWindows(IntPtr parent,Callback fn,IntPtr context);
    delegate bool Callback(IntPtr window,IntPtr state);
    [DllImport("user32.dll")] static extern int GetClassName(IntPtr hwnd,StringBuilder name,int max);
    [DllImport("user32.dll")] static extern bool GetClientRect(IntPtr hwnd,out System.Drawing.Rectangle box);
    [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr hwnd,int msg,IntPtr wparam,IntPtr lparam);
    [DllImport("user32.dll")] static extern bool PostMessage(IntPtr hwnd,int msg,IntPtr wparam,IntPtr lparam);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr hwnd,out uint pid);
    static IntPtr View(Document d)
    {
        var candidate=d.Window.Handle;
        int area=0;
        EnumChildWindows(candidate,(h,ctx)=>{
            var sb=new StringBuilder(255); GetClassName(h,sb,255);
            GetClientRect(h,out var r);
            if (r.Width*r.Height>area && sb.ToString().StartsWith("Afx"))
            { area=r.Width*r.Height; candidate=h; }
            return true;
        },IntPtr.Zero);
        GetWindowThreadProcessId(candidate,out var pid);
        if(pid!=Process.GetCurrentProcess().Id) throw new Exception("Foreign window");
        return candidate;
    }

    [CommandMethod("XYD_CDR_DESKTOP")]
    public void Bench()
    {
        if (string.IsNullOrEmpty(Root)) return;
        var d=Application.DocumentManager.MdiActiveDocument;
        var ed=d.Editor;
        if (!Path.GetFullPath(d.Name).StartsWith(Root+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase)) return;
        object mode=Application.GetSystemVariable("OSMODE");
        try
        {
            Log("BEGIN "+d.Name+" OSMODE "+mode);
            var hwnd=View(d);
            GetClientRect(hwnd,out var r);
            Log("client "+r.Width+"x"+r.Height);
            using(var view=ed.GetCurrentView())
            {
                view.CenterPoint=new Point2d(-90,0);
                view.Height=278;
                view.Width=view.Height*r.Width/r.Height;
                ed.SetCurrentView(view);
            }
            ed.Regen();
            int viewport=Convert.ToInt32(Application.GetSystemVariable("CVPORT"));
            var ring=new Point3d(88.1459-210,206.5423-148.5,0);
            var seed=ring+new Vector3d(13.8,0,0);
            var test=ed.PointToScreen(seed,viewport);
            Log("seed px "+test);
            var times=new List<double>();
            int traces=Environment.GetEnvironmentVariable("XYD_CDR_SKIP_TRACE")=="1"?0:8;
            for(int i=0;i<traces;i++)
            {
                var watch=Stopwatch.StartNew();
                var loops=ed.TraceBoundary(seed,true);
                watch.Stop();
                if(i==0) Log("boundary loops "+loops.Count+" "+string.Join(" ",loops.Cast<Entity>().Select(o=>o.GetType().Name)));
                if(loops.Count>0) times.Add(watch.Elapsed.TotalMilliseconds);
                foreach(DBObject o in loops) o.Dispose();
            }
            if(times.Count!=0)Log("boundary ms "+string.Join(" ",times.Select(t=>t.ToString("F2"))));
            Application.SetSystemVariable("OSMODE", 167);
            var sent=new List<double>();
            int hits=0,total=0,events=0;
            Point3d expected=Point3d.Origin;
            double worst=0;
            var sw=new Stopwatch();
            PointMonitorEventHandler pick=(sender,e)=>{
                events++;
                if(!e.Context.PointComputed)return;
                if(!sw.IsRunning)return;
                sw.Stop();
                double distance=expected.DistanceTo(e.Context.RawPoint);
                worst=Math.Max(worst,distance);
                if(distance>.65)return;
                sent.Add(sw.Elapsed.TotalMilliseconds);
                if(total==0) Log("first raw "+e.Context.RawPoint);
                total++;
                if(e.Context.ComputedPoint.DistanceTo(e.Context.RawPoint)>.0001) hits++;
            };
            ed.PointMonitor+=pick;
            try
            {
                using (var timer=new System.Windows.Forms.Timer{Interval=16})
                {
                    int n=0;
                    var centers=new[]{ring,new Point3d(-122,-91,0),new Point3d(-60,83,0)};
                    timer.Tick+=(s,e)=>{
                        try
                        {
                            if(n<366)
                            {
                                // WM_MOUSEMOVE uses physical pixels; PointToScreen gives DIPs.
                                expected=centers[n/122]+new Vector3d((n%61-30)*.7,(n/61)%2-.5,0);
                                int x=(int)Math.Round(r.Width*.5+(expected.X+90)*r.Height/278);
                                int y=(int)Math.Round(r.Height*.5-expected.Y*r.Height/278);
                                var wp=new IntPtr((x&65535)|(y<<16));
                                sw.Restart();
                                PostMessage(hwnd,0x200,IntPtr.Zero,wp);
                                n++;
                                return;
                            }
                        }
                        catch(Exception ex){Log(ex.ToString());}
                        timer.Stop();
                        SendMessage(hwnd,0x102,new IntPtr(27),IntPtr.Zero);
                    };
                    timer.Start();
                    ed.GetPoint("\nCDR desktop test");
                }
            }
            finally { ed.PointMonitor-=pick; }
            sent.Sort();
            Log("events "+events+" timed "+sent.Count+" computed "+total+" snaps "+hits+" max distance "+worst);
            if(sent.Count>0) Log("WM_MOUSEMOVE mean "+sent.Average()+" p95 "+sent[(int)(sent.Count*.95)]+" max "+sent.Last());
        }
        catch(Exception ex){Log("FAIL "+ex);}
        finally
        {
            Application.SetSystemVariable("OSMODE",mode);
            Log("END");
            d.SendStringToExecute("_.QUIT\n_N\n",true,false,false);
        }
    }
}
