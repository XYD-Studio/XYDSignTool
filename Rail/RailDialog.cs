using System;
using System.Drawing;
using System.Globalization;
using System.Linq;
using System.Collections.Generic;
using System.Windows.Forms;
using Cad=Autodesk.AutoCAD.ApplicationServices.Application;

namespace XYDSignTool.Rail
{
    internal sealed class RailDialog : Form
    {
        readonly FlowLayoutPanel rows;
        readonly Button ok;
        readonly ToolTip hints=new ToolTip();
        protected override void Dispose(bool disposing)
        {
            if(disposing)hints?.Dispose();
            base.Dispose(disposing);
        }
        sealed class CurveValue : Label
        {
            protected override void OnPaint(PaintEventArgs e)
            {
                var r=ClientRectangle;r.Inflate(-6,0);
                TextRenderer.DrawText(e.Graphics,Text,Font,r,ForeColor,TextFormatFlags.SingleLine|
                    TextFormatFlags.VerticalCenter|TextFormatFlags.EndEllipsis|TextFormatFlags.NoPrefix);
            }
        }
        internal RailDialog(string caption,string action)
        {
            Text=caption;Font=new Font("Microsoft YaHei UI",9);
            ClientSize=new Size(578,494);FormBorderStyle=FormBorderStyle.FixedDialog;
            StartPosition=FormStartPosition.CenterParent;MaximizeBox=false;MinimizeBox=false;
            ShowInTaskbar=false;AutoScaleDimensions=new SizeF(96,96);AutoScaleMode=AutoScaleMode.Dpi;
            rows=new FlowLayoutPanel{Dock=DockStyle.Fill,AutoScroll=true,FlowDirection=FlowDirection.TopDown,WrapContents=false,Padding=new Padding(12)};
            var bottom=new FlowLayoutPanel{Height=54,Padding=new Padding(8),FlowDirection=FlowDirection.RightToLeft,Dock=DockStyle.Bottom};
            ok=new Button{Text=action,Width=126,Height=32,DialogResult=DialogResult.OK};
            var cancel=new Button{Text="取消",Width=86,Height=32,DialogResult=DialogResult.Cancel};
            bottom.Controls.AddRange(new Control[]{ok,cancel});
            Controls.Add(rows);Controls.Add(bottom);AcceptButton=ok;CancelButton=cancel;
        }
        static Label Caption(string value,int width=114)=>new Label{Text=value,ForeColor=SystemColors.ControlText,UseMnemonic=false,Width=width,Height=27,TextAlign=ContentAlignment.MiddleLeft};
        void Row(params Control[] items)
        {
            var line=new FlowLayoutPanel{Width=526,Height=33,Margin=new Padding(1),WrapContents=false};
            line.Controls.AddRange(items);rows.Controls.Add(line);
        }
        ComboBox SelectRow(string title,string[] values,int index)
        {
            var box=new ComboBox{DropDownStyle=ComboBoxStyle.DropDownList,Width=378};
            box.Items.AddRange(values);box.SelectedIndex=index;
            Row(Caption(title),box);return box;
        }
        bool Confirm()=>Cad.ShowModalDialog(this)==DialogResult.OK;
        internal static int Choose(string title,string[] labels)
        {
            using(var f=new RailDialog(title,"确定")){
                f.ClientSize=new Size(578,140);var b=f.SelectRow("选项",labels,0);
                return f.Confirm()?b.SelectedIndex:-1;
            }
        }
        internal static int ChooseSign()
        {
            using(var f=new RailDialog("插入铁路标识","下一步")){
                var selected=f.SignRows();
                return f.Confirm()?selected():-1;
            }
        }
        internal Func<int> SignRows()
        {
            ClientSize=new Size(578,176);
            var type=SelectRow("标识分类",new[]{"发光标识","不发光标识"},-1);
            var sign=SelectRow("图块名称",new string[0],-1);
            sign.MaxDropDownItems=16;sign.IntegralHeight=true;
            int[] ids=null;
            type.SelectedIndexChanged+=(sender,e)=>{
                ids=Sign.Kinds(type.SelectedIndex);
                sign.Items.Clear();sign.Items.AddRange(ids.Select(i=>Sign.Names[i]).ToArray());
                sign.SelectedIndex=0;
            };
            sign.SelectedIndexChanged+=(sender,e)=>ok.Enabled=sign.SelectedIndex>=0;
            type.SelectedIndex=0;
            return ()=>ids[sign.SelectedIndex];
        }
        internal static bool Coaches(Sign s,out int[] groups,out double gap)
        {
            groups=null;gap=40;
            using(var f=new RailDialog("车厢位置标","下一步")){
                f.ClientSize=new Size(578,410);
                var mode=f.SelectRow("插入方式",new[]{"单块","按编组排列"},0);
                var boxes=s.Pages.Select(v=>v.Split('·')[0].Trim()).Distinct()
                    .Select(v=>new CheckBox{Text=v,Width=360,Height=27,Enabled=false,Checked=true}).ToArray();
                foreach(var box in boxes)f.Row(box);
                var spacing=new TextBox{Text="40",Width=110,Enabled=false};
                f.Row(Caption("净距（毫米）"),spacing,Caption("每组一行，整行成块，上下左右等距。",270));
                var colored=new CheckBox{Text="使用 CDR 配色",AutoSize=true,Enabled=false};
                f.Row(colored);
                mode.SelectedIndexChanged+=(sender,e)=>{
                    foreach(var box in boxes)box.Enabled=mode.SelectedIndex==1;
                    spacing.Enabled=colored.Enabled=mode.SelectedIndex==1;
                };
                f.FormClosing+=(sender,e)=>{
                    if(f.DialogResult!=DialogResult.OK||mode.SelectedIndex!=1)return;
                    if(!boxes.Any(b=>b.Checked)||!double.TryParse(spacing.Text,out double val)||!(val>=0&&val<=100000)){
                        MessageBox.Show(f,"请至少选择一个编组，净距应为 0 至 100000 毫米。");e.Cancel=true;
                    }
                };
                if(!f.Confirm())return false;
                if(mode.SelectedIndex==1){
                    groups=Enumerable.Range(0,boxes.Length).Where(j=>boxes[j].Checked).ToArray();
                    gap=double.Parse(spacing.Text);s.Tint=colored.Checked;
                }
                return true;
            }
        }
        internal static bool Edit(Sign s,bool insert)
        {
            using(var f=new RailDialog(Sign.Names[s.Kind]+(s.OldGuide?" · 旧版双编号":""),insert?"指定插入点":"应用修改")){
                var state=f.SelectRow("标识状态",s.Pages,s.State);
                f.Row(Caption(s.Screen?"宽高对应单块静态牌，屏幕尺寸可单独设置（毫米）":s.Mode=="split"?"填写总宽度，两块牌各占一半（毫米）":"尺寸以毫米计。图文比例 100 表示自动适配。",510));
                var fields=new Dictionary<int,TextBox>();
                foreach(int i in s.Dims)fields.Add(i,new TextBox{Width=112,Text=Sign.F(s.Size[i])});
                f.Row(Caption(Sign.Tags[0]),fields[0],Caption(Sign.Tags[1]),fields[1]);
                if(s.Screen)f.Row(Caption(Sign.Tags[2]),fields[2],Caption(Sign.Tags[3]),fields[3]);
                if(s.Fixed)foreach(var field in fields.Values)field.ReadOnly=true;
                var radius=new TextBox{Width=112,Text=Sign.F(s.Radius)};
                if(s.Mode=="round")f.Row(Caption("圆角半径"),radius,Caption("单位为毫米，输入 0 使用直角。",274));
                var tint=new CheckBox{Text="使用 CDR 配色",Checked=s.Tint,AutoSize=true};
                var wipe=new CheckBox{Text="底层遮罩",Checked=s.Wipe,AutoSize=true};
                f.Row(Caption("图文比例 (%)"),fields[4],tint,wipe);
                if(s.Mode=="wall"){
                    var choose=new Button{Text="自选底色",Width=112,Height=29};
                    var reset=new Button{Text="恢复原稿配色",Width=132,Height=29};
                    if(s.WallColor>=0)choose.BackColor=Color.FromArgb(s.WallColor|unchecked((int)0xff000000));
                    choose.Click+=(sender,e)=>{
                        using(var picker=new ColorDialog{FullOpen=true,Color=choose.BackColor})
                            if(picker.ShowDialog(f)==DialogResult.OK){
                                choose.BackColor=picker.Color;s.WallColor=picker.Color.ToArgb()&0xffffff;tint.Checked=true;
                            }
                    };
                    reset.Click+=(sender,e)=>{choose.UseVisualStyleBackColor=true;choose.BackColor=SystemColors.Control;s.WallColor=-1;};
                    f.Row(choose,reset);
                }
                var solo=new CheckBox{Text="当前状态文字独立",Width=200,Checked=s.Independent(s.State)};
                if(s.Map.Length>0&&s.Pages.Length>1)f.Row(solo,Caption("取消勾选后沿用其他共用状态的文字",300));
                var words=new Dictionary<int,TextBox>();
                int fixedRows=f.rows.Controls.Count;
                Action display=()=>{
                    while(f.rows.Controls.Count>fixedRows)f.rows.Controls[fixedRows].Dispose();
                    words.Clear();
                    foreach(var i in s.Indices.Where(i=>s.Page(i)==s.State)){
                        var box=new TextBox{Width=308,Text=s.Text[i],ReadOnly=s.Outlined(i),MaxLength=240};
                        words.Add(i,box);f.Row(Caption(s.Map[i][1]),box,Caption(s.Outlined(i)?"已转曲":"",76));
                    }
                };
                void SaveWords(){
                    if(s.Independent(s.State)!=solo.Checked)s.Sync(s.State,solo.Checked);
                    foreach(var item in words)if(!item.Value.ReadOnly&&item.Value.Modified)
                        s.Edit(item.Key,item.Value.Text,false);
                }
                bool loading=false;
                state.SelectedIndexChanged+=(sender,e)=>{
                    if(loading)return;
                    loading=true;
                    try{
                        SaveWords();
                        s.ChangeState(state.SelectedIndex);solo.Checked=s.Independent(s.State);
                        if(s.Variable)foreach(int idx in new[]{0,1})if(!fields[idx].Modified)fields[idx].Text=Sign.F(s.Size[idx]);
                        if(insert&&!s.Variable&&!fields[0].Modified){s.DefaultDimensions();fields[0].Text=Sign.F(s.Size[0]);}
                        display();
                    }catch(System.Exception ex){MessageBox.Show(f,ex.Message);state.SelectedIndex=s.State;}
                    finally{loading=false;}
                };
                f.FormClosing+=(sender,e)=>{
                    if(f.DialogResult!=DialogResult.OK)return;
                    try{
                        foreach(var item in fields)s.Size[item.Key]=double.Parse(item.Value.Text.Trim(),NumberStyles.Float,CultureInfo.InvariantCulture);
                        if(s.Mode=="round")s.Radius=double.Parse(radius.Text.Trim(),CultureInfo.InvariantCulture);
                        s.Validate();s.Tint=tint.Checked;s.Wipe=wipe.Checked;SaveWords();
                    }catch(System.Exception ex){e.Cancel=true;MessageBox.Show(f,ex.Message);}
                };
                display();return f.Confirm();
            }
        }
        internal Dictionary<int,CheckBox> CurveRows(Sign s,out CheckBox group)
        {
            Row(Caption("只处理勾选的文字。共用同一内容的其他状态将同步转曲。",510));
            var items=new Dictionary<int,CheckBox>();
            foreach(int i in s.Indices.Where(i=>s.Page(i)==s.State&&!s.Outlined(i))){
                string title=s.Map[i][1];
                var b=new CheckBox{Checked=true,Width=25,Height=27,AccessibleName=title};
                var tag=Caption(title,105);
                var value=new CurveValue{Text=s.Text[i].Length==0?"（空）":s.Text[i],Width=364,Height=27,
                    ForeColor=SystemColors.WindowText,BackColor=SystemColors.Window,Cursor=Cursors.Hand,
                    BorderStyle=BorderStyle.FixedSingle,AccessibleName=title+"内容"};
                hints.SetToolTip(value,value.Text);
                tag.Click+=(sender,e)=>b.Checked=!b.Checked;
                value.Click+=(sender,e)=>b.Checked=!b.Checked;
                Row(b,tag,value);items.Add(i,b);
            }
            group=new CheckBox{Text="本实例所有状态和文字（包括独立状态）",AutoSize=true};
            Row(group);
            return items;
        }
        internal static bool Curve(Sign s)
        {
            using(var f=new RailDialog(Sign.Names[s.Kind]+"  ·  选中文字转曲","转为填充")){
                var items=f.CurveRows(s,out var group);
                if(items.Count==0)return true;
                if(!f.Confirm())return false;
                if(group.Checked)s.Mask=s.Full;
                else foreach(var item in items)if(item.Value.Checked)s.Edit(item.Key,s.Text[item.Key],true);
                return true;
            }
        }
        internal static bool Fonts(Sign s,List<Sign> targets,int scope,out string cn,out string en,out string source)
        {
            cn=en=source=null;
            string title=scope==0?Sign.Names[s.Kind]:scope==1?"框选标识":"全图标识";
            using(var f=new RailDialog("标识字体 · "+title,"应用并重排")){
                f.ClientSize=new Size(578,scope==0?238:307);
                var used=targets.SelectMany(t=>new[]{false,true}.Where(t.HasLive).Select(english=>Sign.Family(english?t.En:t.Cn)))
                    .Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(n=>n).ToArray();
                string[] names;
                using(var coll=new System.Drawing.Text.InstalledFontCollection())
                    names=coll.Families.Select(ff=>Sign.Family(ff.Name)).Concat(used)
                        .Concat(new[]{s.TemplateCn,Sign.DefaultEn,Sign.Family(s.Cn),Sign.Family(s.En)})
                        .Distinct().OrderBy(n=>n).ToArray();
                ComboBox mode=scope==0?null:f.SelectRow("修改方式",new[]{"按语言统一","按原字体替换"},0);
                var a=f.SelectRow("中文字体",names,Array.IndexOf(names,Sign.Family(s.Cn)));
                var b=f.SelectRow("英文字体",names,Array.IndexOf(names,Sign.Family(s.En)));
                var from=f.SelectRow("原字体",used,used.Length>0?0:-1);
                var to=f.SelectRow("替换为",names,Array.IndexOf(names,Sign.Family(s.Cn)));
                var reset=new Button{Text="恢复默认字体",Width=120,Height=29};
                reset.Click+=(sender,e)=>{a.SelectedItem=s.TemplateCn;b.SelectedItem=Sign.DefaultEn;};
                var note=Caption("",385);
                f.Row(reset,note);
                f.Row(Caption("已转曲的文字保留原字形。编号和楼层括号使用英文字体。",515));
                void Display(){
                    bool match=mode!=null&&mode.SelectedIndex==1;
                    a.Parent.Visible=b.Parent.Visible=reset.Visible=!match;
                    from.Parent.Visible=to.Parent.Visible=match;
                    a.Enabled=scope!=0||s.HasLive(false);
                    b.Enabled=scope!=0||s.HasLive(true);
                    note.Text=match?(used.Length==0?"没有可替换的字体。":"只替换所选原字体，其他字体保持不变。"):
                        scope==2?"本图后续插入的标识也将使用这套字体。":"仅修改所选标识，图纸默认字体保持不变。";
                    f.ok.Enabled=!match||(used.Length>0&&!Equals(from.SelectedItem,to.SelectedItem));
                }
                if(mode!=null)mode.SelectedIndexChanged+=(sender,e)=>Display();
                from.SelectedIndexChanged+=(sender,e)=>Display();
                to.SelectedIndexChanged+=(sender,e)=>Display();
                Display();
                if(!f.Confirm())return false;
                if(mode!=null&&mode.SelectedIndex==1){
                    source=(string)from.SelectedItem;cn=en=(string)to.SelectedItem;
                }else{cn=(string)a.SelectedItem;en=(string)b.SelectedItem;}
                return true;
            }
        }
    }
}
