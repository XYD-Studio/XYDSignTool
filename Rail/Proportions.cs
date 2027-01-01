using System;
using System.Linq;
using System.Globalization;
using System.Windows.Forms;
using System.Collections.Generic;

namespace XYDSignTool.Rail
{
    [Serializable]
    internal sealed class Proportions
    {
        public double Chinese=.46,English=.23,Pair=.8,Number=.9,Suffix=.75;
        internal double[] Values=>new[]{Chinese,English,Pair,Number,Suffix};
        internal string Data=>string.Join(" ",Values.Select(Sign.F));
        internal static Proportions Parse(string data){
            var n=data.Split(' ').Select(x=>double.Parse(x,CultureInfo.InvariantCulture)).ToArray();
            if(n.Length!=5||n.Any(x=>!(x>0&&x<=10)))throw new ArgumentException("请检查图文比例。");
            return new Proportions{Chinese=n[0],English=n[1],Pair=n[2],Number=n[3],Suffix=n[4]};
        }
        internal void Check(){
            if(Values.Any(x=>!(x>0&&x<=10))||Pair+1e-8<Chinese+English)
                throw new ArgumentException("中英合高至少应为中文与英文大写字高之和。");
        }
        internal static bool Tail(string text){
            if(text==null||text.Length<2||!char.IsDigit(text[text.Length-2]))return false;
            char c=text[text.Length-1];return c>='A'&&c<='Z'||c>='a'&&c<='z';
        }
    }

    internal sealed class RatioPanel:FlowLayoutPanel
    {
        readonly List<NumericUpDown> boxes=new List<NumericUpDown>();
        readonly CheckBox use=StudioWindow.Flag("套用标准比例");
        bool syncing;
        internal Action Changed;
        internal RatioPanel(bool compact=false){
            FlowDirection=FlowDirection.TopDown;WrapContents=false;AutoSize=true;Margin=Padding.Empty;
            var reset=StudioWindow.B("恢复标准",92,()=>{LoadValues(new Proportions(),use.Enabled,true);Changed?.Invoke();});
            var items=new List<Control>{use,reset};
            if(!compact)StudioWindow.Row(this,use,reset);
            use.CheckedChanged+=(s,e)=>{foreach(var n in boxes)n.Enabled=use.Checked;if(!syncing)Changed?.Invoke();};
            foreach(string name in new[]{"中文 × a","英文 A × a","中英合高 × a","大数字 × a","后缀 × 数字高"}){
                var n=StudioWindow.N(1,.001m,10,90,3,.01m);
                boxes.Add(n);
                if(compact){
                    items.Add(StudioWindow.L(name,132));items.Add(n);
                    if(items.Count==4){StudioWindow.Row(this,items.ToArray());items.Clear();}
                }else StudioWindow.Row(this,StudioWindow.L(name,132),n);
                n.ValueChanged+=(s,e)=>{if(!syncing)Changed?.Invoke();};
            }
        }
        internal void LoadValues(Proportions ratios,bool original,bool active){
            syncing=true;
            try{
                use.Enabled=original;use.Checked=!original||active;
                var data=ratios.Values;
                for(int i=0;i<data.Length;i++){boxes[i].Value=(decimal)data[i];boxes[i].Enabled=use.Checked;}
            }finally{syncing=false;}
        }
        internal bool Apply=>use.Checked;
        internal Proportions Value=>new Proportions{Chinese=(double)boxes[0].Value,English=(double)boxes[1].Value,
            Pair=(double)boxes[2].Value,Number=(double)boxes[3].Value,Suffix=(double)boxes[4].Value};
    }
}
