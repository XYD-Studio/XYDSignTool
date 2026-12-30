using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Text;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows.Forms;

namespace XYDSignTool.CdrImport
{
    internal sealed class ImportDialog : Form
    {
        private static readonly Color Blue=Color.FromArgb(12,90,163);
        private readonly string file;
        private readonly Preview preview=new Preview();
        private readonly ComboBox pages,fill,blocks,mask;
        private readonly CheckBox editable;
        private readonly Label info,sourceSize,targetSize,anchorName,notice;
        private readonly Button ok;
        private readonly TextBox[] dimensions=new TextBox[3];
        private readonly Dictionary<int,Artwork> cache=new Dictionary<int,Artwork>();
        private readonly CancellationTokenSource stop=new CancellationTokenSource();
        private bool syncing,loading;
        private Box bounds;
        internal readonly Settings Options=new Settings();
        internal List<Item> Selection => preview.Selected.ToList();
        internal string Report { get; private set; } = "";
        private readonly string[] anchors={"左上角","上边中点","右上角","左边中点","中心","右边中点","左下角","下边中点","右下角"};

        internal ImportDialog(string path)
        {
            file=path;
            Text="导入 CDR　·　"+Path.GetFileName(path);
            Font=new Font("Microsoft YaHei UI",9.5f);
            FormBorderStyle=FormBorderStyle.FixedDialog;
            MaximizeBox=MinimizeBox=ShowInTaskbar=false;
            StartPosition=FormStartPosition.CenterParent;
            BackColor=Color.FromArgb(246,248,251);
            ForeColor=Color.FromArgb(28,49,77);
            AutoScaleDimensions=new SizeF(96,96);
            AutoScaleMode=AutoScaleMode.Dpi;
            ClientSize=new Size(912,560);
            SuspendLayout();
            pages=Choice(18,18,113,"读取中…");
            pages.SelectedIndexChanged+=(s,e)=> { if (!syncing && pages.SelectedIndex>=0) LoadPage(pages.SelectedIndex+1); };
            info=Caption("",142,16,175);
            ButtonAt("适合窗口",317,14,96).Click+=(s,e)=>preview.Fit();
            ButtonAt("整页",420,14,82).Click+=(s,e)=>preview.SelectAll();
            Add(preview,18,56,484,375);
            preview.Changed=RefreshSelection;
            Caption("向右框选包含对象，向左框选相交对象　·　滚轮缩放，中键平移",18,434,495).ForeColor=Color.SlateGray;
            sourceSize=Caption("",18,462,483);
            fill=Setting("填充",17,"仅轮廓","仅原色填充","原色填充＋轮廓");
            fill.SelectedIndex=1;
            blocks=Setting("成块",61,"不组成块","整体组成块","按 CDR 最外层群组成块");
            mask=Setting("遮罩",105,"关闭","整体矩形","分组矩形","贴合外轮廓");
            editable=Add(new CheckBox{Text="保持文字可编辑",Checked=true},526,144,168,30);
            Caption("缺失字体可替换",697,144,195).ForeColor=Color.SlateGray;
            Add(new Label{BackColor=Color.Gainsboro},526,186,364,1);
            for(int i=0;i<3;i++)
            {
                int k=i;
                Caption(new[]{"倍率","宽度  mm","高度  mm"}[i],526+i*124,197,117);
                dimensions[i]=Add(new TextBox{Text=i==0?"1":""},526+i*124,230,115,28);
                dimensions[i].TextChanged+=(s,e)=> { if(!syncing) ResizeDrawing(k); };
            }
            Caption("按原图比例联动　·　1 毫米对应 1 图纸单位",526,260,365).ForeColor=Color.SlateGray;
            Caption("插入基点",526,306,100);
            anchorName=Caption("中心",526,341,102);
            anchorName.ForeColor=Blue;
            for(int i=0;i<9;i++)
            {
                int k=i;
                var radio=Add(new RadioButton { Appearance=Appearance.Button,Text="●",TextAlign=ContentAlignment.MiddleCenter,
                    AccessibleName=anchors[i],Checked=i==4,FlatStyle=FlatStyle.Flat },638+i%3*46,301+i/3*36,42,32);
                radio.FlatAppearance.CheckedBackColor=Color.FromArgb(211,234,255);
                radio.FlatAppearance.BorderColor=Color.LightSteelBlue;
                radio.CheckedChanged+=(s,e)=>{
                    if(!radio.Checked) return;
                    Options.Anchor=preview.AnchorIndex=k;
                    anchorName.Text=anchors[k];
                    preview.Invalidate();
                };
            }
            Caption("橙点为基点",789,338,109).ForeColor=Color.SlateGray;
            notice=Add(new Label{ForeColor=Color.FromArgb(127,82,18),AutoEllipsis=true,UseMnemonic=false},526,418,365,74);
            Add(new Label{BackColor=Color.Gainsboro},0,495,912,1);
            targetSize=Caption("",18,510,628);
            ok=ButtonAt("指定插入点",662,508,135);
            ok.FlatStyle=FlatStyle.Flat;
            ok.BackColor=Blue;
            ok.ForeColor=Color.White;
            ok.Click+=(s,e)=>Accept();
            var cancel=ButtonAt("取消",807,508,85);
            cancel.DialogResult=DialogResult.Cancel;
            AcceptButton=ok; CancelButton=cancel;
            FormClosing+=(s,e)=>stop.Cancel();
            Shown+=(s,e)=>LoadPage(1);
            ResumeLayout();
        }

