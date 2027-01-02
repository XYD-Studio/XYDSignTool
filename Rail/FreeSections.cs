using System;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace XYDSignTool.Rail
{
    internal sealed partial class FreeEditor
    {
        readonly ComboBox mode=Choice(201,"局部自适应","整版自动协调","完全手动");
        readonly ComboBox section=Choice(108),localLine=Choice(82,"上行","下行");
        readonly NumericUpDown px=N(0,-10000000,10000000,126,2),py=N(0,-10000000,10000000,126,2),
            partHeight=N(1,.001m,10000000,126,3);
        FlowLayoutPanel placement;
        Sign sourceModel;
        Section Active=>section.SelectedItem as Section;
        void SectionControls(Sign editing){
            sourceModel=editing;
            var layout=plate.Sections;
            Head(LeftPane,"排版方式");LeftPane.Controls.Add(mode);
            mode.SelectedIndex=(int)layout.Mode;
            Head(LeftPane,"当前区域 · 新增位置");
            section.Items.AddRange(layout.Areas.ToArray());
            section.SelectedIndex=0;
            Row(LeftPane,section,localLine);
            Row(LeftPane,B("＋ 添加下行",103,AddLower),B("移至另行",90,MoveLine));
            layers.Enabled=false;
            if(layout.Screen||editing?.Fixed==true)width.Enabled=height.Enabled=false;
            if(layout.Screen)LeftPane.Controls.Add(L("在「编辑标识」中分别调整单牌和屏幕尺寸。",203));
            if(layout.Native)firstPaper.Enabled=secondPaper.Enabled=false;
            placement=Stack();placement.AutoScroll=false;placement.AutoSize=true;
            Head(placement,"手动定位 · 毫米");
            Row(placement,L("中心 X",83),px);Row(placement,L("中心 Y",83),py);
            Row(placement,L("组件高",83),partHeight);
            Inspector.Controls.Add(placement);
            placement.Visible=layout.Mode==Arrangement.Manual;
        }
        void ArrangeCurrent(){
            if(Syncing||Active==null||plate.Sections.Mode==Arrangement.Manual)return;
            Active.Arrange=true;
            plate.Sections.Positioned=false;
        }
        void SectionUpdate(){
            if(Syncing)return;
            ArrangeCurrent();UpdateSettings();
        }
        void BindSections(){
            if(plate.Sections==null)return;
            mode.SelectedIndexChanged+=(s,e)=>{
                if(Syncing)return;
                var target=(Arrangement)mode.SelectedIndex;
                if(target==Arrangement.Manual&&View.LayoutResult!=null){
                    if(fineScale!=1)View.LayoutResult.ApplyScale(1/fineScale);
                    SectionLayout.Freeze(plate,View.LayoutResult);
                }
                plate.Sections.Mode=target;
                if(target==Arrangement.Whole)plate.Sections.Positioned=false;
                placement.Visible=target==Arrangement.Manual;
                margin.Enabled=target!=Arrangement.Manual;
                RefreshParts(parts.SelectedIndex);
            };
            section.SelectedIndexChanged+=(s,e)=>{
                if(Syncing||Active==null)return;
                int zone=Active.Id;
                parts.SelectedIndex=plate.Parts.FindIndex(q=>q.Zone==zone&&q.Type!=PartType.Background);
                if(parts.SelectedIndex<0)localLine.SelectedIndex=0;
            };
            foreach(var field in new Control[]{gap,spacing,between,flow,center})BindControl(field,SectionUpdate);
            margin.Enabled=plate.Sections.Mode!=Arrangement.Manual;
            margin.ValueChanged+=(s,e)=>{
                if(Syncing||Active==null)return;
                Active.Padding=(double)margin.Value;
                SectionUpdate();
            };
            ratios.Changed=SectionUpdate;
            size.ValueChanged+=(s,e)=>{
                if(Syncing||Active==null)return;
                Active.IconHeight=(double)size.Value;
                if(Active.Padding.HasValue&&(plate.Center||Active.Id==0||plate.Sections.Screen)){
                    double span=plate.Vertical?Active.Right-Active.Left:Active.Top-Active.Bottom;
                    Active.Padding=Math.Min(100,Math.Max(0,(span/Active.IconHeight-1)*.5));
                    Syncing=true;margin.Value=(decimal)Active.Padding.Value;Syncing=false;
                }
                SectionUpdate();
            };
            View.DragPart=(q,x,y)=>{
                if(q.Locked||q.Type==PartType.Background)return;
                q.X+=x;q.Y+=y;
                if(q==Current){Syncing=true;RefreshSection(q);Syncing=false;}
                UpdateSettings();
            };
            foreach(var field in new[]{px,py,partHeight})field.ValueChanged+=(s,e)=>{
                if(Syncing||plate.Sections.Mode!=Arrangement.Manual||Current==null||Current.Locked)return;
                Current.X=(double)px.Value;Current.Y=(double)py.Value;
                SetHeight(Current,(double)partHeight.Value);
                UpdateSettings();
            };
        }
        static void SetHeight(Part q,double value){
            if(q.H>0){
                double f=value/q.H;
                q.W*=f;
                if(!q.IsText)foreach(var path in q.Art){
                    path.Stroke*=f;
                    foreach(var pts in path.Paths)for(int i=0;i<pts.Length;i++)pts[i]*=f;
                }
            }
            q.H=value;
        }
        void RefreshSection(Part q){
            if(q.Type==PartType.Background)return;
            section.SelectedItem=plate.Sections.Area(q);
            localLine.SelectedIndex=q.LocalRow;
            margin.Value=(decimal)(Active.Padding??plate.Margin);
            size.Value=Math.Min(size.Maximum,Math.Max(size.Minimum,(decimal)Active.IconHeight));
            px.Value=(decimal)q.X;py.Value=(decimal)q.Y;
            partHeight.Value=Math.Max(partHeight.Minimum,(decimal)q.H);
        }
        void RegisterNew(Part q,Part previous,bool fresh=true){
            if(Active==null)return;
            q.Zone=Active.Id;q.LocalRow=Math.Max(0,localLine.SelectedIndex);
            q.SourceSlot=0;q.NativeArt=null;q.Added=true;
            if(plate.Sections.Mode==Arrangement.Manual){
                if(fresh){
                    double a=Active.IconHeight;
                    q.X=(Active.Left+Active.Right)/2;
                    q.Y=(Active.Top+Active.Bottom)/2+(q.LocalRow==0?1:-1)*(Active.Top-Active.Bottom)*.22;
                    if(q.Type==PartType.Arrow)q.X-=a;
                    if(q.Type==PartType.Chinese||q.Type==PartType.English)q.X+=a*1.4;
                    if(q.Type==PartType.Chinese)q.Y+=a*.12;
                    if(q.Type==PartType.English)q.Y-=Active.IconHeight*.36;
                }
                double h=q.Type==PartType.Chinese?plate.Spec.Chinese:q.Type==PartType.English?plate.Spec.English:1;
                SetHeight(q,!fresh&&previous!=null?previous.H:Active.IconHeight*h);
                if(q.IsText)q.W=0;
            }else ArrangeCurrent();
        }
        void MoveLine(){
            var cur=Current;if(cur==null||Active==null)return;
            int to=1-cur.LocalRow;
            foreach(var q in plate.Parts.Where(v=>SameGroup(v,cur)).ToArray()){
                q.LocalRow=to;
                if(plate.Sections.Mode==Arrangement.Manual)q.Y+=(to==1?-1:1)*(Active.Top-Active.Bottom)/2;
            }
            ArrangeCurrent();RefreshParts(parts.SelectedIndex);
        }
        void AddLower(){
            if(Active==null)return;
            localLine.SelectedIndex=1;
            AddGroup();
        }
    }
}
