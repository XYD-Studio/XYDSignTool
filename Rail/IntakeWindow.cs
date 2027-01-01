using System;
using System.IO;
using System.Linq;
using System.Drawing;
using System.Threading;
using System.Collections.Generic;
using System.Windows.Forms;
using XYDSignTool.CdrImport;

namespace XYDSignTool.Rail
{
    internal sealed class IntakeWindow:StudioWindow
    {
        readonly StudioLibrary library;
        readonly bool project;
        readonly Preview sheet=new Preview{Dock=DockStyle.Fill};
        readonly CheckedListBox queue=new CheckedListBox{CheckOnClick=false,HorizontalScrollbar=true,IntegralHeight=false,Width=194,Height=253};
        readonly ListBox shapes=new ListBox{SelectionMode=SelectionMode.MultiExtended,IntegralHeight=false,Width=238,Height=86};
        readonly ComboBox target=Choice(166),pages=Choice(118),type=Choice(99,"箭头","图标","中文","英文","大数字","固定图形","底色"),
            layer=Choice(74,"上层","下层"),zone=Choice(90,"整牌","左区","右区","分区 3","分区 4","分区 5","分区 6"),face=Fonts(149);
        readonly TextBox title=new TextBox{Width=166},value=new TextBox{Width=238,MaxLength=240};
        readonly CheckBox rotate=Flag("可旋转"),asset=Flag("加入素材库",true),locked=Flag("锁定"),unlit=Flag("不发光"),
            ink=Flag("原轮廓"),tint=Flag("加底",true),mask=Flag("遮罩",true),solo=Flag("文字独立",true);
        readonly NumericUpDown multiplier=N(1,.001m,10000,106,3),width=N(3000,.001m,10000000,109,2),height=N(800,.001m,10000000,109,2);
        readonly Label hint=L("选择组件后指定用途",238);
        readonly CancellationTokenSource stop=new CancellationTokenSource();
        StudioBatch batch;
        IntakeItem item;
        readonly PlateView oldView=new PlateView{Dock=DockStyle.Top,Height=190,Visible=false};
        bool loading;
        RailTemplate updating;
        Plate prior;
        readonly Button read,update;
        double appliedScale=1;
        internal IntakeWindow(StudioLibrary lib,bool projectIcons=false):base("制作图库　·　铁路标识"){
            library=lib;project=projectIcons;Text="制作图库　·　"+lib.Label;
            read=B("打开 CDR",96,()=>OpenSource(null),true);
            update=B("更新图稿",95,ChooseUpdate);
            Bar.Controls.AddRange(new Control[]{read,update,pages,L("倍率",56),multiplier,B("应用",55,Rescale),B("整页",62,ShowSheet),B("适合",62,()=>{if(sheet.Visible)sheet.Fit();else View.Fit();}),ink,tint,mask});
            Middle.Controls.Add(sheet);Middle.Controls.Add(oldView);
            LeftPane.Width=256;Inspector.Width=322;queue.Width=222;shapes.Width=268;
            Head(LeftPane,"本页图稿　·　勾选入库");
            LeftPane.Controls.Add(queue);
            Row(LeftPane,B("全选",92,()=>CheckAll(true)),B("清空勾选",92,()=>CheckAll(false)));
            Row(LeftPane,B("框选新图稿",92,()=>FromSelection(false)),B("修正范围",92,()=>FromSelection(true)));
            Row(LeftPane,B("查看当前图稿",190,()=>SelectItem(queue.SelectedIndex)));
            var tip=L("在整页上向右框选完整包含的图形。滚轮缩放，中键平移。进入单幅后可框选多个路径并合成组件。",192);
            tip.Height=76;LeftPane.Controls.Add(tip);

            target.DropDownStyle=ComboBoxStyle.DropDown;target.DropDownWidth=340;
            target.Items.AddRange(Sign.Names);target.Items.AddRange(lib.Templates.Where(t=>t.Base<0).Select(t=>t.Name).ToArray());
            target.AutoCompleteMode=AutoCompleteMode.SuggestAppend;target.AutoCompleteSource=AutoCompleteSource.ListItems;
            Row(Inspector,L("图块名",82),target);Row(Inspector,L("状态名",82),title);
            Row(Inspector,unlit,solo);
            width.AccessibleName="标识宽度（毫米）";height.AccessibleName="标识高度（毫米）";
            Row(Inspector,width,height);
            Row(Inspector,B("应用宽高（mm）",148,ResizePlate),B("换底色",80,PickColor));
            Inspector.Controls.Add(shapes);Inspector.Controls.Add(hint);
            Row(Inspector,type,zone,layer);Row(Inspector,rotate,locked,asset);
            Inspector.Controls.Add(value);Row(Inspector,L("字体",65),face);
            Row(Inspector,B("应用标注",108,ApplyPart,true),B("移除所选",108,RemoveParts));
            if(!project)Footer.Controls.AddRange(new Control[]{
                B("新建图库",95,()=>ChooseLibrary(true)),B("选择图库",95,()=>ChooseLibrary(false)),
                B("核对并批量入库",145,Commit,true),B("合并图库",100,MergeLibrary),B("查看图库目录",126,ShowFolder)});
            Footer.Controls.AddRange(new Control[]{B("仅存图标",108,SaveIcon,project),B("关闭",85,Cancel)});
            if(project){
                update.Visible=false;
                Shown+=(s,e)=>OpenSource(null);
            }
            Notice.Text="打开 CDR 或选择更新图稿。图块名可输入新名称，也可选择已有标识追加状态。";
            queue.ItemCheck+=(s,e)=>{if(!Syncing&&batch!=null)batch.Items[e.Index].Include=e.NewValue==CheckState.Checked;};
            queue.SelectedIndexChanged+=(s,e)=>{if(!Syncing)SelectItem(queue.SelectedIndex);};
            shapes.SelectedIndexChanged+=(s,e)=>{if(!Syncing)Inspect();};
            foreach(var ctl in new Control[]{target,title,unlit,solo})BindControl(ctl,UpdateItem);
            foreach(var ctl in new Control[]{ink,tint,mask})BindControl(ctl,PreviewOptions);
            pages.SelectedIndexChanged+=(s,e)=>{
                if(!Syncing&&batch!=null&&pages.SelectedIndex>=0&&pages.SelectedIndex!=batch.Page.Page-1){
                    if(Discard())Read(batch.Source,pages.SelectedIndex+1);
                    else{Syncing=true;pages.SelectedIndex=batch.Page.Page-1;Syncing=false;}
                }
            };
            View.Pick=sel=>{
                Syncing=true;shapes.ClearSelected();
                foreach(var p in sel)shapes.SetSelected(item.Plate.Parts.IndexOf(p),true);
                Syncing=false;Inspect();
            };
            sheet.Changed=()=>Notice.Text="已选 "+sheet.Selected.Count+" 个对象。点击「框选新图稿」或「修正范围」。";
            type.SelectedIndexChanged+=(s,e)=>{
                if(Syncing)return;
                rotate.Checked=type.SelectedIndex==0;asset.Checked=type.SelectedIndex<=1;
                if(type.SelectedIndex>=2&&type.SelectedIndex<=4&&string.IsNullOrEmpty(face.Text))
                    face.Text=type.SelectedIndex==2?Sign.DefaultCn:Sign.DefaultEn;
            };
            FormClosed+=(s,e)=>stop.Cancel();
        }
        void ChooseLibrary(bool create){
            if(loading)return;
            if(prior!=null)throw new ArgumentException("更新图稿时不能切换图库。请先结束更新。");
            if(!library.Switch(this,create))return;
            Syncing=true;
            string name=target.Text;target.Items.Clear();target.Items.AddRange(Sign.Names);
            target.Items.AddRange(library.Templates.Where(t=>t.Base<0).Select(t=>t.Name).ToArray());
            target.Text=name;Syncing=false;
            Text="制作图库　·　"+library.Label;
            Notice.Text="当前保存位置  "+library.Location;
        }
        void SaveIcon(){
            if(batch==null||loading)throw new ArgumentException("请先打开图标 CDR。");
            IEnumerable<Part> parts;
            if(sheet.Visible){
                var selected=sheet.Selected.Count>0?sheet.Selected.ToList():batch.Page.Items.ToList();
                parts=StudioArtwork.Convert(selected,batch.Source,batch.Page.Page,appliedScale).Parts;
            }else{
                var selected=shapes.SelectedItems.Cast<Part>().ToList();
                parts=selected.Count>0?selected:item.Plate.Parts.Where(p=>p.Type!=PartType.Background||p.Art.Any(a=>a.Paths.Count>1));
            }
            string name=StudioWindow.AskName(this,"图标名称 · "+library.Label,Path.GetFileNameWithoutExtension(batch.Source));
            if(name==null)return;
            var icon=StudioLibrary.Outline(parts,name);
            library.AddIcon(icon);
            Notice.Text="已保存矢量图标「"+name+"」到 "+library.Label+"。可在自由编辑中选用。";
            if(project)Finish();
        }
        void MergeLibrary(){
            if(loading||!Discard())return;
            using(var picker=new OpenFileDialog{Title="选择铁路图库",Filter="铁路标识图库|*.xydrail",RestoreDirectory=true}){
                if(picker.ShowDialog(this)!=DialogResult.OK)return;
                var next=library.Merge(StudioLibrary.Open(picker.FileName),out var report);
                if(!Ask(this,report+"\n保留本机同名条目，确认合并并关闭窗口？"))return;
                next.Save();Finish();
            }
        }
        void ShowFolder(){
            string dir=Path.GetDirectoryName(library.Location??StudioLibrary.FileName);Directory.CreateDirectory(dir);
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(dir){UseShellExecute=true});
        }
        bool Discard()=>batch==null||!batch.Items.Any(v=>v.Include)||Ask(this,"切换图稿会清空当前未入库的标注，是否继续？");
        void ChooseUpdate(){
            var list=library.Templates.SelectMany(t=>t.Plates.Where(p=>p.Source!="").Select(p=>new{t,p})).ToArray();
            if(list.Length==0)throw new ArgumentException("还没有从 CDR 保存的状态。请先选择「打开 CDR」。");
            int i=RailDialog.Choose("选择要更新的状态",list.Select(v=>v.t.Name+" / "+v.p.Name).ToArray());
            if(i>=0)OpenSource(list[i].p,list[i].t);
        }
        void OpenSource(Plate source,RailTemplate template=null){
            if(!Discard())return;
            string path=source?.Source;
            bool choose=!File.Exists(path);
            if(!choose){
                var answer=MessageBox.Show(this,"继续使用已记录的原稿？\n"+path+"\n选「否」可指定另一份 CDR。","更新图稿",MessageBoxButtons.YesNoCancel);
                if(answer==DialogResult.Cancel)return;
                choose=answer==DialogResult.No;
            }
            if(choose)using(var picker=new OpenFileDialog{Title=source==null?"选择 CDR 图稿":"选择新版图稿",Filter="CorelDRAW 文件|*.cdr",RestoreDirectory=true}){
                if(picker.ShowDialog(this)!=DialogResult.OK)return;path=picker.FileName;
            }
            prior=source;updating=template;
            Read(path,source?.Page??1);
        }
        void Read(string path,int page){
            if(loading)return;
            loading=true;LeftPane.Enabled=Inspector.Enabled=pages.Enabled=read.Enabled=update.Enabled=false;
            double scale=(double)multiplier.Value;
            void Post(Action a){if(!IsDisposed&&IsHandleCreated)try{BeginInvoke(a);}catch(InvalidOperationException){}}
            var worker=new Thread(()=>{
                try{
                    var art=new CorelReader(stop.Token,m=>Post(()=>Notice.Text=m)).Read(path,page);
                    var rows=new StudioBatch(art,path,scale);
                    Post(()=>Display(rows));
                }catch(OperationCanceledException){}
                catch(Exception ex){Post(()=>{prior=null;updating=null;Notice.Text="读取失败。"+ex.Message;});}
                finally{Post(()=>{loading=false;LeftPane.Enabled=Inspector.Enabled=pages.Enabled=read.Enabled=update.Enabled=true;});}
            }){IsBackground=true,Name="XYD 铁路图库"};
            worker.SetApartmentState(ApartmentState.STA);worker.Start();
        }
        internal void Display(StudioBatch rows){
            batch=rows;item=null;Syncing=true;appliedScale=(double)multiplier.Value;
            Text="制作图库　·　"+library.Label+"　/　"+Path.GetFileName(rows.Source);
            pages.Items.Clear();for(int n=1;n<=rows.Page.Count;n++)pages.Items.Add("第 "+n+" 页");
            pages.SelectedIndex=rows.Page.Page-1;
            queue.Items.Clear();shapes.Items.Clear();foreach(var it in rows.Items)queue.Items.Add(it,it.Include);
            target.Text=title.Text="";sheet.ShowPage(rows.Page);Syncing=false;
            ShowSheet();Notice.Text=rows.Items.Count+" 幅候选图稿　·　"+rows.Page.Items.Count+" 个对象　"+rows.Page.Report+
                (prior==null?"　选择左侧图稿开始标注。":"　指定更新目标后，请点选对应图稿核对。");
        }
        void Rescale(){
            if(batch==null||loading)return;
            double factor=(double)multiplier.Value/appliedScale;
            if(Math.Abs(factor-1)<1e-12)return;
            if(!Ask(this,"按 "+multiplier.Value+" 倍调整本页全部候选图稿？"))return;
            foreach(var it in batch.Items)StudioArtwork.Resize(it.Plate,it.Plate.W*factor,it.Plate.H*factor);
            appliedScale=(double)multiplier.Value;
            if(item!=null)SelectItem(queue.SelectedIndex);
        }
        void ShowSheet(){
            if(batch==null)return;oldView.Visible=false;sheet.Visible=true;View.Visible=false;
            sheet.Fit();Notice.Text=project?"框选图标后点击「仅存图标」，不框选则保存整页图形。":"向右框选需要的整块标识，然后点「框选新图稿」。";
        }
        void FromSelection(bool replace){
            if(batch==null)return;
            if(!sheet.Visible){ShowSheet();return;}
            if(sheet.Selected.Count==0)throw new ArgumentException("请先在整页中框选图稿。");
            if(replace&&item!=null){
                if(!Ask(this,"用框选内容重新识别当前图稿？此图的原标注将被替换。"))return;
                item.Plate=StudioArtwork.Convert(sheet.Selected,batch.Source,batch.Page.Page,appliedScale);
                item.UpdateId=null;item.Assets.Clear();SelectItem(queue.SelectedIndex);return;
            }
            var add=batch.Add(sheet.Selected,appliedScale,true);
            int index=queue.Items.Add(add,true);queue.SelectedIndex=index;
        }
        void CheckAll(bool state){for(int i=0;i<queue.Items.Count;i++)queue.SetItemChecked(i,state);}
        void SelectItem(int index){
            if(batch==null||index<0)return;
            item=batch.Items[index];var p=item.Plate;
            Syncing=true;sheet.Visible=false;View.Visible=true;
            if(prior!=null){
                bool fresh=item.UpdateId!=prior.Id;
                CheckAll(false);foreach(var v in batch.Items)v.Include=false;
                item.Include=true;queue.SetItemChecked(index,true);
                item.Target=updating.Name;item.UpdateId=prior.Id;
                oldView.Visible=true;oldView.Render(prior);
                if(fresh&&Math.Abs(p.W/p.H-prior.W/prior.H)<.02)StudioArtwork.Resize(p,prior.W,prior.H);
                int lost=fresh?StudioBatch.Match(prior,p):prior.Parts.Count(x=>(x.IsText||x.IsArt)&&!p.Parts.Any(q=>q.Id==x.Id));
                Notice.Text="上方为旧版，下方为候选新版。"+lost+" 个旧组件未能唯一对应，提交前请核对。";
            }else Notice.Text="图形可多选合并。输入新图块名可新建，选择已有名称可追加状态。";
            target.Enabled=prior==null;target.Text=item.Target;title.Text=p.Name;solo.Checked=p.Independent;unlit.Checked=item.Unlit;
            width.Value=Limit(p.W,width);height.Value=Limit(p.H,height);Syncing=false;
            RefreshParts();View.Fit();
        }
        static decimal Limit(double v,NumericUpDown n)=>Math.Max(n.Minimum,Math.Min(n.Maximum,(decimal)v));
        void UpdateItem(){
            if(Syncing||item==null)return;
            item.Target=target.Text;item.Plate.Name=title.Text;item.Plate.Independent=solo.Checked;item.Unlit=unlit.Checked;
            Syncing=true;int at=queue.SelectedIndex;
            if(at>=0){queue.Items[at]=item;queue.SetItemChecked(at,item.Include);}
            Syncing=false;
        }
        void PreviewOptions(){View.OriginalInk=ink.Checked;View.Tint=tint.Checked;View.Mask=mask.Checked;View.Invalidate();}
        void ResizePlate(){
            if(item==null)return;
            StudioArtwork.Resize(item.Plate,(double)width.Value,(double)height.Value);View.Render(item.Plate);Notice.Text=View.Error??"已按新宽高调整。";
        }
        void PickColor(){
            if(item==null)return;
            using(var picker=new ColorDialog{Color=Color.FromArgb(item.Plate.Color|unchecked((int)0xff000000))})
                if(picker.ShowDialog(this)==DialogResult.OK){
                    item.Plate.Color=picker.Color.ToArgb()&0xffffff;
                    foreach(var p in item.Plate.Parts.Where(p=>p.Type==PartType.Background))foreach(var path in p.Art)path.Color=item.Plate.Color;
                    View.Invalidate();
                }
        }
        void RefreshParts(int index=-1){
            Syncing=true;shapes.Items.Clear();shapes.Items.AddRange(item.Plate.Parts.ToArray());
            if(index>=0)shapes.SelectedIndex=index;Syncing=false;
            View.Render(item.Plate);Inspect();if(View.Error!=null)Notice.Text=View.Error;
        }
        void Inspect(){
            var list=shapes.SelectedItems.Cast<Part>().ToList();View.Selection=list;View.Invalidate();
            if(list.Count==0)return;
            var p=list.First();Syncing=true;type.SelectedIndex=(int)p.Type;
            zone.SelectedIndex=p.Zone;layer.SelectedIndex=p.Row;rotate.Checked=p.Rotate;asset.Checked=!p.IsArt||item.Assets.Contains(p.Id);locked.Checked=p.Locked;
            hint.Text=list.Count>1?"已选 "+list.Count+" 条路径，可合并标注":p.IsText?"文字内容与字体":"素材名称";
            value.Text=p.IsText?p.Value:p.Name;face.Text=p.Font;Syncing=false;
        }
        void ApplyPart(){
            if(item==null||shapes.SelectedItems.Count==0)return;
            var parts=shapes.SelectedItems.Cast<Part>().ToArray();var role=(PartType)type.SelectedIndex;
            bool isText=role==PartType.Chinese||role==PartType.English||role==PartType.Number;
            if(isText)Studio.Check(value.Text,"文字",240);
            if(parts.Any(v=>(!isText||!v.IsText)&&v.Art.Count==0))throw new ArgumentException("组件缺少原始轮廓。");
            if(isText&&parts.All(q=>!q.IsText)){
                if(string.IsNullOrWhiteSpace(face.Text))throw new ArgumentException("补录轮廓文字时，请指定字体。");
                Native.Rings(face.Text.Trim(),value.Text,0);
            }
            int count=batch.Mark(item,parts,role,value.Text,rotate.Checked,asset.Checked,out var p);
            int index=item.Plate.Parts.IndexOf(p);p.Zone=zone.SelectedIndex;p.Row=layer.SelectedIndex;p.Locked=locked.Checked;
            if(isText){p.Value=value.Text;p.Font=face.Text.Trim();}
            if(role==PartType.Background)item.Plate.Color=p.Color;
            item.Plate.Double=item.Plate.Parts.Any(v=>v.Row==1);
            RefreshParts(index);queue.SetItemChecked(item.Number-1,true);
            Notice.Text=View.Error??("已标注"+p.Label+"。同批自动复用 "+count+" 处。可勾选「原轮廓」对照原稿。");
        }
        void RemoveParts(){
            if(item==null)return;
            foreach(var p in shapes.SelectedItems.Cast<Part>().ToList())item.Plate.Parts.Remove(p);
            RefreshParts();
        }
        void Commit(){
            if(batch==null||loading)return;
            if(prior!=null&&(!batch.Items.Any(v=>v.Include&&v.UpdateId==prior.Id)||batch.Items.Count(v=>v.Include)!=1))
                throw new ArgumentException("更新图稿时请只选择一幅与原状态对应的图稿。");
            var lib=batch.Prepare(library,out var report);
            if(!Ask(this,"入库位置  "+library.Location+"\n"+report+(prior!=null?"\n请确认新旧图稿和可编辑字段已核对。":"")+"\n确认保存到独立图库？"))return;
            lib.Save();Finish();
        }
    }
}
