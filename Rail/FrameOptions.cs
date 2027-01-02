using System;
using System.Globalization;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Windows.Forms;

namespace XYDSignTool.Rail
{
    internal sealed partial class Sign
    {
        // Corner order follows the four dynamic vertices, counterclockwise from lower left.
        internal double[] Corners;
        internal double? Inset;
        internal double DefaultRadius=>Kind==30&&State<6||Kind==46&&State==0?22.73:
            Kind==40&&State==0?25.1:Kind==36&&State<2&&Radius==16?20:Mode=="round"?Radius:0;
        internal double[] CornerRadii=>CurrentPlate?.Corners??Corners??Enumerable.Repeat(DefaultRadius,4).ToArray();
        internal bool RoundCorners=>CornerRadii.Any(x=>x>0);
        internal string FrameKey=>(RoundCorners?string.Join(",",CornerRadii.Select(F)):"-")+"/"+(Inset.HasValue?F(Inset.Value):"");
        internal string FrameData=>Corners==null&&!Inset.HasValue?"":"|F1:"+
            (Corners==null?"":string.Join(",",Corners.Select(F)))+"/"+(Inset.HasValue?F(Inset.Value):"");
        internal void ReadFrame(string value){
            var parts=value.Substring(3).Split('/');
            if(parts[0].Length>0)Corners=parts[0].Split(',').Select(x=>double.Parse(x,CultureInfo.InvariantCulture)).ToArray();
            if(parts[1].Length>0)Inset=double.Parse(parts[1],CultureInfo.InvariantCulture);
        }
        internal static void CheckRadii(double[] r,double w,double h){
            if(r==null)return;
            if(r.Length!=4||r.Any(x=>!(x>=0&&x<=Math.Min(w,h)*.5)))
                throw new ArgumentException("各角半径不能为负数或超过牌面短边的一半，0 表示直角。");
        }
    }

    internal sealed class CornerPanel:FlowLayoutPanel
    {
        readonly CheckBox enabled=StudioWindow.Flag("圆角"),same=StudioWindow.Flag("四角相同");
        readonly NumericUpDown[] inputs=new NumericUpDown[4];
        bool syncing;
        internal Action Changed;
        internal CornerPanel(double[] initial){
            FlowDirection=FlowDirection.TopDown;WrapContents=false;AutoSize=true;Margin=Padding.Empty;
            StudioWindow.Row(this,enabled,same,StudioWindow.L("半径 mm",72));
            foreach(int a in new[]{3,0}){
                int b=a==3?2:1;
                foreach(int i in new[]{a,b})inputs[i]=StudioWindow.N(16,0,5000000,68,2,1);
                StudioWindow.Row(this,StudioWindow.L(a==3?"左上":"左下",38),inputs[a],StudioWindow.L(a==3?"右上":"右下",38),inputs[b]);
            }
            void UpdateInputs(){
                for(int i=0;i<4;i++)inputs[i].Enabled=enabled.Checked&&(!same.Checked||i==3);
                same.Enabled=enabled.Checked;
                if(syncing)return;
                syncing=true;
                if(same.Checked)foreach(var n in inputs)n.Value=inputs[3].Value;
                syncing=false;
                Changed?.Invoke();
            }
            enabled.CheckedChanged+=(s,e)=>UpdateInputs();same.CheckedChanged+=(s,e)=>UpdateInputs();
            foreach(var n in inputs)n.ValueChanged+=(s,e)=>UpdateInputs();
            LoadRadii(initial);
        }
        internal void LoadRadii(double[] r){
            syncing=true;
            enabled.Checked=r!=null&&r.Any(v=>v>0);
            same.Checked=!enabled.Checked||r.Distinct().Count()==1;
            same.Enabled=enabled.Checked;
            for(int i=0;i<4;i++){
                inputs[i].Value=enabled.Checked?(decimal)r[i]:16;
                inputs[i].Enabled=enabled.Checked&&(!same.Checked||i==3);
            }
            syncing=false;
        }
        internal double[] Values=>inputs.Select(n=>enabled.Checked?(double)n.Value:0).ToArray();

        internal static GraphicsPath Path(RectangleF rect,double[] values,float scale){
            var path=new GraphicsPath();
            if(values==null||values.All(r=>r==0)){path.AddRectangle(rect);return path;}
            for(int i=0;i<4;i++){
                int k=3-i;
                float d=Math.Min(Math.Min(rect.Width,rect.Height),(float)values[k]*scale*2);
                float x=i==0||i==3?rect.Left:rect.Right-d;
                float y=i<2?rect.Top:rect.Bottom-d;
                if(d>0)path.AddArc(x,y,d,d,180+i*90,90);
                else path.AddLine(x,y,x,y);
            }
            path.CloseFigure();return path;
        }
    }
}
