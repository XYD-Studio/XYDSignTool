using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Application = Autodesk.AutoCAD.ApplicationServices.Application;
using CadDb = Autodesk.AutoCAD.DatabaseServices;

namespace XYDSignTool.Tests
{
    public partial class V13Tests
    {
        // Run in a separate desktop process with a copy of the workflow fixture.
        [Autodesk.AutoCAD.Runtime.CommandMethod("XYD_FRAME_DESKTOP_TEST", Autodesk.AutoCAD.Runtime.CommandFlags.Session)]
        public void FrameDesktop()
        {
            var output = Environment.GetEnvironmentVariable("XYD_FRAME_DESKTOP_OUTPUT");
            var doc = Application.DocumentManager.MdiActiveDocument;
            if (!Directory.Exists(output) || doc == null || !string.Equals(doc.Name,
                Path.Combine(output, "frame-desktop-test.dwg"), StringComparison.OrdinalIgnoreCase)) return;
            var log = Path.Combine(output, "desktop.txt");
            void Log(string message) => File.AppendAllText(log, message + "\n");
            try
            {
                Log("Plugin " + typeof(FrameTemplate).Assembly.Location);
                const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
                object Field(object obj, string name) => obj.GetType().GetField(name, flags).GetValue(obj);
                Window Open(string name) => (Window)Activator.CreateInstance(typeof(FrameTemplate).Assembly.GetType("XYDSignTool." + name), true);
                void Shot(Window window, string name)
                {
                    window.UpdateLayout();
                    var root = (FrameworkElement)window.Content;
                    var img = new RenderTargetBitmap((int)window.ActualWidth, (int)window.ActualHeight, 96, 96, PixelFormats.Pbgra32);
                    var visual = new DrawingVisual();
                    using (var canvas = visual.RenderOpen())
                    {
                        canvas.DrawRectangle(Brushes.White, null, new Rect(0,0,img.PixelWidth,img.PixelHeight));
                        canvas.DrawRectangle(new VisualBrush(root), null, new Rect(16,16,root.ActualWidth, root.ActualHeight));
                    }
                    img.Render(visual);
                    var encode = new PngBitmapEncoder();
                    encode.Frames.Add(BitmapFrame.Create(img));
                    using (var stream = File.Create(Path.Combine(output, name + ".png"))) encode.Save(stream);
                }
                IEnumerable<T> Descendants<T>(DependencyObject parent) where T : DependencyObject
                {
                    for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
                    {
                        var child = VisualTreeHelper.GetChild(parent,i);
                        if (child is T control) yield return control;
                        foreach (var nested in Descendants<T>(child)) yield return nested;
                    }
                }
                void Click(Window window, string label)
                {
                    window.UpdateLayout();
                    var button = Descendants<Button>(window).First(b => b.IsEnabled && (b.Content as string) == label);
                    button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    window.UpdateLayout();
                }
                void Show(Window window, Action verify)
                {
                    Exception error = null;
                    window.ContentRendered += (sender, args) =>
                    {
                        try { verify(); }
                        catch (Exception ex) { error = ex; }
                        finally
                        {
                            if (window.GetType().Name == "FrameEditorWindow") ((IList)Field(window, "rows")).Clear();
                            window.Close();
                        }
                    };
                    Application.ShowModalWindow(window);
                    if (error != null) throw error;
                }

                var wizard = Open("FrameWizard");
                var spec = (FrameTemplate)Field(wizard,"spec");
                foreach (string tag in new[]{ "工程名称", "图纸名称", "图纸编号", "标段名称", "设计人", "左上角图号" })
                    spec.Fields.Add(new FrameField { Tag = tag, Kind = tag == "设计人" ? "岗位" : "文字",
                        AllowWrap = tag.Contains("名称"), Height = 5, WidthFactor = .8 });
                var sheet = new FrameSheet { Size = "A2", Width = 594, Height = 420, Left = -594 };
                spec.Sheets.Add(sheet);
                spec.Sheets.Add(new FrameSheet { Size = "A2+0.5", SourceSize = "A2", Width = 891, Height = 420, Left = -891 });
                int y = 0;
                foreach (var f in spec.Fields)
                    sheet.Points.Add(new FramePosition { Tag = f.Tag, Fixed = f.Tag != "左上角图号", X = -80, Y = y += 12,
                        WrapWidth = f.AllowWrap ? 75 : 0, WrapHeight = f.AllowWrap ? 11 : 0,
                        Width = f.IsSign ? 20 : 0, Height = f.IsSign ? 8 : 0, SignX = -40, SignY = y });
                Show(wizard, () =>
                {
                    var client = new FrameField { Tag = "建设单位", AllowWrap = true, Height = 3, Rotation = Math.PI * 2 };
                    spec.Fields.Insert(0,client);
                    sheet.Points.Add(new FramePosition { Tag = client.Tag, X = -80, Y = 85, Fixed = true });
                    spec.Sheets.Reverse();
                    wizard.GetType().GetField("fieldIndex",flags).SetValue(wizard,2);
                    FrameCall(wizard,"Refresh",2);
                    bool guided = false;
                    try { FrameCall(wizard,"CheckTemplate"); }
                    catch (TargetInvocationException ex) when (ex.InnerException is InvalidDataException)
                    {
                        guided = ex.InnerException.Message.Contains("框选换行区域");
                    }
                    wizard.UpdateLayout();
                    Check(guided && (int)Field(wizard,"sheetIndex") == 1 && (int)Field(wizard,"fieldIndex") == 0 &&
                        Descendants<TextBlock>(wizard).Any(b => b.Text == "待框选换行区域"),
                        "locate the parent sheet and missing client area");
                    Shot(wizard,"client-wrap");
                    spec.Sheets.Reverse();
                    wizard.GetType().GetField("sheetIndex",flags).SetValue(wizard,0);
                    sheet.Points.RemoveAll(p => p.Tag == client.Tag);
                    spec.Fields.Remove(client);
                    FrameCall(wizard, "Refresh", 1);
                    Click(wizard, "自定义属性");
                    var tag = Descendants<TextBox>(wizard).Single(b => b.Text == "属性");
                    tag.Text = "内部审核编号";
                    tag.RaiseEvent(new RoutedEventArgs(UIElement.LostFocusEvent));
                    Check(spec.Fields[0].Tag == "内部审核编号" && spec.Fields[0].Purpose == null, "custom field without purpose");
                    Shot(wizard, "fields");
                    FrameCall(wizard, "Refresh", 2);
                    Shot(wizard, "standard");
                    wizard.GetType().GetField("sheetIndex",flags).SetValue(wizard, 1);
                    FrameCall(wizard, "Refresh", 2);
                    Shot(wizard, "extended");
                    Check(spec.Sheets[1].Points.Count == 5, "only fixed items");
                    Click(wizard, "解除继承");
                    Check(spec.Sheets[1].Points.Count(p => p.Inherited) == 4 &&
                        spec.Sheets[1].Points.Count == 5, "one detached item, position retained");
                    Shot(wizard, "detached");
                    using (var tr = doc.Database.TransactionManager.StartTransaction())
                    {
                        var bt = (CadDb.BlockTable)tr.GetObject(doc.Database.BlockTableId,
                            CadDb.OpenMode.ForRead);
                        var ms = (CadDb.BlockTableRecord)tr.GetObject(
                            bt[CadDb.BlockTableRecord.ModelSpace], CadDb.OpenMode.ForRead);
                        var handle = ms.Cast<CadDb.ObjectId>().First().Handle.ToString();
                        foreach (var sh in spec.Sheets) sh.Handles.Add(handle);
                        sheet.Handles.Add("ABCDEF");
                        tr.Commit();
                    }
                    FrameCall(wizard,"Refresh",0);
                    Shot(wizard,"reselect");
                    FrameTemplate Review(bool accept)
                    {
                        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(150) };
                        timer.Tick += (sender,args) =>
                        {
                            var dialog = wizard.OwnedWindows.Cast<Window>().FirstOrDefault(w => w.IsVisible && w.ActualWidth > 0);
                            if (dialog == null) return;
                            timer.Stop();
                            Shot(dialog,"stale-handles");
                            dialog.DialogResult = accept;
                        };
                        timer.Start();
                        return (FrameTemplate)FrameCall(wizard,"ReviewSources");
                    }
                    Check(Review(false) == null && sheet.Handles.Count == 2, "return without editing");
                    Check(Review(true).Sheets[0].Handles.Count == 1 && sheet.Handles.Count == 2, "repair on a copy");
                });
                Log("PASS wizard");
                var editor = Open("FrameEditorWindow");
                Show(editor, () =>
                {
                    var rows = (IList)Field(editor,"rows");
                    Check(rows.Count == 2, "loaded test drawings: " + rows.Count);
                    var tabs = (TabControl)Field(editor,"tabs");
                    Shot(editor,"edit");
                    tabs.SelectedIndex = 1;
                    Shot(editor,"width");
                    var first = rows[0];
                    Check(Descendants<TextBox>(editor).Any(b => b.Text == "〈多值〉"), "different instance widths");
                    Click(editor, "仅勾选当前行");
                    Check(Descendants<TextBox>(editor).Any(b => b.Text == "0.65"), "single instance width");
                    Click(editor, "全选");
                    FrameCall(first,"Set", "子项", "ABCDEFGHIJKLMNOPQRSTUVWXYZ\n2\n3");
                    void Respond(string name, bool ok)
                    {
                        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(160) };
                        timer.Tick += (o, e) =>
                        {
                            var dialog = editor.OwnedWindows.Cast<Window>().FirstOrDefault(w => w.IsVisible && w.ActualWidth > 0);
                            if (dialog == null) return;
                            timer.Stop();
                            Shot(dialog, name);
                            dialog.DialogResult = ok;
                            if (ok) Respond("write", false);
                        };
                        timer.Start();
                    }
                    Respond("overflow", false);
                    FrameCall(editor,"Apply", true);
                    Check((bool)first.GetType().GetProperty("Dirty",flags).GetValue(first), "draft preserved");
                    Respond("confirm", true);
                    FrameCall(editor,"Apply", true);
                    Check(!(bool)first.GetType().GetProperty("Dirty",flags).GetValue(first), "applied");
                });
                Log("PASS editor and overflow decisions");
                using (doc.LockDocument())
                {
                    var area = new TitleBlockModel { LayoutName = "Model", IsModelSpace = true, DrawTitle = "QA",
                        MinPt = new Autodesk.AutoCAD.Geometry.Point3d(-180,0,0), MaxPt = new Autodesk.AutoCAD.Geometry.Point3d(0,80,0) };
                    const string printer = "DWG To PDF.pc3";
                    var media = NativePlotEngine.TryMatchMedia("A4", NativePlotEngine.GetMediaInfoList(printer));
                    Check(NativePlotEngine.PlotToPdf(doc.Database, area, Path.Combine(output,"frame.pdf"),
                        printer,media,"monochrome.ctb"), "desktop plot");
                }
                Log("PASS PDF");
            }
            catch (Exception e) { Log("FAIL " + e); }
        }
    }
}
