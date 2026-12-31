using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace XYDSignTool.Rail
{
    internal sealed class SavePlateDialog:Form
    {
        internal static bool Save(IWin32Window owner,StudioLibrary library,Plate input,bool append,int kind=-1,string id=null){
            using(var f=new SavePlateDialog()){
                f.Text=append?"追加标识状态":"另存为新标识";f.Font=new Font("Microsoft YaHei UI",9);
                f.FormBorderStyle=FormBorderStyle.FixedDialog;f.StartPosition=FormStartPosition.CenterParent;f.MaximizeBox=f.MinimizeBox=false;
                f.ClientSize=new Size(448,284);f.Padding=new Padding(12);f.AutoScaleMode=AutoScaleMode.Dpi;
                var pane=StudioWindow.Stack();pane.Dock=DockStyle.Fill;f.Controls.Add(pane);
                var name=new TextBox{Width=298,Text="自由指引"};
                var targets=StudioWindow.Choice(298,Sign.Names);
                var custom=library.Templates.Where(t=>t.Base<0).ToList();
                targets.Items.AddRange(custom.ToArray());
                targets.SelectedIndex=id!=null&&custom.Any(t=>t.Id==id)?Sign.Names.Length+custom.FindIndex(t=>t.Id==id):kind>=0?kind:19;
                var title=new TextBox{Width=298,Text=append?"新状态":input.Name};
                var category=StudioWindow.Choice(298,"发光标识","不发光标识");
                var linked=StudioWindow.Flag("共享对应文字（按下方字段核对）");
                var match=new CheckedListBox{Width=406,Height=86,HorizontalScrollbar=true,CheckOnClick=true,Enabled=false};
                var selectors=new Dictionary<Part,string>();
                var fields= new List<Part>();
                linked.CheckedChanged+=(s,e)=>match.Enabled=linked.Checked;
                var plate=Studio.Clone(input);plate.Id=Studio.Id();plate.Source="";
                foreach(var p in plate.Parts){p.Id=Studio.Id();p.Link="";}
                void Match(){
                    selectors.Clear();match.Items.Clear();fields.Clear();
                    var template=targets.SelectedItem as RailTemplate??library.Templates.FirstOrDefault(x=>x.Base==targets.SelectedIndex);
                    var source=template!=null?new Sign(template):new Sign(targets.SelectedIndex);
                    var seen=new HashSet<string>();
                    foreach(var p in plate.Parts.Where(x=>x.IsText)){
                        fields.Add(p);
                        var candidates=source.Indices.Where(i=>source.Text[i]==p.Value&&source.Map[i][2].EndsWith(p.Type==PartType.Chinese?"0":"1"))
                            .GroupBy(i=>source.Map[i][2]).Select(g=>g.First()).ToList();
                        if(candidates.Count!=1||plate.Parts.Count(x=>x.IsText&&x.Value==p.Value&&x.Type==p.Type)>1||!seen.Add(source.Map[candidates[0]][2])){match.Items.Add(p.Value+"    ·    独立");continue;}
                        int pos=candidates[0];var role=source.Map[pos][2];selectors[p]=role.Substring(0,role.Length-1);
                        match.Items.Add(p.Value+"    →    "+source.Pages[source.Page(pos)]+" / "+source.Map[pos][1],true);
                    }
                    linked.Enabled=selectors.Count>0;
                    if(!linked.Enabled)linked.Checked=false;
                }
                StudioWindow.Row(pane,StudioWindow.L("图块名称",92),append?(Control)targets:name);
                StudioWindow.Row(pane,StudioWindow.L("状态名称",92),title);
                if(append){pane.Controls.Add(linked);pane.Controls.Add(match);targets.SelectedIndexChanged+=(s,e)=>Match();Match();}
                else{StudioWindow.Row(pane,StudioWindow.L("标识分类",92),category);f.ClientSize=new Size(448,196);}
                void Commit(){
                    int k=append&&targets.SelectedIndex<Sign.Names.Length?targets.SelectedIndex:-1;
                    string label=append?targets.Text:name.Text.Trim();
                    if(!append&&library.Templates.Any(t=>string.Equals(t.Name,label,StringComparison.OrdinalIgnoreCase)))
                        throw new ArgumentException("已存在同名标识，请改名或选择追加状态。");
                    var temp=Studio.Clone(library);temp.Revision=library.Revision;
                    var target=temp.Target(label,k,category.SelectedIndex==1);
                    plate.Name=title.Text.Trim();
                    foreach(var p in fields)p.Link=linked.Checked&&match.GetItemChecked(fields.IndexOf(p))&&selectors.TryGetValue(p,out var role)?role:"";
                    plate.Independent=append&&fields.All(p=>p.Link.Length==0);
                    target.Plates.Add(plate);target.Version++;target.Validate();
                    var model=new Sign(target);StudioLayout.Compute(model,plate,plate.W,plate.H);
                    temp.Save();library.Templates=temp.Templates;library.Revision=temp.Revision;
                    f.DialogResult=DialogResult.OK;
                }
                StudioWindow.Row(pane,StudioWindow.B(append?"追加状态":"保存标识",140,Commit,true),
                    StudioWindow.B("取消",88,()=>f.DialogResult=DialogResult.Cancel));
                return f.ShowDialog(owner)==DialogResult.OK;
            }
        }
    }

    internal sealed class FreeEditor:StudioWindow
    {
        readonly StudioLibrary library;
        readonly Plate plate;
        readonly ListBox parts=new ListBox{Width=193,Height=160,IntegralHeight=false,HorizontalScrollbar=true};
        readonly NumericUpDown width=N(3000,20,10000000),height=N(800,20,10000000),size=N(500,1),ratio=N(80,1,1000,65);
        readonly ComboBox layers=Choice(88,"单层","双层"),row=Choice(92,"上层","下层"),align=Choice(94,"左对齐","右对齐");
        readonly ComboBox gap=Choice(134,"0.15a","0.2a");
        readonly NumericUpDown spacing=N(.25m,.2m,.3m,134,2,.01m),margin=N(.15m,0,5,134,2,.05m),between=N(.15m,0,5,134,2,.05m);
        readonly CheckBox tint=Flag("加底",true),mask=Flag("遮罩",true);
        readonly TextBox text=new TextBox{Width=238,MaxLength=240};
        readonly ComboBox font=Fonts(238),material=Choice(238);
        readonly NumericUpDown angle=N(0,-3600,3600,130,1,45),group=N(1,1,9999,130,0);
        readonly List<Part> assets;
        readonly Label focus=L("未选中组件",232);
        readonly int kind;readonly string originalId;
        internal Sign Result;
        internal Plate Draft=>plate;
        internal bool CopyRequested;
        int CurrentRow=>layers.SelectedIndex==1?row.SelectedIndex:0;
        Part Current=>parts.SelectedIndex>=0&&parts.SelectedIndex<plate.Parts.Count?plate.Parts[parts.SelectedIndex]:null;
        internal FreeEditor(StudioLibrary lib,Plate initial=null,int source=-1,string sourceId=null):base("自由编辑　·　铁路标识"){
            library=lib;kind=source;originalId=sourceId;
            plate=initial??new Plate();assets=StudioArtwork.Defaults().Concat(lib.Assets).ToList();
            width.Value=(decimal)plate.W;height.Value=(decimal)plate.H;size.Value=(decimal)plate.A;ratio.Value=(decimal)(plate.Ratio*100);
            layers.SelectedIndex=plate.Double?1:0;gap.SelectedIndex=plate.Gap>.175?1:0;
            margin.Value=(decimal)plate.Margin;spacing.Value=(decimal)plate.Space;between.Value=(decimal)plate.RowGap;
            align.SelectedIndex=plate.Right?1:0;
            Bar.Controls.AddRange(new Control[]{L("宽 mm",45),width,L("高 mm",45),height,L("图标 a",45),size,layers,L("下层 %",53),ratio,
                B("等大",56,()=>ratio.Value=100),tint,mask,B("底色",62,PickColor),B("适合",62,View.Fit)});
            Head(LeftPane,"指引内容");Row(LeftPane,row,align);
            Row(LeftPane,B("＋ 箭头",92,()=>Add(PartType.Arrow)),B("＋ 图标",92,()=>Add(PartType.Icon)));
            Row(LeftPane,B("＋ 中英文",92,()=>Add(PartType.Chinese)),B("＋ 大数字",92,()=>Add(PartType.Number)));
            Row(LeftPane,B("＋ 新指引组",190,()=>AddGroup(),true));LeftPane.Controls.Add(parts);
            Row(LeftPane,B("前移",58,()=>MovePart(-1)),B("后移",58,()=>MovePart(1)),B("删除",58,Remove));
            Row(LeftPane,B("整组前移",92,()=>MoveGroup(-1)),B("整组后移",92,()=>MoveGroup(1)));
            Row(LeftPane,B("复制组",58,CloneGroup),B("换层",58,SwitchRow),B("删除组",58,RemoveGroup));
            var copy=B("复制图中标识",134,()=>{CopyRequested=true;DialogResult=DialogResult.Retry;Close();});
            Head(Inspector,"组件属性");Inspector.Controls.Add(focus);
            Inspector.Controls.Add(text);Inspector.Controls.Add(font);Inspector.Controls.Add(material);
            Row(Inspector,L("旋转 °",87),angle);Row(Inspector,L("指引组",87),group);
            Head(Inspector,"间距与留白");Row(Inspector,L("图文间距",87),gap);Row(Inspector,L("组间距",87),spacing);
            Row(Inspector,L("边距 × a",87),margin);Row(Inspector,L("层距 × a",87),between);
            Inspector.Controls.Add(L("大数字 0.9a    ·    中英文 0.8a",244));
            var tips=L("在预览中点选组件。滚轮缩放，中键平移。改字后按可见轮廓重新排版。",235);tips.Height=64;Inspector.Controls.Add(tips);
            Footer.Controls.AddRange(new Control[]{B("插入图纸",110,Insert,true),B("另存为新标识",128,()=>Save(false)),B("追加为已有状态",146,()=>Save(true)),copy,B("取消",80,Cancel)});
            foreach(var c in new Control[]{width,height,size,ratio,layers,align,gap,spacing,between,margin,tint,mask})BindControl(c,UpdateSettings);
            row.SelectedIndexChanged+=(s,e)=>ChangeRow();
            parts.SelectedIndexChanged+=(s,e)=>Inspect();
            View.Pick=sel=>{if(sel.Count>0)parts.SelectedIndex=plate.Parts.IndexOf(sel[0]);};
            foreach(var c in new Control[]{text,font,angle,group,material})BindControl(c,()=>EditPart(c));
            RefreshParts(0);UpdateSettings();
        }
        void ChangeRow(){
            if(Syncing)return;Syncing=true;align.SelectedIndex=(CurrentRow==0?plate.Right:plate.LowerRight)?1:0;Syncing=false;
        }
        void PickColor(){
            using(var c=new ColorDialog{Color=Color.FromArgb(plate.Color|unchecked((int)0xff000000))})
                if(c.ShowDialog(this)==DialogResult.OK){plate.Color=c.Color.ToArgb()&0xffffff;UpdateSettings();}
        }
        void UpdateSettings(){
            if(Syncing)return;
            plate.W=(double)width.Value;plate.H=(double)height.Value;plate.A=(double)size.Value;
            plate.Double=layers.SelectedIndex==1;ratio.Enabled=row.Enabled=between.Enabled=plate.Double;
            if(!plate.Double&&row.SelectedIndex==1)row.SelectedIndex=0;
            if(CurrentRow==0)plate.Right=align.SelectedIndex==1;else plate.LowerRight=align.SelectedIndex==1;
            plate.Ratio=(double)ratio.Value/100;plate.Gap=gap.SelectedIndex==0?.15:.2;
            plate.Space=(double)spacing.Value;plate.Margin=(double)margin.Value;plate.RowGap=(double)between.Value;
            View.Tint=tint.Checked;View.Mask=mask.Checked;View.Render(plate);
            Notice.Text=View.Error??(!plate.Double&&plate.Parts.Any(p=>p.Row==1)?"下层内容暂时隐藏，切回双层可继续编辑。":
                "固定外框　·　"+plate.Parts.Count+" 个组件　·　"+(View.LayoutResult==null?"选择左侧内容开始排版":"实际比例 "+View.LayoutResult.Factor.ToString("P1")));
        }
        void Inspect(){
            if(Syncing)return;
            Syncing=true;var p=Current;
            text.Enabled=font.Enabled=p!=null&&p.IsText;material.Enabled=p!=null&&p.IsArt;
            angle.Enabled=p!=null&&p.IsArt&&p.Rotate;group.Enabled=p!=null;
            text.Text=p?.Value??"";font.Text=p==null?"":p.Font.Length>0?p.Font:p.Type==PartType.Chinese?Sign.DefaultCn:Sign.DefaultEn;
            focus.Text=p==null?"未选择组件":p.Label+(p.IsArt&&!p.Rotate?"  ·  禁止旋转":"");
            material.Items.Clear();material.DisplayMember="";
            if(p!=null){
                if(p.IsArt){
                    material.Items.AddRange(assets.Where(a=>a.Type==p.Type).ToArray());
                    material.SelectedIndex=material.Items.Cast<Part>().ToList().FindIndex(a=>a.Name==p.Name);
                }
                angle.Value=(decimal)p.Angle;group.Value=p.Group+1;
                if(plate.Double)row.SelectedIndex=p.Row;
                align.SelectedIndex=(CurrentRow==0?plate.Right:plate.LowerRight)?1:0;
            }
            View.Selection=p==null?new List<Part>():new List<Part>{p};View.Invalidate();Syncing=false;
        }
        string Describe(Part p)=>(p.Row==0?"上":"下")+" "+(p.Group+1)+"   "+p;
        void RefreshParts(int index){
            Syncing=true;parts.BeginUpdate();parts.Items.Clear();
            foreach(var p in plate.Parts)parts.Items.Add(Describe(p));
            parts.SelectedIndex=Math.Min(index,parts.Items.Count-1);parts.EndUpdate();Syncing=false;
            Inspect();UpdateSettings();
        }
        void EditPart(Control control){
            var p=Current;if(Syncing||p==null)return;
            if(control==text)p.Value=text.Text;
            if(control==font)p.Font=font.Text.Trim();
            if(control==angle)p.Angle=(double)angle.Value;
            if(control==group)p.Group=(int)group.Value-1;
            if(control==material&&material.SelectedItem is Part asset){
                var n=asset.Copy();n.Row=p.Row;n.Group=p.Group;plate.Parts[parts.SelectedIndex]=n;
                RefreshParts(parts.SelectedIndex);return;
            }
            Syncing=true;parts.Items[parts.SelectedIndex]=Describe(p);Syncing=false;UpdateSettings();
        }
        int NextGroup=>plate.Parts.Select(p=>p.Group).DefaultIfEmpty(-1).Max()+1;
        void Add(PartType type){
            int g=Current?.Row==CurrentRow?Current.Group:plate.Parts.LastOrDefault(v=>v.Row==CurrentRow)?.Group??NextGroup;
            int index=plate.Parts.FindLastIndex(v=>v.Group==g&&v.Row==CurrentRow)+1;
            if(index==0)index=plate.Parts.Count;
            var p=type==PartType.Arrow||type==PartType.Icon?assets.First(a=>a.Type==type).Copy():new Part{Type=type,Value=type==PartType.Number?"08":"出站口"};
            p.Row=CurrentRow;p.Group=g;plate.Parts.Insert(index,p);
            if(type==PartType.Chinese)plate.Parts.Insert(index+1,new Part{Type=PartType.English,Value="Exit",Group=g,Row=CurrentRow});
            RefreshParts(index);
        }
        void AddGroup(){
            int g=NextGroup;var arrow=assets[0].Copy();arrow.Group=g;arrow.Row=CurrentRow;
            plate.Parts.Add(arrow);RefreshParts(plate.Parts.Count-1);Add(PartType.Icon);Add(PartType.Chinese);
        }
        void MovePart(int delta){
            int i=parts.SelectedIndex;if(i<0||i+delta<0||i+delta>=plate.Parts.Count)return;
            var p=Current;plate.Parts.RemoveAt(i);plate.Parts.Insert(i+delta,p);RefreshParts(i+delta);
        }
        void Remove(){int i=parts.SelectedIndex;if(i<0)return;plate.Parts.RemoveAt(i);RefreshParts(i);}
        void MoveGroup(int delta){
            var p=Current;if(p==null)return;
            var groups=plate.Parts.Where(x=>x.Row==p.Row).Select(x=>x.Group).Distinct().ToList();
            int pos=groups.IndexOf(p.Group);
            if(pos+delta<0||pos+delta>=groups.Count)return;
            groups.RemoveAt(pos);groups.Insert(pos+delta,p.Group);
            var reordered=plate.Parts.Where(x=>x.Row==p.Row).OrderBy(x=>groups.IndexOf(x.Group)).ToArray();
            int j=0;
            for(int i=0;i<plate.Parts.Count;i++)if(plate.Parts[i].Row==p.Row)plate.Parts[i]=reordered[j++];
            RefreshParts(plate.Parts.IndexOf(p));
        }
        void RemoveGroup(){
            var p=Current;if(p==null)return;int i=parts.SelectedIndex;
            if(!Ask(this,"删除当前层第 "+(p.Group+1)+" 组的全部组件？"))return;
            plate.Parts.RemoveAll(x=>x.Row==p.Row&&x.Group==p.Group);RefreshParts(i);
        }
        void CloneGroup(){
            var p=Current;if(p==null)return;int g=NextGroup;
            foreach(var src in plate.Parts.Where(x=>x.Row==p.Row&&x.Group==p.Group).ToList()){
                var item=src.Copy();item.Group=g;item.Link="";plate.Parts.Add(item);
            }
            RefreshParts(plate.Parts.Count-1);
        }
        void SwitchRow(){
            var p=Current;if(p==null)return;layers.SelectedIndex=1;int r=p.Row;
            foreach(var q in plate.Parts.Where(x=>x.Row==r&&x.Group==p.Group))q.Row=1-r;
            RefreshParts(parts.SelectedIndex);
        }
        Plate Output(){
            var p=Studio.Clone(plate);
            if(!p.Double&&p.Parts.Any(q=>q.Row==1)){
                if(!Ask(this,"当前为单层。仅输出上层，确认继续？"))throw new ArgumentException("切换为双层即可显示下层。");
                p.Parts.RemoveAll(q=>q.Row==1);
            }
            if(p.Double&&(!p.Parts.Any(q=>q.Row==0)||!p.Parts.Any(q=>q.Row==1)))throw new ArgumentException("双层标识需在上下两层分别添加指引内容。");
            p.Validate();if(View.Error!=null)throw new ArgumentException(View.Error);
            return p;
        }
        void Insert(){Result=new Sign(new RailTemplate{Plates={Output()}}){Tint=tint.Checked,Wipe=mask.Checked};Finish();}
        void Save(bool append){
            if(SavePlateDialog.Save(this,library,Output(),append,kind,originalId)){Notice.Text="已保存到独立图库。可继续编辑或插入当前图纸。";}
        }
    }
}
