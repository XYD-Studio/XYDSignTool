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
        internal static bool Edit(Sign s,bool insert)
        {
            using(var f=new RailDialog(Sign.Names[s.Kind],insert?"指定插入点":"应用修改")){
                var state=f.SelectRow("标识状态",Sign.States[s.Kind],s.State);
                f.Row(Caption(s.Screen?"宽高对应单块静态牌，屏幕尺寸可单独设置（毫米）":s.Mode=="split"?"填写总宽度，两块牌各占一半（毫米）":"尺寸以毫米计。图文比例 100 表示自动适配。",510));
                var fields=new Dictionary<int,TextBox>();
                foreach(int i in s.Dims)fields.Add(i,new TextBox{Width=112,Text=Sign.F(s.Size[i])});
                f.Row(Caption(Sign.Tags[0]),fields[0],Caption(Sign.Tags[1]),fields[1]);
                if(s.Screen)f.Row(Caption(Sign.Tags[2]),fields[2],Caption(Sign.Tags[3]),fields[3]);
                var tint=new CheckBox{Text="使用 CDR 配色",Checked=s.Tint,AutoSize=true};
                var wipe=new CheckBox{Text="底层遮罩",Checked=s.Wipe,AutoSize=true};
                f.Row(Caption("图文比例 (%)"),fields[4],tint,wipe);
                var solo=new CheckBox{Text="当前状态文字独立",Width=200,Checked=s.Independent(s.State)};
                f.Row(solo,Caption("取消勾选后沿用其他共用状态的文字",300));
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
                        s.State=state.SelectedIndex;solo.Checked=s.Independent(s.State);
                        if(insert&&!fields[0].Modified){s.DefaultDimensions();fields[0].Text=Sign.F(s.Size[0]);}
                        display();
                    }catch(System.Exception ex){MessageBox.Show(f,ex.Message);state.SelectedIndex=s.State;}
                    finally{loading=false;}
                };
                f.FormClosing+=(sender,e)=>{
                    if(f.DialogResult!=DialogResult.OK)return;
                    try{
                        foreach(var item in fields)s.Size[item.Key]=double.Parse(item.Value.Text.Trim(),NumberStyles.Float,CultureInfo.InvariantCulture);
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
        internal static bool Fonts(Sign s)
        {
            using(var f=new RailDialog("全图铁路标识字体","更换并排版")){
                f.ClientSize=new Size(578,235);
                string[] names;
                using(var coll=new System.Drawing.Text.InstalledFontCollection())
                    names=coll.Families.Select(ff=>ff.Name).Concat(new[]{Sign.DefaultCn,Sign.DefaultEn,s.Cn,s.En}).Distinct().OrderBy(n=>n).ToArray();
                var a=f.SelectRow(Sign.Chinese,names,Array.IndexOf(names,s.Cn));
                var b=f.SelectRow(Sign.English,names,Array.IndexOf(names,s.En));
                var reset=new Button{Text="恢复默认字体",Width=115,Height=29};
                reset.Click+=(sender,e)=>{a.SelectedItem=Sign.DefaultCn;b.SelectedItem=Sign.DefaultEn;};
                f.Row(reset,Caption("已转曲的文字保留原字形。",355));
                if(!f.Confirm())return false;
                s.Cn=(string)a.SelectedItem;s.En=(string)b.SelectedItem;return true;
            }
        }
    }
}
