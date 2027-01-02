using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Collections.Specialized;
using System.Windows.Controls;
using System.Windows.Documents;
using Autodesk.AutoCAD.Runtime;
using Autodesk.Windows;

namespace XYDSignTool.Tests
{
    public class RibbonRegressionTests
    {
        private static readonly MethodInfo Install = typeof(RibbonBuilder).GetMethod("InstallToolkitTab", BindingFlags.Static | BindingFlags.NonPublic);
        private static readonly MethodInfo Create = typeof(RibbonBuilder).GetMethod("CreateToolkitTab", BindingFlags.Instance | BindingFlags.NonPublic);
        private static RibbonTab NewTab() { return (RibbonTab)Create.Invoke(new RibbonBuilder(), null); }
        private static void Apply(RibbonControl ribbon, bool activate, Func<RibbonTab> factory)
        {
            try { Install.Invoke(null, new object[] { ribbon, activate, factory }); }
            catch (TargetInvocationException ex) { throw ex.InnerException; }
        }
        private static void Check(bool condition, string message) { if (!condition) throw new InvalidOperationException(message); }

        [CommandMethod("XYD_RIBBON_REGRESSION")]
        public void Run()
        {
            var log = new StringBuilder();
            try
            {
                var ribbon = new RibbonControl();
                var cad = new RibbonTab { Id = "CAD_NATIVE", Title = "CAD" };
                var tarch = new RibbonTab { Id = "TARCH_NATIVE", Title = "TArch" };
                ribbon.Tabs.Add(cad); ribbon.Tabs.Add(tarch); ribbon.ActiveTab = tarch;
                Apply(ribbon, false, NewTab);
                Check(ReferenceEquals(ribbon.ActiveTab, tarch), "automatic load changed the active TArch tab");
                Check(ribbon.Tabs[0] == cad && ribbon.Tabs[1] == tarch, "native tabs were changed");
                log.AppendLine("PASS automatic load preserves CAD/TArch tabs and active tab");

                for (int i = 0; i < 10; i++) Apply(ribbon, false, NewTab);
                Check(ribbon.Tabs.Count == 3 && ribbon.ActiveTab == tarch, "rebuild duplicated tabs or took focus");
                log.AppendLine("PASS repeated rebuild keeps one XYD tab without taking focus");

                var stable = ribbon.Tabs[2];
                try { Apply(ribbon, false, delegate { throw new InvalidOperationException("expected factory failure"); }); }
                catch (InvalidOperationException) { }
                Check(ribbon.Tabs.Count == 3 && ribbon.Tabs[2] == stable && ribbon.ActiveTab == tarch, "factory failure changed the host");
                log.AppendLine("PASS construction failure leaves all existing tabs intact");

                bool throwOnce = true;
                NotifyCollectionChangedEventHandler fault = delegate(object sender, NotifyCollectionChangedEventArgs e)
                {
                    if (throwOnce && e.Action == NotifyCollectionChangedAction.Add)
                    { throwOnce = false; throw new InvalidOperationException("expected attach failure"); }
                };
                ribbon.Tabs.CollectionChanged += fault;
                try { Apply(ribbon, false, NewTab); } catch (InvalidOperationException) { }
                finally { ribbon.Tabs.CollectionChanged -= fault; }
                Check(!throwOnce && ribbon.Tabs.Count == 3 && ribbon.Tabs[2] == stable && ribbon.ActiveTab == tarch, "attach failure did not restore the old tab");
                log.AppendLine("PASS host collection failure rolls back XYD replacement");

                Apply(ribbon, true, NewTab);
                Check(ribbon.ActiveTab == ribbon.Tabs[2], "explicit refresh did not activate XYD");
                Apply(ribbon, false, NewTab);
                Check(ribbon.ActiveTab == ribbon.Tabs[2] && ribbon.Tabs.Count == 3, "active XYD tab was lost on replacement");
                Check(ribbon.Tabs[0] == cad && ribbon.Tabs[1] == tarch && cad.IsVisible && tarch.IsVisible, "other toolbars were hidden");
                log.AppendLine("PASS explicit refresh activates XYD; automatic repair retains its selection");
                var library = ribbon.Tabs[2].Panels.Single(p => p.Source.Title == "图库与导入").Source;
                var columns = ribbon.Tabs[2].Panels.SelectMany(p => p.Source.Items.OfType<RibbonRowPanel>()).ToList();
                var buttons = columns.SelectMany(c => c.Items.OfType<RibbonButton>()).ToList();
                Check(ribbon.Tabs[2].Panels.Count == 6 && columns.Count == 18 && buttons.Count == 53 &&
                    columns.All(c => c.Items.OfType<RibbonButton>().Count() <= 3), "compact ribbon layout");
                Check(buttons.OfType<RibbonSplitButton>().Single(v=>v.Text=="标识属性表").Items.Count==5 &&
                    (string)buttons.Single(v=>v.Text=="自由编辑").CommandParameter=="XYD_RAIL_FREE " &&
                    (string)buttons.Single(v=>v.Text=="制作图库").CommandParameter=="XYD_RAIL_MAKE ", "studio entry points");
                log.AppendLine("PASS six panels, 18 columns, 53 entries and railway commands");
                var frames = ribbon.Tabs[2].Panels.Single(p=>p.Source.Title=="图框与出图").Source.Items.OfType<RibbonRowPanel>().SelectMany(row => row.Items).OfType<RibbonSplitButton>()
                    .Single(item => item.Text == "标准图框");
                Check(frames.Items.OfType<RibbonButton>().Select(item => item.Text)
                    .SequenceEqual(new[] { "A1 系列", "A2 系列", "A3 系列", "A0 系列", "封面系列", "A4 图框" }),
                    "standard frames are organized by family");
                var batch = ribbon.Tabs[2].Panels.Single(p => p.Source.Title == "图框与出图").Source;
                var frameButtons = batch.Items.OfType<RibbonRowPanel>().SelectMany(row => row.Items).OfType<RibbonButton>().ToList();
                Check((string)frameButtons.Single(b => b.Text == "制作图框").CommandParameter == "XYD_FRAME_CREATE " &&
                    (string)frameButtons.Single(b => b.Text == "图框编辑").CommandParameter == "XYD_TITLEBLOCK_EDIT ",
                    "frame creation and editing commands are bound");
                log.AppendLine("PASS frame creation and editing Ribbon entries");
                var signs = ribbon.Tabs[2].Panels.Single(p => p.Source.Title == "清单算量").Source;
                var signCommands = signs.Items.OfType<RibbonRowPanel>().SelectMany(row => row.Items).OfType<RibbonButton>()
                    .Select(item => ((string)item.CommandParameter).Trim()).ToList();
                Check(signCommands.Count(command => command == "XYD_SIGN_CENTER") == 1 &&
                    !signCommands.Contains("XYD_EDIT"), "only the list center provides a Ribbon edit entry");
                log.AppendLine("PASS sign center is the single Ribbon entry for editing signs");
                var panel = ribbon.Tabs[2].Panels.Single(p => p.Source.Title == "绘图与文字").Source;
                Check((string)buttons.Single(b=>b.Text=="复制属性").CommandParameter=="XYD_COPYATTR " &&
                    (string)buttons.Single(b=>b.Text=="文字转属性").CommandParameter=="XYD_TEXT2ATTR ", "attribute commands");
                var button = panel.Items.OfType<RibbonRowPanel>().SelectMany(row => row.Items).OfType<RibbonButton>().Single(b => b.Text == "PL 打断");
                Check(button.Size == RibbonItemSize.Standard && button.ShowText && button.ShowImage && (string)button.CommandParameter == "XYD_PLBREAK ", "break button lost compact layout or command");
                Check(IconFactory.GetVectorIcon("plbreak") != null, "break icon missing");
                log.AppendLine("PASS PL break compact icon / label / command is present");
                var curveCommands = buttons
                    .Where(item => item.Text == "PL 转填充" || item.Text == "CDR 简化").ToArray();
                Check(curveCommands.Length == 2 && curveCommands.All(item => item.Size == RibbonItemSize.Standard && item.ShowText && item.ShowImage && item.Image != null),
                    "both new CAD tools have compact icons and labels");
                Check((string)curveCommands.Single(item => item.Text == "PL 转填充").CommandParameter == "XYD_PL2HATCH " &&
                    (string)curveCommands.Single(item => item.Text == "CDR 简化").CommandParameter == "XYD_CDRSIMPLIFY ", "new tool commands are bound");
                log.AppendLine("PASS V1.7 Ribbon commands and icons");
                var import = library.Items.OfType<RibbonRowPanel>().SelectMany(row => row.Items).OfType<RibbonButton>()
                    .Single(item => item.Text == "导入 CDR");
                Check((string)import.CommandParameter == "XYD_CDRIMPORT " && import.Image != null, "CDR import button");
                log.AppendLine("PASS CDR import command and icon");
                var color = panel.Items.OfType<RibbonRowPanel>().SelectMany(row => row.Items).OfType<RibbonButton>()
                    .Single(item => item.Text == "批量改色");
                Check((string)color.CommandParameter == "XYD_SETCOLOR " && color.Size == RibbonItemSize.Standard &&
                    color.ShowText && color.ShowImage && color.Image != null, "batch color Ribbon entry");
                var unlock = library.Items.OfType<RibbonRowPanel>().SelectMany(row => row.Items).OfType<RibbonButton>()
                    .Single(item => item.Text == "解锁块图层");
                Check((string)unlock.CommandParameter == "XYD_UNLOCKBLOCKLAYERS " && unlock.Size == RibbonItemSize.Standard &&
                    unlock.ShowText && unlock.ShowImage && unlock.Image != null, "block layer unlock Ribbon entry");
                var scale = panel.Items.OfType<RibbonRowPanel>().SelectMany(row => row.Items).OfType<RibbonButton>().Single(b => b.Text == "批量缩放");
                Check((string)scale.CommandParameter == "XYD_MSCALE " && scale.Size == RibbonItemSize.Standard, "scale command missing");
                foreach (var row in panel.Items.OfType<RibbonRowPanel>())
                    Check(row.Items.OfType<RibbonButton>().Count() <= 3, "more than three rows");
                foreach (var p in ribbon.Tabs[2].Panels) foreach (var row in p.Source.Items.OfType<RibbonRowPanel>()) foreach (var b in row.Items.OfType<RibbonButton>())
                {
                    Check(b.Image == null || (b.Image.Width == 16 && b.Image.Height == 16), "small image must be 16 DIP: " + b.Text);
                    Check(b.LargeImage == null || (b.LargeImage.Width == 32 && b.LargeImage.Height == 32), "large image must be 32 DIP: " + b.Text);
                    var split = b as RibbonSplitButton;
                    if (split != null) foreach (var child in split.Items.OfType<RibbonButton>()) Check(child.Image == null || (child.Image.Width == 16 && child.Image.Height == 16), "menu image size");
                }
                log.AppendLine("PASS all small / large / dropdown images sized correctly; scale fits existing column");
                var help = new HelpWindow();
                try
                {
                    var document = ((DockPanel)help.Content).Children.OfType<FlowDocumentScrollViewer>().Single().Document;
                    var text = new TextRange(document.ContentStart, document.ContentEnd).Text;
                    Check(help.Title.Contains("V" + typeof(HelpWindow).Assembly.GetName().Version.ToString(3)) &&
                        text.Contains("XYD_TEXT2ATTR") && text.Contains("XYD_COPYATTR") && text.Contains("汉仪中黑简") &&
                        text.Contains("四角相同") && text.Contains("玻璃防撞条") && text.Contains("补票处") &&
                        text.Contains("同步尺寸") && text.Contains("局部自适应") && text.Contains("XYD_RAIL_FREE") && text.Contains("XYD_RAIL_MAKE") && text.Contains("XYD_PL2HATCH") && text.Contains("XYD_CDRSIMPLIFY") &&
                        text.Contains("XYD_LOCK_SIGNS") && text.Contains("XYD_BATCHOLE") && text.Contains("22 种纸张") &&
                        text.Contains("XYD_FRAME_CREATE") && text.Contains("XYD_TITLEBLOCK_EDIT") &&
                        text.Contains("补签异常位置") && text.Contains("版本记录") &&
                        text.Contains("升级图框") && text.Contains("Alt+Enter") && text.Contains("仅修正名称") &&
                        text.Contains("XYD_SETCOLOR") && text.Contains("共享块定义") && text.Contains("唯一的非 0 图层") &&
                        text.Contains("块内位于锁定图层的实体和属性也会改色") && text.Contains("在锁定图层上时整块跳过") &&
                        text.Contains("修改 X 比例，Y 和 Z 会同步缩放") && text.Contains("可见文字高度为 2.5"),
                        "current help is incomplete");
                }
                finally { help.Close(); }
                log.AppendLine("PASS help window matches the assembly version and documents current behavior");
                log.AppendLine("Assembly=" + typeof(RibbonBuilder).Assembly.FullName);
            }
            catch (System.Exception ex) { log.AppendLine("FAIL " + ex); }
            File.WriteAllText(Path.Combine(Environment.GetEnvironmentVariable("XYD_RIBBON_TEST_ROOT"), "artifacts", "ribbon-regression", "results.txt"), log.ToString(), Encoding.UTF8);
        }
    }
}
