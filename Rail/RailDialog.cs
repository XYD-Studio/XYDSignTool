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
        internal static int ChooseSign(StudioLibrary library=null)
        {
            using(var f=new RailDialog("插入铁路标识","下一步")){
                var selected=f.SignRows(library);
                return f.Confirm()?selected():-1;
            }
        }
        internal Func<int> SignRows(StudioLibrary library=null)
        {
            ClientSize=new Size(578,library==null?176:231);
            var source=Caption(library?.Label??"",344);
            var browse=StudioWindow.B("选择图库…",144,()=>{});
            if(library!=null)Row(source,browse);
            var type=SelectRow("标识分类",new[]{"发光标识","不发光标识"},-1);
            var sign=SelectRow("图块名称",new string[0],-1);
            sign.MaxDropDownItems=16;sign.IntegralHeight=true;
            int[] ids=null;
            void RefreshKinds(){
                ids=Sign.Kinds(type.SelectedIndex);
                if(library!=null)ids=ids.Concat(library.Templates.Select((v,i)=>new{v,i})
                    .Where(x=>x.v.Base<0&&x.v.Unlit==(type.SelectedIndex==1)).Select(x=>Sign.Names.Length+x.i)).ToArray();
                sign.Items.Clear();sign.Items.AddRange(ids.Select(i=>i<Sign.Names.Length?Sign.Names[i]:
                    library.Templates[i-Sign.Names.Length].Name+"　[自制]").ToArray());
                sign.SelectedIndex=0;
            }
            type.SelectedIndexChanged+=(sender,e)=>RefreshKinds();
            browse.Click+=(sender,e)=>{
                try{
                    if(library.Switch(this,false)){source.Text=library.Label;RefreshKinds();}
                }catch(Exception ex){MessageBox.Show(this,ex.Message);}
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
        static readonly string[] Compass={"无箭头","↑ 向上","↗ 右上","→ 向右","↘ 右下","↓ 向下","↙ 左下","← 向左","↖ 左上"};
        static ComboBox DirectionBox(string title,string[] choices,int value,int width){
            var b=new ComboBox{DropDownStyle=ComboBoxStyle.DropDownList,Width=width,AccessibleName=title};
            b.Items.AddRange(choices);b.SelectedIndex=value;return b;
        }
        void DirectionRows(Sign s,string key){
            var parts=s.Routes[key].ToCharArray();
            bool hasArrow=parts[0]!='9',hasIcon=parts[1]!='9',canMove=parts[2]!='9';
            string section=key[2]=='L'?"左侧":key[2]=='R'?"右侧":"主牌";
            var arrow=DirectionBox(section+"箭头方向",Compass,hasArrow?parts[0]-'0':0,101);
            var icon=DirectionBox(section+"图标朝向",new[]{"↑ 向上","→ 向右","↓ 向下","← 向左"},hasIcon?(parts[1]-'1')/2:0,103);
            var edge=DirectionBox(section+"箭头位置",new[]{"箭头居左","箭头居右"},canMove?parts[2]-'1':0,111);
            bool number=s.Kind==58||s.Kind==22||s.Kind==59&&key[2]=='R';
            var order=DirectionBox(section+"图文排列",number?new[]{"编号在前","站台在前"}:
                new[]{"图标在前","文字在前"},parts[3]=='2'?1:0,111);
            var line=new List<Control>{Caption(section+"方向",76)};
            if(hasArrow){line.Add(Caption("箭头",38));line.Add(arrow);}
            if(hasIcon){line.Add(Caption("图标",38));line.Add(icon);}
            if(!hasArrow&&parts[3]!='9')line.Add(order);
            Row(line.ToArray());
            if(canMove){
                var second=new List<Control>{Caption(section+"排列",76),edge};
                if(number||hasIcon)second.Add(order);
                Row(second.ToArray());
            }
            void Save(){
                if(hasArrow)parts[0]=(char)('0'+arrow.SelectedIndex);
                if(hasIcon)parts[1]=(char)('1'+2*icon.SelectedIndex);
                if(canMove)parts[2]=(char)('1'+edge.SelectedIndex);
                if(parts[3]!='9')parts[3]=(char)('1'+order.SelectedIndex);
                edge.Enabled=arrow.SelectedIndex>0;
                s.Routes[key]=new string(parts);
            }
            arrow.SelectedIndexChanged+=(sender,e)=>{
                int a=arrow.SelectedIndex;
                if(a!=0){
                    bool right=a>=2&&a<=4;
                    if(a==1||a==5)right=key[2]=='R'&&s.Kind!=59;
                    edge.SelectedIndex=right?1:0;
                    if(!number)order.SelectedIndex=right?1:0;
                    if(hasIcon)icon.SelectedIndex=a==1?0:a==5?2:right?1:3;
                }
                Save();
            };
            icon.SelectedIndexChanged+=(sender,e)=>Save();
            edge.SelectedIndexChanged+=(sender,e)=>Save();
            order.SelectedIndexChanged+=(sender,e)=>Save();
            Save();
        }
        internal static bool Edit(Sign s,bool insert,Drawing drawing=null)
        {
            using(var f=Editor(s,insert,drawing))return f.Confirm();
        }
        internal static RailDialog Editor(Sign s,bool insert,Drawing drawing=null){
            var f=new RailDialog(s.Title+(s.OldGuide?" · 旧版双编号":""),insert?"指定插入点":"应用修改");
            try{
                var state=f.SelectRow("标识状态",s.Pages,s.State);
                state.Enabled=!s.Ordinary;
                if(s.Routes.Count>0||s.Mask!=0){
                    f.ClientSize=new Size(578,Math.Max(494,Math.Min(760,Screen.PrimaryScreen.WorkingArea.Height-110)));
                    f.Row(Caption("选择方向会联动排列，随后可单独调整。已转曲文字修改后自动重新转曲。",512));
                }
                f.Row(Caption(s.Kind==21&&!s.Previous?"带时钟版式中，屏宽也用于设置无屏组合的时钟区域宽度（毫米）":s.Screen?"宽高对应单块静态牌，屏幕尺寸可单独设置（毫米）":s.Kind==60?"单牌填牌宽，组合填总宽度，两侧各占一半（毫米）":s.Mode=="split"?"填写总宽度，两块牌各占一半（毫米）":"尺寸以毫米计。图文比例 100 表示自动适配，可大于 100。",510));
                var fields=new Dictionary<int,TextBox>();
                foreach(int i in s.Dims)fields.Add(i,new TextBox{Width=112,Text=Sign.F(s.Size[i])});
                f.Row(Caption(Sign.Tags[0]),fields[0],Caption(Sign.Tags[1]),fields[1]);
                if(s.Screen)f.Row(Caption(Sign.Tags[2]),fields[2],Caption(Sign.Tags[3]),fields[3]);
                if(s.Fixed)fields[0].ReadOnly=fields[1].ReadOnly=true;
                var corners=new CornerPanel(s.CornerRadii);
                var inset=new TextBox{Width=112,Text=s.CurrentPlate!=null?Sign.F(s.CurrentPlate.Margin):s.Inset.HasValue?Sign.F(s.Inset.Value):""};
                f.Row(Caption("边距 × a"),inset,Caption("a 为实际图标高。留空沿用原稿。",270));
                f.rows.Controls.Add(corners);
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
                if(s.Ordinary)solo.Enabled=false;
                CheckBox restore=null;
                if(s.Mask!=0&&s.EditableSlots.Any(s.Outlined)){
                    restore=new CheckBox{Text="恢复为可编辑文字，保留文字供继续设计（需要相应字体）",AutoSize=true};
                    f.Row(restore);

                }
                if(!s.Ordinary&&drawing!=null){
                    var save=new Button{Width=150,Height=29,Text="另存为状态…"};
                    f.Row(save,Caption("保存到独立图库，已有图纸保持原版。",324));
                    save.Click+=(sender,e)=>{
                        try{
                            SaveWords();
                            var copy=StudioCopy.Current(drawing,s,false);
                            StudioArtwork.Resize(copy,double.Parse(fields[0].Text,CultureInfo.InvariantCulture),double.Parse(fields[1].Text,CultureInfo.InvariantCulture));
                            if(SavePlateDialog.Save(f,StudioLibrary.Open(),copy,true,s.Standalone?-1:s.Kind,s.Custom?.Id))
                                MessageBox.Show(f,"状态已入库。可从「插入标识」选择新状态，已有图块可在下次编辑时升级。");
                        }catch(System.Exception ex){MessageBox.Show(f,ex.Message);}
                    };
                }
                if(s.StateSizes!=null&&!s.Ordinary&&!s.Fixed&&s.Pages.Length>1){
                    var sync=new Button{Text="同步尺寸…",Width=130,Height=30};
                    f.Row(sync,Caption("各状态独立保存，按需同步一次。",315));
                    sync.Click+=(sender,e)=>{
                        try{
                            ReadPreview();
                            using(var pick=new RailDialog("选择要同步尺寸的状态","同步一次")){
                                pick.Row(Caption(string.Join("   ",s.Dims.Select(i=>Sign.Tags[i]+" "+Sign.F(s.Size[i]))),495));
                                var list=new CheckedListBox{Width=493,Height=212,CheckOnClick=true};
                                var pages=Enumerable.Range(0,s.Pages.Length).Where(i=>i!=s.State).ToArray();
                                foreach(int i in pages)list.Items.Add(s.Pages[i]);
                                pick.rows.Controls.Add(list);
                                if(pick.Confirm())foreach(int i in list.CheckedIndices)s.StateSizes[pages[i]]=(double[])s.Size.Clone();
                            }
                        }catch(System.Exception ex){MessageBox.Show(f,ex.Message);}
                    };
                }
                int fixedRows=f.rows.Controls.Count;
                Action display=()=>{
                    while(f.rows.Controls.Count>fixedRows)f.rows.Controls[fixedRows].Dispose();
                    words.Clear();
                    foreach(string key in s.ForPage(s.State))f.DirectionRows(s,key);
                    if(s.CurrentPlate!=null)foreach(var p in s.CurrentPlate.Parts.Where(q=>q.IsArt)){
                        var angle=new NumericUpDown{Minimum=-3600,Maximum=3600,DecimalPlaces=1,Increment=45,Value=(decimal)s.Angle(p),Width=74};
                        angle.ValueChanged+=(a,b)=>s.Angles[p.Id]=(double)angle.Value;
                        var show=new CheckBox{Text="显示",Checked=s.Visible(p),Visible=p.Type==PartType.Arrow,Width=54};
                        var flipX=StudioWindow.Flag("左右镜像",p.MirrorX);
                        var flipY=StudioWindow.Flag("上下镜像",p.MirrorY);
                        flipX.CheckedChanged+=(a,b)=>p.MirrorX=flipX.Checked;
                        flipY.CheckedChanged+=(a,b)=>p.MirrorY=flipY.Checked;
                        flipX.Enabled=flipY.Enabled=show.Checked;
                        angle.Enabled=p.Rotate&&show.Checked;
                        show.CheckedChanged+=(a,b)=>{
                            if(show.Checked)s.HiddenArrows.Remove(p.Id);else s.HiddenArrows.Add(p.Id);
                            flipX.Enabled=flipY.Enabled=show.Checked;
                            angle.Enabled=p.Rotate&&show.Checked;
                        };
                        var name=Caption(p.Name.Length>0?p.Name:p.Label,125);name.AutoEllipsis=true;
                        f.Row(name,angle,Caption(p.Rotate?"顺时针 °":"锁定",63),flipX,flipY,show);
                    }
                    foreach(var i in s.Indices.Where(i=>s.Page(i)==s.State)){
                        var box=new TextBox{Width=308,Text=s.Text[i],ReadOnly=false,MaxLength=240};
                        words.Add(i,box);f.Row(Caption(s.Map[i][1]),box,Caption(s.Outlined(i)?"已转曲":"",76));
                    }
                };
                void SaveWords(){
                    if(s.Independent(s.State)!=solo.Checked)s.Sync(s.State,solo.Checked);
                    foreach(var item in words)if(!item.Value.ReadOnly&&item.Value.Modified)
                        s.Edit(item.Key,item.Value.Text,false,true);
                }
                Action pageChanged=null;
                void ReadPreview(){
                    foreach(var field in fields)s.Size[field.Key]=double.Parse(field.Value.Text.Trim(),NumberStyles.Float,CultureInfo.InvariantCulture);
                    double? pad=string.IsNullOrWhiteSpace(inset.Text)?(double?)null:double.Parse(inset.Text.Trim(),CultureInfo.InvariantCulture);
                    if(pad.HasValue&&!(pad>=0&&pad<=100))throw new ArgumentException("边距系数应为 0 到 100。");
                    if(s.CurrentPlate==null){
                        if(!s.CornerRadii.SequenceEqual(corners.Values))s.Corners=corners.Values;
                        s.Inset=pad;
                    }else{
                        var plate=s.CurrentPlate;
                        if(!s.CornerRadii.SequenceEqual(corners.Values))plate.Corners=corners.Values;
                        double margin=pad??.15;
                        if(Math.Abs(plate.Margin-margin)>1e-7){
                            if(plate.Sections?.Mode==Arrangement.Manual)throw new ArgumentException("完全手动状态请在自由编辑中调整位置。");
                            plate.Margin=margin;
                            if(plate.Sections!=null){
                                foreach(var area in plate.Sections.Areas){area.Arrange=true;area.Padding=margin;}
                            }
                        }
                    }
                    s.Tint=tint.Checked;s.Wipe=wipe.Checked;SaveWords();s.Validate();
                    if(s.CurrentPlate!=null)StudioLayout.Compute(s,s.CurrentPlate,s.Size[0],s.Size[1]);
                }
                bool loading=false;
                state.SelectedIndexChanged+=(sender,e)=>{
                    if(loading)return;
                    loading=true;
                    try{
                        if(s.StateSizes!=null)ReadPreview();else SaveWords();
                        s.ChangeState(state.SelectedIndex);solo.Checked=s.Independent(s.State);
                        if(s.StateSizes!=null)foreach(int idx in s.Dims)fields[idx].Text=Sign.F(s.Size[idx]);
                        else if(s.Variable)foreach(int idx in s.Dims.Where(i=>i<4))if(!fields[idx].Modified)fields[idx].Text=Sign.F(s.Size[idx]);
                        if(insert&&!s.Variable&&!fields[0].Modified){s.DefaultDimensions();fields[0].Text=Sign.F(s.Size[0]);}
                        corners.LoadRadii(s.CornerRadii);
                        inset.Text=s.CurrentPlate!=null?Sign.F(s.CurrentPlate.Margin):s.Inset.HasValue?Sign.F(s.Inset.Value):"";
                        display();pageChanged?.Invoke();
                    }catch(System.Exception ex){MessageBox.Show(f,ex.Message);state.SelectedIndex=s.State;}
                    finally{loading=false;}
                };
                f.FormClosing+=(sender,e)=>{
                    if(f.DialogResult!=DialogResult.OK)return;
                    try{
                        ReadPreview();
                        if(restore!=null&&restore.Checked)s.Restore();
                    }catch(System.Exception ex){e.Cancel=true;MessageBox.Show(f,ex.Message);}
                };
                display();
                RailPreview.Connect(f,f.rows,s,ReadPreview,action=>pageChanged=action);
                return f;
            }catch{f.Dispose();throw;}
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
            if(!s.Ordinary)Row(group);
            return items;
        }
        internal static bool Curve(Sign s)
        {
            using(var f=new RailDialog(s.Title+"  ·  选中文字转曲","转为填充")){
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
            string title=scope==0?s.Title:scope==1?"框选标识":"全图标识";
            using(var f=new RailDialog("标识字体 · "+title,"应用并重排")){
                f.ClientSize=new Size(578,scope==0?238:307);
                var used=targets.SelectMany(t=>t.Indices.Where(i=>!t.Outlined(i)).Select(i=>Sign.Family(t.Face(i))))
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
