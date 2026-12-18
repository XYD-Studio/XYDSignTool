using System;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Automation;
using System.Windows.Forms;
using Application = Autodesk.AutoCAD.ApplicationServices.Application;

namespace XYDSignTool
{
    // Only alive while one private printing copy is being opened or rendered.
    // A native modal loop still pumps WinForms timer messages on the CAD thread.
    internal sealed class PlotWarningHandler : IDisposable
    {
        private const string Title = "关联网络评估错误";
        private const string Instruction = "无法解析对象或超出了值限制。";
        private const uint GW_OWNER = 4;
        private const uint BM_CLICK = 0x00F5;
        private readonly string path;
        private readonly Timer timer;
        private IntPtr pending;
        private Task<IntPtr> inspection;
        internal int ConfirmedCount { get; private set; }

        internal PlotWarningHandler(string path)
        {
            this.path = path;
            timer = new Timer { Interval = 200 };
            timer.Tick += CheckDialog;
            Application.EnterModal += OnEnterModal;
            Application.LeaveModal += OnLeaveModal;
        }

        private bool IsCurrentCopy() =>
            string.Equals(Application.DocumentManager.MdiActiveDocument?.Name, path, StringComparison.OrdinalIgnoreCase);

        private void OnEnterModal(object sender, EventArgs args)
        {
            // No document access in the notification itself. AutoCAD may still
            // be switching documents, so validate the active path on each tick.
            timer.Start();
        }

        private void OnLeaveModal(object sender, EventArgs args)
        {
            timer.Stop();
            inspection = null;
            pending = IntPtr.Zero;
        }

        public void Dispose()
        {
            Application.EnterModal -= OnEnterModal;
            Application.LeaveModal -= OnLeaveModal;
            timer.Stop();
            timer.Tick -= CheckDialog;
            timer.Dispose();
            inspection = null;
        }

        private void CheckDialog(object sender, EventArgs args)
        {
            try
            {
                // GetActiveWindow is local to this UI thread. Never use the foreground
                // window, SendKeys, or an application-wide response to all prompts.
                IntPtr dialog = GetActiveWindow();
                IntPtr owner = Application.MainWindow.Handle;
                if (owner == IntPtr.Zero || dialog == IntPtr.Zero || dialog == owner || GetWindow(dialog, GW_OWNER) != owner ||
                    IsWindowEnabled(owner) || !IsWindowVisible(dialog) || Caption(dialog) != Title ||
                    !IsCurrentCopy())
                {
                    pending = IntPtr.Zero;
                    inspection = null;
                    return;
                }

                if (pending != dialog)
                {
                    pending = dialog;
                    // Inspect DirectUI text off the UI thread. The worker never calls
                    // AutoCAD or clicks anything, even if it outlives the print job.
                    inspection = Task.Run(() => FindConfirmation(dialog));
                    return;
                }
                if (inspection == null || !inspection.IsCompleted) return;
                IntPtr button = inspection.Result;
                inspection = null;
                if (button == IntPtr.Zero || !IsChild(dialog, button) || !IsWindowEnabled(button) ||
                    !IsWindowVisible(button) || Caption(button) != "确定") return;
                if (PostMessage(button, BM_CLICK, IntPtr.Zero, IntPtr.Zero)) ConfirmedCount++;
            }
            catch (Exception)
            {
                // Leave a disappearing or inaccessible dialog under user control.
                inspection = null;
            }
        }

        private static IntPtr FindConfirmation(IntPtr dialog)
        {
            try
            {
                var window = AutomationElement.FromHandle(dialog);
                if (window.Current.ClassName != "#32770" || window.Current.Name != Title) return IntPtr.Zero;
                var children = window.FindAll(TreeScope.Descendants, Condition.TrueCondition);
                bool recognized = false;
                int buttonCount = 0;
                IntPtr confirmation = IntPtr.Zero;
                foreach (AutomationElement element in children)
                {
                    var info = element.Current;
                    if (info.AutomationId == "MainInstruction") recognized = info.Name == Instruction;
                    // Windows can expose a task dialog's CCPushButton as a Pane.
                    if (!info.AutomationId.StartsWith("CommandButton_", StringComparison.Ordinal) &&
                        info.ControlType != ControlType.Button) continue;
                    if (info.AutomationId == "Close") continue;
                    if (++buttonCount != 1 || info.AutomationId != "CommandButton_1" ||
                        info.Name != "确定" || !info.IsEnabled || info.IsOffscreen) return IntPtr.Zero;
                    confirmation = new IntPtr(info.NativeWindowHandle);
                }
                return recognized ? confirmation : IntPtr.Zero;
            }
            catch (Exception) { return IntPtr.Zero; }
        }

        private static string Caption(IntPtr handle)
        {
            var text = new StringBuilder(128);
            GetWindowText(handle, text, text.Capacity);
            return text.ToString();
        }

        [DllImport("user32.dll")] private static extern IntPtr GetActiveWindow();
        [DllImport("user32.dll")] private static extern IntPtr GetWindow(IntPtr window, uint command);
        [DllImport("user32.dll")] private static extern bool IsWindowEnabled(IntPtr window);
        [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr window);
        [DllImport("user32.dll")] private static extern bool IsChild(IntPtr parent, IntPtr child);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern int GetWindowText(IntPtr window, StringBuilder text, int capacity);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern bool PostMessage(IntPtr window, uint message, IntPtr wParam, IntPtr lParam);
    }
}
