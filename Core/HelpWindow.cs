using System;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace XYDSignTool
{
    public class HelpWindow : Window
    {
        private const string SupportEmail = "xyd@xy-d.top";
        private const string GitHubUrl = "https://github.com/XYD-Studio/XYDSignTool";
        private const string StudioUrl = "https://www.xy-d.top/";
        private const string LogoResourceUri = "pack://application:,,,/XYDSignTool;component/Resources/logo.png";

        public HelpWindow()
        {
            InitializeComponent();
        }

        private void InitializeComponent()
        {
            Title = $"XYD 工具集 V{typeof(HelpWindow).Assembly.GetName().Version.ToString(3)} 使用帮助";
            Width = 900;
            Height = 680;
            MinWidth = 720;
            MinHeight = 520;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            ShowInTaskbar = false;
            Background = new SolidColorBrush(Color.FromRgb(244, 246, 248));

            DockPanel root = new DockPanel();

            Border header = new Border
            {
                Background = new SolidColorBrush(Color.FromRgb(37, 48, 63)),
                Padding = new Thickness(20, 16, 20, 14)
            };
            DockPanel.SetDock(header, Dock.Top);

            DockPanel headerContent = new DockPanel();
            Button logoButton = CreateLogoButton();
            if (logoButton != null)
            {
                DockPanel.SetDock(logoButton, Dock.Left);
                headerContent.Children.Add(logoButton);
            }

            StackPanel headerStack = new StackPanel
            {
                VerticalAlignment = VerticalAlignment.Center
            };
            headerStack.Children.Add(new TextBlock
            {
                Text = Title,
                Foreground = Brushes.White,
                FontSize = 22,
                FontWeight = FontWeights.SemiBold
            });
            headerStack.Children.Add(new TextBlock
            {
                Text = "玄宇绘世设计工作室",
                Foreground = new SolidColorBrush(Color.FromRgb(190, 202, 216)),
                FontSize = 13,
                Margin = new Thickness(0, 6, 0, 0)
            });
            headerContent.Children.Add(headerStack);
            header.Child = headerContent;
            root.Children.Add(header);

            StackPanel bottom = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Right,
                Margin = new Thickness(16)
            };
            DockPanel.SetDock(bottom, Dock.Bottom);

            Button copyEmail = new Button
            {
                Content = "复制邮箱",
                Width = 96,
                Height = 30,
                Margin = new Thickness(0, 0, 10, 0)
            };
            copyEmail.Click += (s, e) =>
            {
                Clipboard.SetText(SupportEmail);
                MessageBox.Show("邮箱已复制到剪贴板。", "XYD 工具集", MessageBoxButton.OK, MessageBoxImage.Information);
            };

            Button copyGitHub = new Button
            {
                Content = "复制仓库",
                Width = 96,
                Height = 30,
                Margin = new Thickness(0, 0, 10, 0)
            };
            copyGitHub.Click += (s, e) =>
            {
                Clipboard.SetText(GitHubUrl);
                MessageBox.Show("GitHub 仓库地址已复制到剪贴板。", "XYD 工具集", MessageBoxButton.OK, MessageBoxImage.Information);
            };

            Button close = new Button
            {
                Content = "关闭",
                Width = 88,
                Height = 30,
                IsCancel = true,
                IsDefault = true
            };
            close.Click += (s, e) => Close();

            bottom.Children.Add(copyEmail);
            bottom.Children.Add(copyGitHub);
            bottom.Children.Add(close);
            root.Children.Add(bottom);

            FlowDocumentScrollViewer viewer = new FlowDocumentScrollViewer
            {
                Margin = new Thickness(20, 18, 20, 0),
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                Document = BuildDocument()
            };
            root.Children.Add(viewer);

            Content = root;
        }

        private static Button CreateLogoButton()
        {
            try
            {
                BitmapImage logoSource = new BitmapImage();
                logoSource.BeginInit();
                logoSource.UriSource = new Uri(LogoResourceUri, UriKind.Absolute);
                logoSource.CacheOption = BitmapCacheOption.OnLoad;
                logoSource.EndInit();
                logoSource.Freeze();

                Image logo = new Image
                {
                    Source = logoSource,
                    Width = 92,
                    Height = 92,
                    Stretch = Stretch.Uniform
                };

                Button button = new Button
                {
                    Content = logo,
                    Width = 92,
                    Height = 92,
                    Padding = new Thickness(0),
                    Margin = new Thickness(0, 0, 18, 0),
                    Background = Brushes.Transparent,
                    BorderBrush = Brushes.Transparent,
                    Cursor = Cursors.Hand,
                    ToolTip = "访问玄宇绘世官网",
                    Focusable = false
                };
                button.Click += (s, e) => OpenStudioWebsite();
                return button;
            }
            catch
            {
                return null;
            }
        }

        private static void OpenStudioWebsite()
        {
            try
            {
                Process.Start(new ProcessStartInfo(StudioUrl) { UseShellExecute = true });
            }
            catch
            {
                Clipboard.SetText(StudioUrl);
                MessageBox.Show("无法自动打开官网，网址已复制到剪贴板。", "XYD 工具集", MessageBoxButton.OK, MessageBoxImage.Information);
            }
        }

        private FlowDocument BuildDocument()
        {
            FlowDocument doc = new FlowDocument
            {
                FontFamily = new FontFamily("Microsoft YaHei UI"),
                FontSize = 14,
                Foreground = new SolidColorBrush(Color.FromRgb(31, 41, 55)),
                PagePadding = new Thickness(0),
                LineHeight = 23
            };

            AddTitle(doc, "插件介绍");
            AddParagraph(doc,
                "XYD 工具集是一套面向 AutoCAD 制图、标识系统算量、图纸目录管理和批量出图的效率插件，适用于标识导视、铁路/高铁车站标识施工图、地铁车站标识施工图、建筑配套图纸、图框管理、清单统计和批量打印等日常制图场景。");
            AddParagraph(doc,
                "插件由玄宇绘世设计工作室开发，目标是减少重复操作，让图纸整理、属性统计、目录生成和批量出图更加稳定、快速、可控。");

            AddTitle(doc, "PL 转填充");
            AddParagraph(doc, "在“绘图与文字”点击“PL 转填充”，或运行 XYD_PL2HATCH。先选对象或运行后框选。回车只生成实心填充，选择“添加边线”或输入 B 可同时生成独立的内外边线。两种方式都在成功后替换原 PL，整批可用一次 CAD U 撤销。");
            AddParagraph(doc, "支持等宽和变宽的轻量 PL、旧式简单二维 PL。使用每段起止的几何宽度，兼容从零宽起笔或收尾、直段和圆弧。闭合带宽线的孔洞会保留，填充沿用原平面、图层、颜色和透明度。全零几何宽度、三维厚度、锁定图层或无法安全替换的对象会保留，并在命令行报告原因。");

            AddTitle(doc, "导入 CDR");
            AddParagraph(doc, "在“图库与导入”点击“导入 CDR”，或运行 XYD_CDRIMPORT。需要本机安装 CorelDRAW。请先保存原稿，插件读取磁盘副本。每次导入一页，向右框选完整包含的对象，向左框选相交或包含的对象。滚轮缩放，中键平移。");
            AddParagraph(doc, "仅轮廓适合自行填色。仅原色填充保留实际描边，原色填充＋轮廓还会生成可编辑边界。可设置遮罩、成块、文字和缺失字体替换。按 1 毫米对应 1 图纸单位换算，倍率、宽高联动。选择九点基点后指定落点，Esc 取消，U 整批撤销。复杂效果以提示为准。");
            AddTitle(doc, "CDR 曲线简化");
            AddParagraph(doc, "打开由 CDR 导出的 DWG 或 DXF。框选需要整理的对象，点击“图库与导入”中的“CDR 简化”，或运行 XYD_CDRSIMPLIFY。预选后直接处理。要调整精度，先启动命令，在选择提示输入 T，输入本批最大偏差，再框选并回车。默认 0.01 图纸单位。");
            AddParagraph(doc, "可减少二维 PL 的密集顶点，合并相接且同属性的连续短直线，并把能减少点数的平面样条转为 PL。保留开放端点、闭合轮廓、明显折角、已有弧段和带宽段。短线分叉与间隙保留。完成后查看命令行的点数和跳过原因，整批可用一次 CAD U 撤销。");

            AddTitle(doc, "铁路标识");
            AddParagraph(doc, "插入和编辑。运行 XYD_RAIL_INSERT，选择发光或不发光标识、图块与状态。确认成品宽高（毫米），指定中心点。选中图中一块牌点“编辑标识”（XYD_RAIL_EDIT），也可先启动命令再选牌。这里可以改字、切换方向、调整比例或另存状态。");
            AddBulletItem(doc, "练习一　插入进站口，选择左侧售票处、右侧出站口。选中标识后点“自由编辑”（XYD_RAIL_FREE）。确认预览与原图一致，点左侧指引，选择“添加下行”。分别选中新一行的中文和英文，改为“问询处”和 Information。可点选箭头和图标替换素材。");
            AddBulletItem(doc, "默认“局部自适应”只在本区排版。左、右区可分别加行，用“移至另行”移动当前组。“整版自动协调”允许其他区调整。“完全手动”可直接拖动组件，也可输入中心坐标和高度。滚轮缩放，中键平移。");
            AddBulletItem(doc, "确认主标题及另一侧未移动后点“原位更新”。在“编辑标识”里切回原状态，再返回“自由编辑 1”核对结果。继续修改这个自由状态会更新原有内容。未预选时“自由编辑”可新建，或点“编辑图中标识”选择已有牌。");
            AddBulletItem(doc, "练习二　插入出站口动静结合标识，选双牌状态。自由编辑一侧的内容并原位更新。分别拉伸单牌与屏幕宽高夹点，检查可见侧和屏幕。不同状态独立保存尺寸，需要统一时，在“编辑标识”点“同步尺寸”，勾选目标状态后同步一次。");
            AddBulletItem(doc, "练习三　在发光标识中选择饮用水或补票处。公安值班室和客运值班室可选新增的多行状态。把图文比例调到 112%，观察实际图标高 a。边距按 a 的倍数调整。自由编辑时点选需调整的分区后再调边距，完全手动时直接移动组件。");
            AddBulletItem(doc, "圆角和边框。编辑标识与自由编辑均可勾选“圆角”。默认四角相同，修改左上半径即可。取消“四角相同”可分别输入毫米值，填 0 保留直角。方形卫生间门牌沿用原稿圆角，横版为直角。玻璃防撞条横线跟随外框宽高，保留距上下边缘的距离。");
            AddParagraph(doc, "制作图库。打开 XYD_RAIL_MAKE，新建或选择 .xydrail 图库。打开已保存的 CDR，按纸面比例填写倍率。例如 1∶100 的 30 × 6 毫米矩形，倍率填 100 后应为 3000 × 600 毫米。选择群组或框选完整牌面，标注箭头、图标、文字和区域，点“应用标注”。填写图块名和状态名，勾选图稿并核对入库。在“插入标识”中试插。");
            AddParagraph(doc, "日常维护。用“标识字体”选择单个、框选或全图，按原字体替换或按语言统一。加底、去底与遮罩分别控制。转曲前保存可编辑母版，动态转曲副本保留状态，最终态副本只保留当前画面。“恢复文字”需要随图保存的原文及对应字体。请一并备份项目图库。");
            AddTitle(doc, "复制属性");
            AddParagraph(doc, "在“绘图与文字”中点“复制属性”（XYD_COPYATTR），可预选一个源图块。勾选项目名称、设计单位等需要的值，确认后连续点选或框选目标块，回车结束。再次使用时自动恢复上次勾选。未勾选项和目标块多出的属性保持原值。");
            AddParagraph(doc, "同名且一一对应时直接复制。异名或同名数量不一致时，在“复制自源图块”列为各目标选择来源，核对后确认。可选择“不复制”保留某项，或取消本组。下次遇到相同结构会预填上次匹配。");
            AddTitle(doc, "文字转属性");
            AddParagraph(doc, "运行 XYD_TEXT2ATTR。选择单行、多行文字或连同边框一起选择，回车后指定基点，再填块名。核对原文和文字样式，勾选要转成属性的文字，为每项填写唯一名称。例如仅将“北京南站”命名为“站名”，其余栏名和图形保留。确认后双击新块即可改值。");
            AddParagraph(doc, "单独选一个已有普通图块时，默认只修改当前实例。若需同步同名图块，勾选同步并核对数量后确认。已有属性的各自取值会保留。嵌套块、字段和受保护的动态结构不会被自动拆开。");
            AddTitle(doc, "图库与导入");
            AddParagraph(doc,
                "在“图库与导入”点击“标识属性表”可插入算量属性块。“标准图框”位于“图框与出图”。插入图框后，程序会自动处理图框属性，例如图名、图号、比例、图幅等信息，便于后续目录生成和批量出图。");
            AddParagraph(doc,
                "“添加自定义图块”用于把一个或多个公司自有 DWG 文件作为图块图库。首次使用时选择 DWG，程序会列出其中可直接插入的普通块、属性块和动态块，并记住这些图库；以后打开 AutoCAD 可直接搜索和插入，无需重复选择文件。");
            AddParagraph(doc,
                "自定义图库窗口支持添加、移除、重新定位和刷新 DWG。模型空间、布局、匿名块和外部参照等内部定义不会列入清单。当前图纸存在同名图块时，可选择保留当前定义、使用图库定义替换或取消插入；替换定义会同步更新图中已有的同名块。");
            AddParagraph(doc,
                "自定义图块按图库图层插入。源 DWG 的模型空间和布局中，同一图块的实例都在同一图层时，新实例使用该图层。没有实例或实例分布在多个图层时，使用块定义内唯一的非 0 图层。仍无法确定时使用 0 层。插件优先使用目标图纸的同名图层及其设置，缺少的图层会从图库导入。保留或替换同名定义时都按所选图库确定插入图层。");
            AddParagraph(doc,
                "如果图库 DWG 中的主图块包含辅助图块，可选中该图库后点击“设置显示”，只勾选希望在插入列表中看到的图块。隐藏辅助图块不会影响主图块的嵌套依赖；设置会长期保存，也可切换为“全部自动显示”。");
            AddParagraph(doc,
                "在“标准图框”下拉列表中选择 A1、A2、A3、A0 或封面系列，也可以插入 A4 图框。各系列用「图幅」夹点切换规格。同系列标准幅面和加长幅面都可用文字夹点调整图名、图号和比例。封面系列内含 A4 竖向、A4 横向、A3 横向、A2 横向、A1 横向和 A0 横向。目录和批量出图读取当前图幅。");
            AddParagraph(doc,
                "新插入的标准图框和标识图块采用等比缩放。在特性面板的“几何图形”中修改 X 比例，Y 和 Z 会同步缩放。标准图框默认比例为 1，边框和文字一起按当前 UCS 的方向放置。");
            AddParagraph(doc,
                "标准图框和标识插入时沿用原始图库中块实例所在的图层。插件优先使用当前图纸里的同名图层，缺少时从图库导入。");
            AddParagraph(doc,
                "如果贵公司的图框本身就是属性块形式制作的，也可以通过本插件进行适配。用户可在“图框识别/自定义识别设置”中配置图块名称开头，以及图名、图号、比例、图幅对应的属性名。配置完成后，程序即可识别公司已有图框，无需替换成插件自带图框。");
            AddParagraph(doc,
                "如果图幅信息不在属性中，也可以从图块名称中提取图幅，例如包含 A0、A1、A2+2、A4 等内容的图块名称。");

            AddTitle(doc, "清单算量");
            AddParagraph(doc,
                "标识系统算量功能主要通过识别图库与导入插入的标识图块进行统计，适用于铁路/高铁车站标识施工图设计、地铁车站标识施工图设计等场景。");
            AddParagraph(doc,
                "插入标识图块后，可以根据项目需要修改图块属性，系统会自动识别并参与统计。属性块中如果没有“数量”属性，则默认数量为 1。");
            AddParagraph(doc, "内置标识图块提供 A、D、E、F、G 五种可见性状态。插入后可用可见性夹点切型，各型分别保留已填写属性，共用“是否计数”。B、C 型效果可用 A 型向上拉伸得到。向右和向上夹点延展图框，算量仍读取标识的成品尺寸属性。旧 A–G 标识继续参与清单。内置标识新插入时启用防炸开。可运行 XYD_LOCK_SIGNS 为当前图纸的旧 XYD 标识加保护。保留 XYD 属性标签的改名标识也可提取。");
            AddParagraph(doc, "标识块定义按 1:1 制作，可见文字高度为 2.5。通过图库与导入插入时，XYZ 比例默认都是 300。出 1:1 图时将比例改为 1，出 1:100 图时改为 100。");
            AddParagraph(doc,
                "如果需要用一个编号表达多个连续标识，可以在编号中使用 ~ 连接，例如：ZF-XQ-01~03。该编号会被识别为 3 个标识。请注意，连续编号必须使用英文波浪线 ~ 连接，其他符号无效。");
            AddParagraph(doc,
                "标识数量表可以直接在 CAD 图中生成，也可以导出为 Excel 或 JSON 文件。插件还支持通过自定义单价一键生成标识概算。需要注意的是，系统中的单价仅供参考，不作为结算、审计或其他正式依据。");
            AddParagraph(doc,
                "厚度列可在清单中心勾选并输出，未填写厚度的标识保留空值。普通和造价 Excel 清单的第一行标题会自动使用最终保存的文件名称（不含 .xls 扩展名）。造价计算时，单价管理器首次只显示本次最终合并数据中实际使用的工艺；导入 CSV 后追加的其他工艺会标记为“本次未使用”，不参与当前造价，但会保存单价供后续图纸使用。");
            AddParagraph(doc,
                "“清单中心”可直接修改标识区域、编号、名称、安装方式、尺寸、重量、数量、工艺、用电量、备注和是否计数。勾选“显示不计数标识”可以编辑和回写不计数标识。将“是否计数”改为“是”后，该标识重新参与统计。");

            AddTitle(doc, "图框与出图");
            AddParagraph(doc, "目录中心和批量打印询问是否追加图纸时，可直接点击“选择本地DWG”“提取其他已打开标签页”或“结束添加并下一步”。命令行也可输入 D、O、N，回车直接进入下一步。");
            AddParagraph(doc, "目录中心可手动为选中行或全部行的图号添加前后缀。需要更新图框时点击“保存并回写图框属性”。批量打印的 PDF 文件名前后缀默认关闭，可在出图预检中为本批启用。");
            AddParagraph(doc,
                "“批量出图”可以识别模型空间和布局空间中的图框，并按图框范围批量导出 PDF。模型空间的旋转图框按自身边缘对正出图，布局空间保留原有视口朝向。出图前可选择打印机、打印样式和纸张尺寸，程序会尽量匹配图框图幅，并支持一键注入图纸尺寸模板。");
            AddParagraph(doc, "选择 PC3 后点击“注入图纸尺寸”，插件备份 PC3/PMP、关联内置模板并刷新。模板含 22 种纸张，四边可打印边距各为 1 mm。A0 至 A3 的国标加长幅面按 GB/T 50001—2017 校正，A3+0.25 为 525×297 mm 自定义幅面。");
            AddParagraph(doc,
                "“图纸目录中心”用于汇总图框属性，生成、编辑、导入和导出图纸目录数据。导入外部 JSON 时会合并现有数据，避免直接清空替换。");
            AddParagraph(doc, "标准标识清单和目录中心生成的 CAD 表格默认启用向右打断，重复上部标签。可用夹点手动调整分段位置和高度。");
            AddParagraph(doc,
                "目录中心可编辑图号、图名、比例、版本、日期和备注。内置动态图框的图幅由 CAD 中的「图幅」夹点切换，旧图框的图幅属性仍可在目录中编辑。点击“保存并回写图框属性”后，打开的图纸在内存中更新，保存 DWG 后写入磁盘。未打开的外部 DWG 会在原目录创建带时间戳的 XYDBackup 备份后再保存。JSON 导入行可用于生成和导出。");

            AddTitle(doc, "标识清单中心与映射复用");
            AddParagraph(doc, "安装方式默认依次排列为吊挂类、动静结合类、嵌入类、落地类和贴附类。调序窗口只显示本次出现的写法，每个写法可单独排序。未列出的非空方式按首次出现的顺序接在后面，空值默认排在最后。");
            AddParagraph(doc, "XYD_SIGN_CENTER 打开清单中心。提取后按标识区域、安装方式、编号排序，可上移或下移区域和通用安装方式，也可为选中的区域单独调整安装方式并恢复通用顺序。XYD_CAD、XYD_XLS、XYD_COST 继续保留并进入同一编辑表格，XYD_EDIT 打开同一清单中心并默认显示不计数标识。每个业务列都有显示复选框，支持全选、全不选、拖动表头排序。图内表格、普通 Excel、造价 Excel 和清单 JSON 按勾选列及顺序输出，隐藏列仍参与计算。造价导出前确认本次工艺单价。XYD_JSON 保留完整数据复用格式；清单 JSON 仅输出所选列。");
            AddParagraph(doc, "在清单中选一行，或按 Shift 选连续多行，拖动左侧行首手柄到同一区域的目标行。也可点击“移动到…”，选定目标行后点击“放在之前”或“放在之后”。按 Esc 取消。出表沿用手动行序，点击“恢复自动排序”可重置。");
            AddNumberedItem(doc, "运行 XYD_SIGN_MAPPING，点击“添加属性块样本”，在当前图纸选择一个或多个属性块。界面显示有效块名、属性标签、说明、示例及只读状态。");
            AddNumberedItem(doc, "勾选所需属性并填写清单列名。不同块类型可使用同一列名；同一个块的一个属性只映射一次。点击“更新列设置”，勾选显示列、汇总分组列和数量列；无数量列时按实例计数。");
            AddNumberedItem(doc, "可继续添加样本，已有规则保留。需要复用时填写模板名后保存，也可另存、加载、删除或仅本次使用。列名可编辑，内部列标识保持不变。");
            AddNumberedItem(doc, "点击“使用本次映射并提取”，选择当前或多个已打开图纸、添加多个外部 DWG，再选择模型、布局或全部空间。打开图纸读取当前内存；同一路径只添加一次。");
            AddParagraph(doc, "汇总预览与汇总导出独立于明细编辑。其他列包含多个值时用“；”展示不同值集合；数量相加或按实例计数。汇总行不能回写。直接编辑明细，或按选中行、筛选结果、全部行填入新值；“同值替换”按本列原值精确匹配。未点击回写时不会修改 DWG。");
            AddParagraph(doc, "回写只更新修改过的实际属性，并核对原值和源图块位置。中英文两行共享属性改成不同值会指出对应图块和模式；字段、常量、锁定图层、外参及没有来源的 JSON 不能写入。每个文件作为一个事务，失败回滚；外部 DWG 保存前生成 XYDBackup 备份并保持原版本，已打开图纸仅更新内存，请手动保存。");

            AddTitle(doc, "制作图框");
            AddParagraph(doc, "在保存好的源图中运行 XYD_FRAME_CREATE。可为每个规格生成独立属性块，也可合并为一个动态图块。");
            AddNumberedItem(doc, "输入图块名和图幅名，选择包含线条、标识和文字的完整样板，点取外框两角及基点。每种规格重复一次，尽量使用相同的相对基点。");
            AddNumberedItem(doc, "添加基本属性、岗位、专业会签或修订行，按需增删。点击“自定义属性”添加其他文字。属性名须唯一，各项内容独立。默认图名、图号和比例可改名，仍供目录读取。自定义会签人和日期使用相同的正整数栏号。");
            AddNumberedItem(doc, "逐项设置字高和宽度因子。点选样板原文字或指定空白位置。勾选“允许换行”后，在定位页点击“框选换行区域”，取填写格内侧的两个对角。文字自动水平居中。手签另行框选。竖长手签框会自动旋转签名。");
            AddNumberedItem(doc, "在标准规格勾选“位置固定”。加长规格按各自基点同步文字、换行区域和手签，可逐项解除或恢复继承。原文字有歧义时，请指定该规格的原文字或确认空白。");
            AddNumberedItem(doc, "点击预览中的蓝点可返回定位。检查通过后生成图库 DWG 和同名 XML。插入后可用 CAD 特性栏或双击修改属性。");
            AddParagraph(doc, "源图删除过图元时，先检查全部规格。失效的旧文字可以确认忽略。框线或标识换过时，在“选取样板”页点“重选图元”，选择该规格原位置上的完整样板，保留定位。");
            AddNumberedItem(doc, "可勾选加入自定义图库。保留原图，在原图中打开 XML 可继续增删修改。制作命令不会批量改造旧图。");
            AddTitle(doc, "图框编辑");
            AddParagraph(doc, "运行 XYD_TITLEBLOCK_EDIT，默认读取当前图纸。可添加已打开的图纸和本地 DWG，选择模型、布局或全部空间。其他单位的属性图框可用“点选图框样本”按有效块名识别，仅对本次选入的图纸生效。");
            AddParagraph(doc, "图号、图名和比例可在清单逐张编辑，其余文字按实际属性列在“图签信息”。允许换行的文字自动折行，按 Alt+Enter 手动断行。字高保持不变，可在“文字宽度”中对勾选的图框调整宽度因子。");
            AddParagraph(doc, "应用前请核对超框提示。选择“返回编辑”可保留草稿再调整，选择“保留排版并继续写入”按当前设置写入。外部图框未定义限高时请在图面核对。");
            AddParagraph(doc, "选中新制作的多规格图框，点击下边线靠右的下拉夹点切换图幅。每个图框单独切换，未装插件的 AutoCAD 也可使用。");
            AddParagraph(doc, "模板提供设计单位选项时，在清单中选中一行，点击“仅勾选同一图纸”，再到“图签信息”选择“统一设计单位”。这样会勾选清单中同一 DWG 的图框，保留各自图幅。");
            AddNumberedItem(doc, "当前图纸和后续添加图纸中新提取的图框默认全选，重复添加会保留原选择。请先取消不需要修改的图框。多值字段保持原样即可保留差异。版本记录按行编辑，独立于当前版本和出图日期。");
            AddParagraph(doc, "加载兼容的新版图库后，勾选旧框并点击“升级图框”。默认保留原签，可选重新排版。不能匹配时保留原签供核对。非等比旧框会跳过，未勾选的旧框保留原状。");
            AddNumberedItem(doc, "在 20 × 8 mm 辅助框内安排手签，以框中心为块基点，建块时排除辅助框。块名示例 --张伟1-手签。将 DWG 加入自定义图库。长笔画可以超出辅助框，请检查打印效果。");
            AddNumberedItem(doc, "姓名可保留对齐空格。多人用逗号、分号或顿号隔开，手签左右并排并等比缩小。张伟1 和张伟2 分别匹配，机打只显示张伟。同名可预览确认，点“选手签”可改选。");
            AddNumberedItem(doc, "可逐项或全部加签。已签位置换人会重新匹配。未找到或跳过的手签可在“异常与补签”中核对，加载图库后点击“补签异常位置”。直接在 CAD 中修改姓名不会自动换签，出图前请返回编辑器核对。");
            AddNumberedItem(doc, "支持自定义会签的模板可修改专业中英文。选择“仅修正名称”保留原签和日期，选择“更换专业”清除原签、原会签人和原日期。统一会签日期跳过未命名栏，可单独修改。");
            AddNumberedItem(doc, "预览后应用，只更新当前勾选且有改动的图框。取消勾选会保留本次草稿。已打开的图纸请手动保存。本地未打开文件先生成 XYDBackup 备份，再按原版本保存。");
            AddParagraph(doc, "已加的手签随图框整体移动、复制和切幅。修改嵌套属性或换签时会重建对应的图框引用，句柄可能改变。如已打开目录，请重新提取。新模板由打印和目录自动识别，填写图名后再提取。加长纸张缺失时请在批量出图中重新注入纸张尺寸。");
            AddTitle(doc, "原有图框映射与电子签");
            AddParagraph(doc, "在图框编辑中打开“原有图框映射”，图框属性映射与清单映射操作一致。空图名、封面和没有可打印范围的图框也能提取编辑。可将列的用途指定为图名、图号、比例、图幅、版本、日期、备注，供目录和打印识别；保存的图框模板会用于后续会话。");
            AddNumberedItem(doc, "先准备本地签名 DWG：每个人的签名为独立命名图块，推荐块名与姓名完全一致，例如“张三”。签名使用线段、二维多段线、圆弧、圆、椭圆、样条或实心填充。不要引用其他人员图块、外参、整库、图片或 OLE。需要嵌套的公共几何块使用 XYD_SIG_GEOMETRY_ 前缀，且只能包含该签名的必要几何。");
            AddNumberedItem(doc, "进入图框映射中的“电子签设置”，选择本地签名库，系统按姓名与同名块建立对应。可在人员表手动改正姓名或块名，一人只能有一个确定匹配。");
            AddNumberedItem(doc, "点击“添加签名位置”，选择图框样本，点选签名栏的两个角。随后在位置表填写角色和姓名属性标签；可使用设计、校对、审核、项目经理、负责人、会签或自定义角色。同一姓名属性可重复添加多个位置，每种不同有效块名的版式分别配置。");
            AddNumberedItem(doc, "图签位置不勾选“会签”，保留姓名文字。会签位置勾选“会签”，使用独立会签姓名属性；图签与会签即使同一人，也要使用不同标签。会签后台姓名值保留用于编辑和匹配，但文字始终隐藏，不受是否添加电子签控制。");
            AddNumberedItem(doc, "选中人员和位置，预览签名，检查区域宽高后应用设置并保存模板。位置使用图框局部坐标，目标图框移动、旋转和缩放时会一起变换，签名按区域等比缩放。");
            AddNumberedItem(doc, "提取当前或跨文件图框，完成姓名编辑。电子签默认关闭；仅隐藏会签文字时直接回写即可。需要电子签时勾选“增加 / 同步电子签”再回写。缺失、歧义或隔离检查失败会显示图框句柄、角色和姓名，并回滚该文件；空姓名不插入签名。");
            AddParagraph(doc, "只有本次实际使用的个人签名几何会进入目标 DWG，完整库和完整人员索引不会写入目标或安装包。重复同步会替换原位置，换人后替换对应签名并清理无引用的旧定义。取消添加勾选不会删除既有签名；需删除时点击“移除生成签名”。签名库始终保存在您自己的本地目录，模板只记录路径及配置。");

            AddTitle(doc, "曲线转多段线");
            AddParagraph(doc, "曲线转 PL（XYD_LINE2PL）接受各类有限曲线：直线、圆弧、圆、矩形/轻量多段线、旧式二维和三维多段线、椭圆/椭圆弧、样条、螺旋线，以及多线和面域的边界。先选后运行或运行后点选/框选，回车完成，Esc 取消。设置采用 CAD 命令行关键词：设置端点合并容差或[是否保留数据(D)/是否统一Z坐标(Z)/拟合误差(F)]。D、Z 直接切换并回到同一提示；F 设置正数拟合误差后回到主提示，输入容差或回车开始。容差首次 0.01、允许零；拟合误差首次 0.01、必须大于零，两者分别记忆，不再自动逐项询问。每次运行默认不保留附加数据、统一 Z。全选 PL 自动按端点容差合并开放路径，已闭合轮廓保持独立。");
            AddParagraph(doc, "统一 Z 开启时保留 X/Y，把顶点投影到世界坐标 Z=0；水平圆弧/圆保留精确弧度，倾斜圆弧/圆按拟合误差投影成折线，分段宽度按参数插值保留，厚度数值保留且拉伸方向统一为世界 Z 轴。纯竖直线投影为零长度时保留并提示。关闭统一 Z 后保留原高程及共面路径平面，非共面路径生成三维 PL，无法保留宽度或厚度时保留原对象。椭圆、样条、螺旋线及拟合旧式多段线按拟合误差处理。仅检查开放曲线的端点，内部交叉不拆分；间隙保留当前模式下的端点并补短连接。多组、孤立曲线、闭环和分叉分别处理，不同显示属性分组。");
            AddParagraph(doc, "带 XData、扩展字典或关联的对象也能转换。默认不保留数据：允许不同附加数据的线合并，新 PL 不附带原 XData、扩展字典和关联，显示属性保留。D 开启数据保留后，相同数据可合并，不同数据及独立字典、句柄引用或持久关联分别转换，保留主对象句柄、完整数据及关联；复杂轮廓的字典保留在主 PL，其他边界复制 XData，原生组包含所有新边界。一次 U 恢复整次操作及原数据。锁定、零长度、无限直线/射线及无法转换的对象保留并给出原因。例：先输入 D、Z，最后回车，即保留数据及原高程。");
            AddTitle(doc, "PL 无缝打断");
            AddParagraph(doc, "点击“绘图与文字”中的小图标“PL 打断”，或运行 XYD_PLBREAK。选择一根轻量、旧式二维或三维 PL；也可以先选一根再运行。每次默认单点模式，指定一个内部点后立即将开放 PL 分成两根，不删除任何线段，不产生缺口。命令提示“指定打断点或[多点(M)]”，点击多点或输入 M 切换；连续指定多个点，回车统一执行，两个不同内部断点得到三根开放 PL。多个断点按曲线位置排序，重复点和开放线端点跳过；离线点投影到所选 PL，支持对象捕捉和当前 UCS。");
            AddParagraph(doc, "多点模式可输入 U 撤销最后一个暂存点；S 切回单点并清除暂存点，重新指定一个点。Esc 取消整次操作，暂存期间原线不变。闭合 PL 单点打开成一根开放 PL，起终点都在指定位置；多个断点按环分段，两个不同点得到两根，原闭合边也完整保留。打断保留精确圆弧、分段宽度、厚度、法向、高程及显示属性，不使用曲线转换的统一 Z 设置。主段保留原句柄与扩展字典，所有段保留 XData，原生组包含各段；一次 CAD U 撤销恢复原线及数据。锁定图层和零长度 PL 保留并提示。");

            AddTitle(doc, "绘图与文字");
            AddParagraph(doc,
                "提供常用统计和编辑工具，包括图块计数、动态块长度统计、规格统计、曲线转 PL、PL 无缝打断、PL 转填充、CDR 曲线简化、线段总长、批量查字段、批量文本替换、查找相同、自动排号、批量旋转、批量缩放和批量改色。");
            AddParagraph(doc, "点击“绘图与文字”中的“批量改色”，或运行 XYD_SETCOLOR。可以先选对象，也可以运行后点选或框选并回车。在 AutoCAD 选色窗口中选择 ACI 索引色或 RGB 真彩色。命令会修改所选实体、块属性和各级嵌套块内的实体，包括动态图块。整批可用一次 CAD U 撤销。");
            AddParagraph(doc, "改色以选中的最外层对象所在图层为准。选中的图块在未锁定图层上时，块内位于锁定图层的实体和属性也会改色。选中的图块在锁定图层上时整块跳过。直接选中的锁层实体和外部参照也会跳过。");
            AddParagraph(doc, "批量改色会修改共享块定义。其他共用该定义的实例也会显示块内几何的新颜色，包括位于锁定图层的实例。实例自身的颜色和独立属性仅在处理该实例时修改。");
            AddParagraph(doc, "AutoCAD 的原生特性栏和属性编辑器会禁用锁定图层上的文字。点击“图库与导入”中的“解锁块图层”，或运行 XYD_UNLOCKBLOCKLAYERS，选择图块后即可解锁其块引用、块属性及各级嵌套对象用到的本地图层，再按原来的方式编辑图号、图名等属性。同图层上的其他对象也会随该图层解锁。解锁命令可用一次 CAD U 撤销。");
            AddParagraph(doc, "批量缩放（XYD_MSCALE）支持预选或运行后选择。直接输入倍率时，2 放大两倍，0.5 缩小一半。输入 P 可按百分比缩放，输入 S 可按目标尺寸缩放。默认锁定宽高比，目标尺寸可选宽或高；解锁后分别输入 X/Y 百分比或目标宽高。缩放沿世界坐标轴，以每个对象自己的包围盒中心为基点。非等比缩放保留 Z，无法按原类型精确变换的对象保留并报告。图块属性随实例联动，整批可用一次 U 撤销。");
            AddParagraph(doc,
                "部分命令支持先选择对象再执行，适合配合 AutoCAD 的快速选择工具使用。");
            AddParagraph(doc,
                "“批量文本替换”可一次填写多组替换规则，并选择严格匹配或模糊匹配。所有规则都以原始文字为基准同步处理，因此支持 A 替换为 B、B 替换为 C、C 替换为 A 这类循环替换。可处理单行文字、多行文字、块属性、标注覆盖文字、多重引线和表格单元格。");
            AddParagraph(doc,
                "“查找相同”可先选中样本，也可先启动命令再选择。勾选筛选条件并选择范围，即可选中同时满足条件的对象。查找同图层中几何宽度相同的 PL 时，勾选“图层”和“PL 几何宽度”。同时查找轻量与旧式二维 PL 时，取消勾选“对象类型”。“打印线宽”用于筛选随层、随块或以毫米表示的出图线宽。");
            AddParagraph(doc,
                "“自动排号”用于连续修改普通块或动态块的属性编号。可设置属性标签、前缀、后缀、起始数字、补零位数和递增步长，也可从 A015 这类已有编号自动续到 A016。");
            AddParagraph(doc,
                "半自动模式会按点选顺序逐个写入，并支持命令内撤销和重新设置。全自动模式可按当前 UCS 的横向、纵向、普通或蛇形顺序排列，写入前会显示旧值和新值预览。");
            AddParagraph(doc,
                "已完成排号后发现中间漏号时，可选择“插号顺延”模式。先选漏号图块，再点选它后面第一个已有编号图块；程序会给漏号块补上该号码，并将同属性、同前后缀的后续编号整体顺延。所有改动在预览确认后一次写入，可用 CAD 撤销整体恢复。");
            AddParagraph(doc,
                "跳号可配置一个或多个禁用数字，并选择只跳过尾号或跳过数字部分任意一位命中的编号。最近规则和下一号保存在当前 DWG 中，锁定图层、外部参照、字段属性和缺失目标属性的图块会安全跳过。");

            AddTitle(doc, "图片工具");
            AddParagraph(doc,
                "运行“批量嵌图”（XYD_BATCHOLE 或 BatchOLE），直接点取第一张图的左上角，再按当前来源选择文件夹或图片文件。点击“选文件夹”或输入 D 导入所选文件夹里的全部图片，点击“多选图片”或输入 F 后可按 Ctrl 或 Shift 选择若干图片。支持 JPG、JPEG、PNG、BMP、TIF、TIFF，图片随 DWG 保存和交付。");
            AddParagraph(doc,
                "点选命令行选项，或输入 H 高度、W 宽度、X 横距、Y 纵距、C 列数、R 行数。每次设置后返回插入点提示。宽高和行列各按最后选择的一项生效，图片保持原比例。首次默认高度 287、横距 150、纵距 50、每行 10 张。");
            AddParagraph(doc,
                "大图按原始像素尺寸分块嵌入。每张大图的分块组成一个 CAD 组，启用组选择时可整张选中和移动。透明像素合成到白底，多页 TIFF 只取第一页。CAD 的 OLEFRAME 为 2 时边框在屏幕可见、出图隐藏，为 0 时屏幕也隐藏。");

            AddTitle(doc, "基本使用流程");
            AddNumberedItem(doc, "在 AutoCAD 中打开需要处理的 DWG 文件。");
            AddNumberedItem(doc, "切换到 XYD 工具集 Ribbon 面板。");
            AddParagraph(doc, "工具栏采用小图标配短文字、每列最多三行的紧凑布局，减少折叠。鼠标停留在按钮上可查看完整功能名称和命令，图库下拉列表也使用小图标。自动加载保留 CAD 或天正当前选项卡；手动执行 XYD_UI 可显示并刷新 XYD 面板。");
            AddParagraph(doc, "小按钮与下拉菜单使用完整缩放的 16×16 逻辑尺寸矢量图标，大图使用 32×32，保留留白并适应显示缩放，避免图标裁切。批量缩放位于批量旋转所在列。");
            AddParagraph(doc, "如果所有工具栏都不显示，请依次输入 CLEANSCREENOFF、RIBBON、XYD_UI。工具栏加载错误会记录在用户配置目录 XYDSignTool 的 Ribbon.log 中，连续失败会停止自动重试。");
            AddNumberedItem(doc, "根据需求选择图框插入、标识系统算量、目录管理、统计测量、批量出图或批量嵌图功能。");
            AddNumberedItem(doc, "批量出图前，建议先检查图框属性中的图名、图号、比例和图幅是否完整。");
            AddNumberedItem(doc, "使用制作向导生成的图框可直接提取。普通属性块请先配置图框识别规则。");
            AddNumberedItem(doc, "批量打印完成后，请抽查 PDF 内容、比例、居中效果和图片显示效果。");
            AddParagraph(doc, "批量打印使用预检中选定的 CTB。已打开的 CTB 图纸直接出图，包含当前内存中的未保存修改。已打开的 STB 图纸复制当前内存后转换样式。未打开的 DWG 只读加载后使用临时副本。任务结束会恢复活动图纸、布局和视图，清理临时副本。失败会报告来源和原因，只有新 PDF 成功生成才替换旧文件。可按 Esc 或运行 XYD_BATCHPRINT_CANCEL 停止队列。");
            AddNumberedItem(doc, "标识算量结果和概算金额建议在正式提交前进行人工复核。");

            AddTitle(doc, "使用建议");
            AddBulletItem(doc, "图框属性越规范，目录生成和批量出图越稳定。");
            AddBulletItem(doc, "自定义图框建议统一图块名前缀，方便程序识别。");
            AddBulletItem(doc, "按属性标签自动识别改名后的标识块。旧图可运行 XYD_LOCK_SIGNS 为本地 XYD 标识启用防炸开保护。");
            AddBulletItem(doc, "标识编号如需表达连续数量，请使用 ~，例如 ZF-XQ-01~03。");
            AddBulletItem(doc, "批量出图前建议先用少量图纸测试打印机、纸张和打印样式。");
            AddBulletItem(doc, "嵌入大量高清图片会增加 DWG 文件体积，属于正常现象。");
            AddBulletItem(doc, "自动统计和概算结果仅作为辅助，请在正式交付前人工复核关键数据。");

            AddTitle(doc, "定制开发");
            AddParagraph(doc,
                "如果你需要根据公司图框、算量规则、清单格式、打印流程或内部制图标准进行定制开发，我们支持插件功能扩展和企业级定制。");
            AddParagraph(doc, "定制需求可通过邮箱联系：" + SupportEmail);

            AddTitle(doc, "开源发布");
            AddParagraph(doc, "本软件由玄宇绘世设计工作室免费开放源代码发布，GitHub 仓库地址：" + GitHubUrl);
            AddParagraph(doc,
                "本项目采用“免费开放源代码非商业同源共享许可协议”。欢迎用于学习、交流、试用和非商业分享。分享时请保留软件名称、工作室名称、版权声明和 GitHub 仓库地址。");
            AddParagraph(doc,
                "如果你修改、扩展或基于本项目进行二次开发并对外分发，必须继续公开完整源代码，并保留本项目版权声明和仓库地址。");
            AddParagraph(doc,
                "禁止任何人对本插件进行倒卖、付费转售、打包售卖、去除版权后再分发，或以盈利为目的将本插件作为商品销售。商业授权、企业定制、闭源集成或付费交付请联系玄宇绘世设计工作室。");

            AddTitle(doc, "版权声明");
            AddParagraph(doc, "字体使用与授权。铁路标识的常规中文字体默认为汉仪中黑简。商务候车等部分模板默认使用幼圆，英文和编号默认使用 Arial。上述字体及用户自行指定或替换的其他字体，其权利归各自权利人所有。玄宇绘世设计工作室不提供任何第三方字体的使用授权，本插件的许可不包含字体许可。请用户根据设计、出图、制作、发布或交付等实际用途，自行向相应字体权利人或其授权渠道核实许可范围，并在使用前取得所需授权。");
            AddParagraph(doc, "本插件由玄宇绘世设计工作室开发并维护。");
            AddParagraph(doc,
                "未经授权，不得对本插件进行反编译、破解、复制分发、二次销售或用于其他侵犯作者权益的行为。");
            AddParagraph(doc,
                "本插件作为 AutoCAD 辅助工具提供，使用过程中产生的图纸、清单、打印文件和统计结果，请用户根据实际项目要求自行核对。因使用不当、图纸数据异常、第三方软件环境问题，或用户未复核统计/概算结果造成的偏差，开发者不承担由此产生的项目责任。");
            AddParagraph(doc, "© 玄宇绘世设计工作室. All rights reserved.");

            return doc;
        }

        private static void AddTitle(FlowDocument doc, string text)
        {
            Paragraph paragraph = new Paragraph(new Run(text))
            {
                FontSize = 18,
                FontWeight = FontWeights.SemiBold,
                Foreground = new SolidColorBrush(Color.FromRgb(17, 71, 122)),
                Margin = new Thickness(0, 18, 0, 7)
            };
            doc.Blocks.Add(paragraph);
        }

        private static void AddParagraph(FlowDocument doc, string text)
        {
            doc.Blocks.Add(new Paragraph(new Run(text))
            {
                Margin = new Thickness(0, 0, 0, 8)
            });
        }

        private static void AddBulletItem(FlowDocument doc, string text)
        {
            doc.Blocks.Add(new Paragraph(new Run("• " + text))
            {
                Margin = new Thickness(12, 0, 0, 5)
            });
        }

        private static void AddNumberedItem(FlowDocument doc, string text)
        {
            int number = 1;
            if (doc.Blocks.LastBlock is Paragraph last && last.Tag is int lastNumber)
            {
                number = lastNumber + 1;
            }

            Paragraph paragraph = new Paragraph(new Run(number + ". " + text))
            {
                Margin = new Thickness(12, 0, 0, 5),
                Tag = number
            };
            doc.Blocks.Add(paragraph);
        }
    }
}