        private T Add<T>(T control,int x,int y,int w,int h) where T:Control
        {
            control.SetBounds(x,y,w,h);
            Controls.Add(control);
            return control;
        }
        private Label Caption(string text,int x,int y,int w) => Add(new Label{Text=text,AutoEllipsis=true,
            TextAlign=ContentAlignment.MiddleLeft,UseMnemonic=false},x,y,w,30);
        private Button ButtonAt(string text,int x,int y,int w) => Add(new Button{Text=text,BackColor=Color.White},x,y,w,36);
        private ComboBox Choice(int x,int y,int w,params string[] options)
        {
            var list=Add(new ComboBox{DropDownStyle=ComboBoxStyle.DropDownList},x,y,w,30);
            list.Items.AddRange(options); list.SelectedIndex=0;
            return list;
        }
        private ComboBox Setting(string name,int y,params string[] options)
        {
            Caption(name,526,y-2,70);
            return Choice(601,y,289,options);
        }

        private void Post(Action action)
        {
            if (stop.IsCancellationRequested) return;
            try { BeginInvoke(new Action(()=> { if(!stop.IsCancellationRequested) action(); })); }
            catch (InvalidOperationException) when (stop.IsCancellationRequested) { }
        }

        private void LoadPage(int number)
        {
            if (cache.TryGetValue(number,out Artwork prior)) { Display(prior); return; }
            loading=true;
            ok.Enabled=pages.Enabled=preview.Enabled=false;
            info.Text="正在读取…";
            targetSize.Text="准备读取磁盘副本…";
            var worker=new Thread(()=>{
                try
                {
                    var reader=new CorelReader(stop.Token,s=>Post(()=>targetSize.Text=s));
                    Artwork page=reader.Read(file,number);
                    Post(()=>{cache[number]=page;Display(page);});
                }
                catch (OperationCanceledException) { }
                catch (Exception ex)
                {
                    Post(()=>{
                        MessageBox.Show(this,"无法读取第 "+number+" 页。\n"+ex.Message+"\n请检查文件版本和 CorelDRAW 是否可用。","导入 CDR",
                            MessageBoxButtons.OK,MessageBoxIcon.Warning);
                        if (cache.Count==0) { DialogResult=DialogResult.Cancel; Close(); }
                        else Display(cache.Values.First());
                    });
                }
            }) { IsBackground=true,Name="XYD CorelDRAW" };
            worker.SetApartmentState(ApartmentState.STA);
            worker.Start();
        }

        private void Display(Artwork art)
        {
            syncing=true;
            pages.Items.Clear();
            for(int i=1;i<=art.Count;i++) pages.Items.Add("第 "+i+" 页");
            pages.SelectedIndex=art.Page-1;
            pages.Enabled=preview.Enabled=true;
            syncing=loading=false;
            Report=art.Report;
            notice.Text=(art.Fast?"快速读取完成　":"")+Report;
            preview.ShowPage(art);
        }

