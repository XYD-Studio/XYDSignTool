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
                    var temp=Studio.Clone(library);temp.Revision=library.Revision;temp.Location=library.Location;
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
        readonly ComboBox layers=Choice(104,"不分栏","上下分栏","左右分栏"),row=Choice(92,"上栏","下栏"),align=Choice(94,"左对齐","右对齐");
        readonly ComboBox flow=Choice(206,"横向排版","竖排 · 下方中英文横排","竖排 · 中文左，英文右","竖排 · 英文左，中文右");
        readonly Button firstPaper,secondPaper,moveBand;
        readonly Button pairStart,pairCenter,pairEnd;
        readonly Label secondScale=L("下栏 %",67),ruleWidth=L("线宽 mm",112),ruleLength=L("线长 mm",112);
        readonly double fineScale;
        readonly NumericUpDown gap=N(.15m,0,100,134,3,.01m),spacing=N(.25m,0,100,134,3,.01m),
            margin=N(.15m,0,100,134,3,.01m),between=N(.15m,0,100,134,3,.01m),divider=N(0,0,10000,108,2,.5m),
            length=N(0,0,10000000,108,2,10);
        readonly RatioPanel ratios=new RatioPanel();
        readonly ComboBox groups=Choice(208);
        readonly CheckBox tint=Flag("加底",true),mask=Flag("遮罩",true),center=Flag("整版居中");
        readonly CheckBox mirrorX=Flag("左右镜像"),mirrorY=Flag("上下镜像");
        readonly TextBox text=new TextBox{Width=238,MaxLength=240};
        readonly ComboBox font=Fonts(238);
        readonly MaterialGrid gallery;
        readonly NumericUpDown angle=N(0,-3600,3600,130,1,45),group=N(1,1,9999,130,0);
        readonly List<Part> assets;
        readonly Label focus=L("未选中组件",232);
        readonly int kind;readonly string originalId;
        internal Sign Result;
        internal Plate Draft=>plate;
        internal bool CopyRequested,EditRequested;
        int CurrentRow=>layers.SelectedIndex>0?Math.Max(0,row.SelectedIndex):0;
        Part Current=>parts.SelectedIndex>=0&&parts.SelectedIndex<plate.Parts.Count?plate.Parts[parts.SelectedIndex]:null;
        internal FreeEditor(StudioLibrary lib,Plate initial=null,int source=-1,string sourceId=null,Sign editing=null):base("自由编辑　·　铁路标识"){
            library=lib;kind=source;originalId=sourceId;
            fineScale=editing==null||editing.ConvertForFree?1:editing.Size[4]/100;
            plate=initial??(lib.Preferences==null?new Plate():Studio.Clone(lib.Preferences));
            if(initial==null)plate.Parts.Clear();
            assets=lib.Materials();
            if(editing!=null){tint.Checked=editing.Tint;mask.Checked=editing.Wipe;}
            RefreshLibrary();
            ClientSize=new Size(1392,878);
            gallery=new MaterialGrid(View){Pick=ReplaceMaterial};
            Middle.Controls.Add(gallery);
            Middle.SizeChanged+=(sender,e)=>gallery.Arrange();
            Shown+=(sender,e)=>gallery.Arrange();
            ratios.LoadValues(plate.Spec,false,true);ratios.Changed=UpdateSettings;
            divider.Value=(decimal)plate.Divider;length.Value=(decimal)plate.DividerLength;center.Checked=plate.Center;
            width.Value=(decimal)plate.W;height.Value=(decimal)plate.H;size.Value=(decimal)plate.A;ratio.Value=(decimal)(plate.Ratio*100);
            layers.SelectedIndex=plate.Double?(plate.Columns?2:1):0;flow.SelectedIndex=(int)plate.Flow;gap.Value=(decimal)plate.Gap;
            margin.Value=(decimal)plate.Margin;spacing.Value=(decimal)plate.Space;between.Value=(decimal)plate.RowGap;
            align.SelectedIndex=plate.Right?1:0;
            firstPaper=B("上栏底色",89,()=>PickColor(0));secondPaper=B("下栏底色",89,()=>PickColor(1));
            var swap=B("宽高互换",90,()=>{var w=width.Value;width.Value=height.Value;height.Value=w;View.Fit();});
            Bar.Controls.AddRange(new Control[]{L("宽 mm",56),width,L("高 mm",56),height,swap,L("图标 a",60),size,layers,secondScale,ratio,
                B("等大",56,()=>ratio.Value=100),tint,mask,firstPaper,secondPaper,B("适合",62,View.Fit)});
            Head(LeftPane,"排版方向");LeftPane.Controls.Add(flow);
            Head(LeftPane,"当前组 · 靠边方向");Row(LeftPane,row,align);LeftPane.Controls.Add(center);
            Row(LeftPane,B("＋ 箭头",92,()=>Add(PartType.Arrow)),B("＋ 图标",92,()=>Add(PartType.Icon)));
            Row(LeftPane,B("＋ 中英文",92,()=>Add(PartType.Chinese)),B("＋ 大数字",92,()=>Add(PartType.Number)));
            Row(LeftPane,B("＋ 新指引组",190,()=>AddGroup(),true));LeftPane.Controls.Add(parts);
            Row(LeftPane,B("前移",58,()=>MovePart(-1)),B("后移",58,()=>MovePart(1)),B("删除",58,Remove));
            Row(LeftPane,B("整组前移",92,()=>MoveGroup(-1)),B("整组后移",92,()=>MoveGroup(1)));
            moveBand=B("换层",58,SwitchRow);
            Row(LeftPane,B("复制组",58,CloneGroup),moveBand,B("删除组",58,RemoveGroup));
            Head(LeftPane,"项目素材");
            LeftPane.Controls.Add(groups);
            Row(LeftPane,B("保存本组",97,SaveGroup),B("插入组合",97,InsertGroup));
            Row(LeftPane,B("添加 CDR 图标",204,ImportIcon));
            Row(LeftPane,B("新建项目库",102,()=>ChooseLibrary(true)),B("切换项目库",102,()=>ChooseLibrary(false)));
            Row(LeftPane,B("保存间距、比例和默认字体",210,SavePreferences));
            var copy=B("复制图中标识",134,()=>{CopyRequested=true;DialogResult=DialogResult.Retry;Close();});
            Head(Inspector,"组件属性");Inspector.Controls.Add(focus);
            Inspector.Controls.Add(text);Inspector.Controls.Add(font);
            Row(Inspector,L("旋转 °",87),angle);Row(Inspector,mirrorX,mirrorY);
            Row(Inspector,L("指引组",87),group);
            Head(Inspector,"中英文对齐");
            pairStart=B("左对齐",76,()=>SetPairAlignment(PairAlignment.Start));
            pairCenter=B("居中对齐",82,()=>SetPairAlignment(PairAlignment.Center));
            pairEnd=B("右对齐",76,()=>SetPairAlignment(PairAlignment.End));
            Row(Inspector,pairStart,pairCenter,pairEnd);
            Head(Inspector,"间距与留白 · 图标高度的倍数");Row(Inspector,L("图文间距",87),gap);Row(Inspector,L("组间距",87),spacing);
            Row(Inspector,L("边距 × a",87),margin);Row(Inspector,L("栏距 × a",87),between);
            Row(Inspector,ruleWidth,divider);Row(Inspector,ruleLength,length);
            Inspector.Controls.Add(L("线宽为 0 时隐藏。线长为 0 时通长，指定长度时居中，最大为对应边长。",246));
            Head(Inspector,"图文比例");Inspector.Controls.Add(ratios);
            var tips=L("在预览中点选组件。滚轮缩放，中键平移。改字后按可见轮廓重新排版。",235);tips.Height=64;Inspector.Controls.Add(tips);
            var edit=B("编辑图中标识",142,()=>{EditRequested=true;DialogResult=DialogResult.Retry;Close();});
            edit.Enabled=copy.Enabled=editing==null;
            bool convert=editing?.ConvertForFree==true;
            if(editing!=null)Text+="　·　"+editing.Title+"　/　"+editing.Pages[editing.State];
            void Submit(){
                if(convert&&!Ask(this,"将当前画面转为独立的自由标识并原位更新？原有特殊夹点、其他状态和专用结构将不再保留。"))return;
                Insert();
            }
            Footer.Controls.AddRange(new Control[]{B(editing==null?"插入图纸":convert?"转为自由标识并更新":"原位更新",convert?180:110,Submit,true),edit,B("另存为新标识",128,()=>Save(false)),B("追加为已有状态",146,()=>Save(true)),copy,B("取消",80,Cancel)});
            foreach(var c in new Control[]{width,height,size,ratio,gap,spacing,between,margin,tint,mask,center,divider,length})BindControl(c,UpdateSettings);
            layers.SelectedIndexChanged+=(s,e)=>Orientation();
            flow.SelectedIndexChanged+=(s,e)=>Orientation();
            align.SelectedIndexChanged+=(s,e)=>{
                if(Syncing)return;
                if(Current!=null&&Current.Row==CurrentRow){
                    foreach(var v in plate.Parts.Where(q=>q.Row==CurrentRow&&q.Group==Current.Group))v.Anchor=align.SelectedIndex+1;
                }else if(CurrentRow==0)plate.Right=align.SelectedIndex==1;else plate.LowerRight=align.SelectedIndex==1;
                ShowPairAlignment();UpdateSettings();
            };
            row.SelectedIndexChanged+=(s,e)=>ChangeRow();
            parts.SelectedIndexChanged+=(s,e)=>Inspect();
            View.Pick=sel=>{if(sel.Count>0)parts.SelectedIndex=plate.Parts.IndexOf(sel[0]);};
            foreach(var c in new Control[]{text,font,angle,group,mirrorX,mirrorY})BindControl(c,()=>EditPart(c));
            Orientation();RefreshParts(0);
        }
        void Orientation(){
            if(Syncing)return;
            bool cols=layers.SelectedIndex==2;
            if(cols&&!plate.Double&&!plate.Parts.Any(v=>v.Row==1)&&ratio.Value==80)ratio.Value=100;
            ruleWidth.Text=(cols?"竖线":"横线")+"宽 mm";ruleLength.Text=(cols?"竖线":"横线")+"长 mm";
            plate.Columns=cols;plate.Double=layers.SelectedIndex>0;plate.Flow=(PlateFlow)flow.SelectedIndex;
            string first=cols?"左栏":"上栏",second=cols?"右栏":"下栏";
            firstPaper.Text=plate.Double?first+"底色":"底色";secondPaper.Text=second+"底色";
            secondScale.Text=second+" %";moveBand.Text=cols?"换栏":"换层";
            Syncing=true;
            try{
                int a=align.SelectedIndex,r=CurrentRow;
                align.Items[0]=plate.Vertical?"上对齐":"左对齐";
                align.Items[1]=plate.Vertical?"下对齐":"右对齐";align.SelectedIndex=Math.Max(0,a);
                row.Items[0]=first;row.Items[1]=second;row.SelectedIndex=r;
            }finally{Syncing=false;}
            int index=parts.SelectedIndex;
            if(!plate.Double&&Current?.Row==1)index=plate.Parts.FindIndex(v=>v.Row==0);
            RefreshParts(index);View.Fit();
        }
        void ReplaceMaterial(Part asset){
            var p=Current;
            if(Syncing||p==null||!p.IsArt||asset.Type!=p.Type)return;
            var n=asset.Copy();
            n.Id=p.Id;n.Anchor=p.Anchor;n.Row=p.Row;n.Group=p.Group;n.Zone=p.Zone;
            n.MirrorX=p.MirrorX;n.MirrorY=p.MirrorY;
            if(n.Rotate)n.Angle=p.Angle;
            int index=parts.SelectedIndex;
            plate.Parts[index]=n;
            Syncing=true;
            try{parts.Items[index]=Describe(n);}finally{Syncing=false;}
            Inspect();UpdateSettings();
        }
        void ChangeRow(){
            if(Syncing)return;
            Syncing=true;align.SelectedIndex=(CurrentRow==0?plate.Right:plate.LowerRight)?1:0;
            parts.SelectedIndex=plate.Parts.FindIndex(v=>v.Row==CurrentRow);
            Syncing=false;Inspect();
        }
        void PickColor(int layer){
            if(layer==1&&!plate.Double)layers.SelectedIndex=1;
            using(var c=new ColorDialog{Color=Color.FromArgb(plate.Paper(layer)|unchecked((int)0xff000000)),FullOpen=true})
                if(c.ShowDialog(this)==DialogResult.OK){
                    if(layer==1)plate.LowerColor=c.Color.ToArgb()&0xffffff;else plate.Color=c.Color.ToArgb()&0xffffff;
                    tint.Checked=true;UpdateSettings();
                }
        }
        void UpdateSettings(){
            if(Syncing)return;
            plate.W=(double)width.Value;plate.H=(double)height.Value;plate.A=(double)size.Value;
            plate.Double=layers.SelectedIndex>0;ratio.Enabled=row.Enabled=between.Enabled=plate.Double;
            if(!plate.Double&&row.SelectedIndex==1)row.SelectedIndex=0;
            plate.Center=center.Checked;plate.Ratios=ratios.Value;
            divider.Enabled=plate.Double;plate.Divider=plate.Double?(double)divider.Value:0;
            length.Enabled=plate.Double&&plate.Divider>0;plate.DividerLength=(double)length.Value;
            plate.Ratio=(double)ratio.Value/100;plate.Gap=(double)gap.Value;
            plate.Space=(double)spacing.Value;plate.Margin=(double)margin.Value;plate.RowGap=(double)between.Value;
            View.Tint=tint.Checked;View.Mask=mask.Checked;View.Render(plate,fineScale);
            Notice.Text=View.Error??(!plate.Double&&plate.Parts.Any(p=>p.Row==1)?"第二栏暂时隐藏，切回分栏可继续编辑。":
                "固定外框　·　"+plate.Parts.Count+" 个组件　·　"+(View.LayoutResult==null?"选择左侧内容开始排版":"实际比例 "+View.LayoutResult.Factor.ToString("P1")));
        }
        Part CurrentPair(){
            var part=Current;
            if(part==null||part.Hidden)return null;
            var groupParts=plate.Parts.Where(q=>q.Row==part.Row&&q.Group==part.Group&&!q.Hidden).ToList();
            Part single=null;int count=0;
            for(int i=1;i<groupParts.Count;i++){
                var cn=groupParts[i-1];var en=groupParts[i];
                if(cn.Type!=PartType.Chinese||en.Type!=PartType.English)continue;
                if(part==cn||part==en)return cn;
                single=cn;count++;
            }
            return count==1&&(part.IsArt||part.Type==PartType.Number)?single:null;
        }
        void SetPairAlignment(PairAlignment value){
            var cn=CurrentPair();if(cn==null)return;
            cn.PairAlign=value;
            ShowPairAlignment();UpdateSettings();
        }
        void ShowPairAlignment(){
            var cn=CurrentPair();
            pairStart.Text=plate.VerticalText?"上对齐":"左对齐";
            pairEnd.Text=plate.VerticalText?"下对齐":"右对齐";
            var active=cn==null?PairAlignment.Auto:plate.Alignment(cn,plate.RightOf(cn));
            void Mark(Button b,PairAlignment value){
                b.Enabled=cn!=null;
                b.BackColor=active==value?Blue:Color.FromArgb(240,246,251);
                b.ForeColor=active==value?Color.White:Blue;
            }
            Mark(pairStart,PairAlignment.Start);Mark(pairCenter,PairAlignment.Center);Mark(pairEnd,PairAlignment.End);
        }
        void Inspect(){
            if(Syncing)return;
            Syncing=true;var p=Current;
            text.Visible=font.Visible=p!=null&&p.IsText;
            angle.Enabled=p!=null&&p.IsArt&&p.Rotate;group.Enabled=p!=null;
            mirrorX.Enabled=mirrorY.Enabled=p!=null&&p.IsArt;
            mirrorX.Checked=p?.MirrorX==true;mirrorY.Checked=p?.MirrorY==true;
            text.Text=p?.Value??"";font.Text=p==null?"":p.Font.Length>0?p.Font:p.Type==PartType.Chinese?Sign.DefaultCn:Sign.DefaultEn;
            focus.Text=p==null?"未选择组件":p.Label+(p.IsArt?"  ·  "+p.Name:"")+(p.IsArt&&!p.Rotate?"  ·  禁止旋转":"");
            ShowPairAlignment();
            gallery.Display(p,assets);
            if(p!=null){
                angle.Value=(decimal)p.Angle;group.Value=p.Group+1;
                if(plate.Double)row.SelectedIndex=p.Row;
                align.SelectedIndex=plate.RightOf(p)?1:0;
            }
            View.Selection=p==null?new List<Part>():new List<Part>{p};View.Invalidate();Syncing=false;
        }
        string Describe(Part p)=>(plate.Columns?(p.Row==0?"左":"右"):(p.Row==0?"上":"下"))+" "+(p.Group+1)+"   "+p;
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
            if(control==mirrorX)p.MirrorX=mirrorX.Checked;
            if(control==mirrorY)p.MirrorY=mirrorY.Checked;
            if(control==group){
                p.Group=(int)group.Value-1;
                var target=plate.Parts.FirstOrDefault(q=>q!=p&&q.Row==p.Row&&q.Group==p.Group);
                if(target!=null)p.Anchor=target.Anchor;
                RefreshParts(parts.SelectedIndex);return;
            }
            Syncing=true;parts.Items[parts.SelectedIndex]=Describe(p);Syncing=false;UpdateSettings();
        }
        int NextGroup=>plate.Parts.Select(p=>p.Group).DefaultIfEmpty(-1).Max()+1;
        void Add(PartType type){
            int g=Current?.Row==CurrentRow?Current.Group:plate.Parts.LastOrDefault(v=>v.Row==CurrentRow)?.Group??NextGroup;
            int index=plate.Parts.FindLastIndex(v=>v.Group==g&&v.Row==CurrentRow)+1;
            if(index==0)index=plate.Parts.Count;
            // The new group's default caption is 出站口 / Exit, regardless of catalogue order.
            var p=type==PartType.Arrow?assets.First(a=>a.Type==type).Copy():
                type==PartType.Icon?assets.First(a=>a.Type==type&&a.Name=="出站口").Copy():
                new Part{Type=type,Value=type==PartType.Number?"08":"出站口"};
            p.Anchor=align.SelectedIndex+1;p.Row=CurrentRow;p.Group=g;
            if(p.IsText)p.Font=PreferredFace(type);
            plate.Parts.Insert(index,p);
            if(type==PartType.Chinese)plate.Parts.Insert(index+1,new Part{Type=PartType.English,Value="Exit",Font=PreferredFace(PartType.English),Anchor=p.Anchor,Group=g,Row=CurrentRow});
            RefreshParts(index);
        }
        void AddGroup(){
            int g=NextGroup;var arrow=assets[0].Copy();arrow.Anchor=align.SelectedIndex+1;arrow.Group=g;arrow.Row=CurrentRow;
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
            if(!Ask(this,"删除当前栏第 "+(p.Group+1)+" 组的全部组件？"))return;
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
            var p=Current;if(p==null)return;if(!plate.Double)layers.SelectedIndex=1;int r=p.Row;
            foreach(var q in plate.Parts.Where(x=>x.Row==r&&x.Group==p.Group))q.Row=1-r;
            RefreshParts(parts.SelectedIndex);
        }
        string PreferredFace(PartType type)=>library.Preferences?.Parts.FirstOrDefault(v=>v.Type==type)?.Font??"";
        void RefreshLibrary(){
            Text="自由编辑　·　"+library.Label;
            groups.Items.Clear();groups.Items.AddRange(library.Groups.ToArray());
            if(groups.Items.Count>0)groups.SelectedIndex=groups.Items.Count-1;
        }
        void ChooseLibrary(bool create){
            if(!library.Switch(this,create,true))return;
            assets.Clear();assets.AddRange(library.Materials());RefreshLibrary();
            if(library.Preferences!=null){
                var pref=library.Preferences;
                gap.Value=(decimal)pref.Gap;spacing.Value=(decimal)pref.Space;
                margin.Value=(decimal)pref.Margin;between.Value=(decimal)pref.RowGap;
                ratios.LoadValues(pref.Spec,false,true);
            }
            Inspect();UpdateSettings();
        }
        void ImportIcon(){
            using(var window=new IntakeWindow(library,true)){
                if(window.ShowDialog(this)!=DialogResult.OK)return;
                assets.Clear();assets.AddRange(library.Materials());Inspect();
                Notice.Text="图标已入库。选中牌面图标后，在图标库中点击 "+library.Assets.Last().Name;
            }
        }
        void SavePreferences(){
            var pref=Studio.Clone(plate);pref.Parts=pref.Parts.Where(q=>q.IsText).GroupBy(q=>q.Type)
                .Select(g=>new Part{Type=g.Key,Font=g.First().Font}).ToList();
            pref.Spec.Check();library.Preferences=pref;library.Save();
            Notice.Text="已保存项目默认值。新建版面将沿用当前间距、尺寸和各类首个文字的字体。";
        }
        void SaveGroup(){
            var current=Current;if(current==null)throw new ArgumentException("请先选择组内组件。");
            var p=Studio.Clone(plate);
            p.Parts.RemoveAll(v=>v.Group!=current.Group||v.Row!=current.Row);
            var name=AskName(this,"保存指引组合",p.Parts.FirstOrDefault(q=>q.Type==PartType.Chinese)?.Value??"指引组合");
            if(name==null)return;
            if(library.Groups.Any(g=>g.Name==name))throw new ArgumentException("项目库已有同名组合，请使用其他名称。");
            p.Name=name;p.Id=Studio.Id();p.Validate();
            library.Groups.Add(p);
            try{library.Save();}catch{library.Groups.Remove(p);throw;}
            RefreshLibrary();
        }
        void InsertGroup(){
            if(!(groups.SelectedItem is Plate source))throw new ArgumentException("请先保存组合或切换项目库。");
            int number=NextGroup;
            if(plate.Parts.Count==0){
                gap.Value=(decimal)source.Gap;spacing.Value=(decimal)source.Space;margin.Value=(decimal)source.Margin;
                ratios.LoadValues(source.Spec,false,true);
            }
            foreach(var q in source.Parts){
                var v=q.Copy();v.Group=number;v.Anchor=source.RightOf(q)?2:1;v.Row=CurrentRow;v.Link="";plate.Parts.Add(v);
            }
            RefreshParts(plate.Parts.Count-1);
        }
        Plate Output(){
            var p=Studio.Clone(plate);
            if(!p.Double&&p.Parts.Any(q=>q.Row==1)){
                if(!Ask(this,"当前未分栏。仅输出第一栏，确认继续？"))throw new ArgumentException("切换为分栏即可显示第二栏。");
                p.Parts.RemoveAll(q=>q.Row==1);
            }
            if(p.Double&&(!p.Parts.Any(q=>q.Row==0)||!p.Parts.Any(q=>q.Row==1)))throw new ArgumentException("两栏都需要添加指引内容。");
            p.Validate();if(View.Error!=null)throw new ArgumentException(View.Error);
            return p;
        }
        void Insert(){Result=new Sign(new RailTemplate{Plates={Output()}}){Tint=tint.Checked,Wipe=mask.Checked};Finish();}
        void Save(bool append){
            if(SavePlateDialog.Save(this,library,Output(),append,kind,originalId)){Notice.Text="已保存到独立图库。可继续编辑或插入当前图纸。";}
        }
    }
}