        private static string Num(double v) => v.ToString("0.########",CultureInfo.CurrentCulture);
        private void RefreshSelection()
        {
            if (loading) return;
            var chosen=preview.Selected;
            info.Text="已选 "+chosen.Count+" 个对象";
            bounds=chosen.Count>0 ? Artwork.Bounds(chosen) : default(Box);
            sourceSize.Text="原始尺寸　"+Num(bounds.W)+" × "+Num(bounds.H)+" mm";
            dimensions[1].Enabled=bounds.W>0;
            dimensions[2].Enabled=bounds.H>0;
            ResizeDrawing(0);
        }

        private void ResizeDrawing(int changed)
        {
            if (loading) return;
            double unit=changed==0?1:changed==1?bounds.W:bounds.H;
            bool valid=double.TryParse(dimensions[changed].Text,NumberStyles.Float,CultureInfo.CurrentCulture,out double v)
                && unit>0 && v>0 && !double.IsInfinity(v/unit) && v/unit>0 && !double.IsInfinity(v/unit*Math.Max(bounds.W,bounds.H));
            ok.Enabled=valid && preview.Selected.Count>0;
            if (!valid) { targetSize.Text="请输入大于零的有效数字。"; return; }
            Options.Scale=v/unit;
            double w=Options.Scale*bounds.W,h=Options.Scale*bounds.H;
            syncing=true;
            if(changed!=0) dimensions[0].Text=Num(Options.Scale);
            if(changed!=1) dimensions[1].Text=Num(w);
            if(changed!=2) dimensions[2].Text=Num(h);
            syncing=false;
            targetSize.Text=ok.Enabled?"目标尺寸　"+Num(w)+" × "+Num(h)+" mm":"未选中可导入对象，请重新框选或切换页面。";
        }

        private void Accept()
        {
            if(!ok.Enabled) return;
            Options.Fill=(FillMode)fill.SelectedIndex;
            Options.Blocks=(BlockMode)blocks.SelectedIndex;
            Options.Mask=(MaskMode)mask.SelectedIndex;
            Options.Editable=editable.Checked;
            if (Options.Editable && !ResolveFonts()) return;
            DialogResult=DialogResult.OK;
        }

        private bool ResolveFonts()
        {
            var names=Selection.Where(i=>i.Text!=null).Select(i=>i.Text.Font).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            if (names.Count==0) return true;
            var installed=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            using(var fonts=new InstalledFontCollection())
            foreach(var family in fonts.Families)
            using(family)
            {
                installed.Add(family.Name);
                installed.Add(family.GetName(1033));
                installed.Add(family.GetName(2052));
            }
            foreach(var name in names.Where(n=>!installed.Contains(n)))
            {
                using (var dialog=new Form {Text="选择替代字体",Font=Font,ClientSize=new Size(420,155),
                    StartPosition=FormStartPosition.CenterParent,FormBorderStyle=FormBorderStyle.FixedDialog,
                    AutoScaleMode=AutoScaleMode.Dpi,AutoScaleDimensions=new SizeF(96,96),MaximizeBox=false,MinimizeBox=false})
                {
                    var label=new Label {Text="未找到“"+name+"”。替换后请复核字宽和换行。",Left=16,Top=14,Width=390,Height=43};
                    var list=new ComboBox { Left=16,Top=60,Width=388,DropDownStyle=ComboBoxStyle.DropDownList };
                    list.Items.AddRange(installed.Where(n=>!n.StartsWith("@")).OrderBy(n=>n).ToArray());
                    list.SelectedItem=Options.Fonts.TryGetValue(name,out string prior)?prior:"微软雅黑";
                    if (list.SelectedIndex<0 && list.Items.Count>0) list.SelectedIndex=0;
                    var apply=new Button {Text="使用该字体",Left=192,Top=104,Width=112,Height=34,DialogResult=DialogResult.OK,Enabled=list.SelectedIndex>=0};
                    var back=new Button {Text="返回",Left=314,Top=104,Width=90,Height=34,DialogResult=DialogResult.Cancel};
                    dialog.Controls.AddRange(new Control[]{label,list,apply,back});
                    dialog.AcceptButton=apply; dialog.CancelButton=back;
                    if(dialog.ShowDialog(this)!=DialogResult.OK) return false;
                    Options.Fonts[name]=(string)list.SelectedItem;
                }
            }
            return true;
        }
    }
}
