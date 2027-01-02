using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using System.Xml.Linq;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.EditorInput;
using Autodesk.AutoCAD.Runtime;
using AcApp=Autodesk.AutoCAD.ApplicationServices.Core.Application;
using AcUI=Autodesk.AutoCAD.ApplicationServices.Application;
using Exception=System.Exception;

namespace XYDSignTool
{
    // Dialogs operate on snapshots. Never leave an open write transaction while picking targets.
    public sealed partial class AttributeTools
    {
        static readonly StringComparer Tags=StringComparer.OrdinalIgnoreCase;
        static Autodesk.AutoCAD.ApplicationServices.Document Doc=>AcApp.DocumentManager.MdiActiveDocument;
        static void Tell(string message)=>Doc.Editor.WriteMessage("\n[XYD] "+message);
        static ObjectId[] Preselection(){
            var selection=Doc.Editor.SelectImplied();
            if(selection.Status!=PromptStatus.OK)return Array.Empty<ObjectId>();
            Doc.Editor.SetImpliedSelection(Array.Empty<ObjectId>());
            return selection.Value.GetObjectIds();
        }
        static string Restricted(Transaction tr,BlockReference br){
            var def=(BlockTableRecord)tr.GetObject(br.IsDynamicBlock?br.DynamicBlockTableRecord:br.BlockTableRecord,OpenMode.ForRead);
            if(def.IsFromExternalReference||def.IsFromOverlayReference)return "外部参照";
            if(((LayerTableRecord)tr.GetObject(br.LayerId,OpenMode.ForRead)).IsLocked)return "图块位于锁定图层";
            return null;
        }
        internal sealed class Item
        {
            internal ObjectId Id;
            internal string Tag,Value,Reason;
            internal int Number;
            internal string Key=>Tag.ToUpperInvariant().Length+"#"+Tag.ToUpperInvariant()+"#"+Number;
            internal string Label=>Tag+(Number>1?" 〔"+Number+"〕":"");
            internal string Example=>Label+"    "+Value.Replace("\r","").Replace("\n"," ");
        }
        internal sealed class Snapshot
        {
            internal ObjectId Id;
            internal string Name;
            internal List<Item> Items=new List<Item>();
            internal string Schema=>Name.ToUpperInvariant()+"|"+string.Join("|",Items.Select(a=>a.Key+(a.Reason==null?"":"!")));
        }
        internal static Snapshot Read(Transaction tr,ObjectId id,bool destination){
            var br=tr.GetObject(id,OpenMode.ForRead) as BlockReference;
            if(br==null)return null;
            if(destination){
                string reason=Restricted(tr,br);
                if(reason!=null)throw new InvalidOperationException(reason);
            }
            var data=new Snapshot{Id=id,Name=AttributeMappingService.EffectiveName(br,tr)};
            var counts=new Dictionary<string,int>(Tags);
            bool railway=Rail.Sign.Metadata(br)!=null;
            foreach(ObjectId attr in br.AttributeCollection){
                if(!(tr.GetObject(attr,OpenMode.ForRead) is AttributeReference a))continue;
                counts.TryGetValue(a.Tag,out int n);
                string reason=null;
                if(railway&&(Rail.Sign.Tags.Contains(a.Tag)||a.Tag==Rail.Sign.SeparateTag))reason="铁路标识控制参数";
                else if(a.IsConstant)reason="常量";
                else if(AttributeMappingService.IsField(a))reason="字段控制";
                else if(destination&&((LayerTableRecord)tr.GetObject(a.LayerId,OpenMode.ForRead)).IsLocked)reason="属性图层已锁定";
                data.Items.Add(new Item{Id=attr,Tag=a.Tag,Value=FrameNameLayout.Read(a),Number=counts[a.Tag]=n+1,Reason=reason});
            }
            return data;
        }

        // Do not mix personal copy preferences with the title block and quantity mappings.
        internal sealed class Memory
        {
            readonly string file;
            XElement root=new XElement("settings");
            internal Memory(string path=null){
                file=path??Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),"XYDSignTool","CopyAttributes.xml");
                try{if(File.Exists(file))root=XElement.Load(file);}
                catch(Exception e){Tell("无法读取复制偏好，将重新选择。"+e.Message);}
            }
            internal XElement Find(string type,string key)=>root.Elements(type).FirstOrDefault(e=>(string)e.Attribute("key")==key);
            internal void Save(string type,string key,IEnumerable<XElement> rows){
                var data=new XElement(type,new XAttribute("key",key),rows);
                var old=Find(type,key);
                if(old==null)root.Add(data);else old.ReplaceWith(data);
                string temp=file+"."+Guid.NewGuid().ToString("N")+".tmp";
                try{
                    Directory.CreateDirectory(Path.GetDirectoryName(file));root.Save(temp);
                    if(File.Exists(file))File.Replace(temp,file,null);else File.Move(temp,file);
                }catch(Exception e){Tell("未能保存复制偏好。"+e.Message);}
                finally{try{if(File.Exists(temp))File.Delete(temp);}catch(IOException){}}
            }
        }
        internal sealed class GridDialog:Form
        {
            internal readonly DataGridView Grid=new DataGridView{Dock=DockStyle.Fill,AllowUserToAddRows=false,
                AllowUserToDeleteRows=false,AllowUserToResizeRows=false,RowHeadersVisible=false,AutoSizeColumnsMode=DataGridViewAutoSizeColumnsMode.Fill,
                SelectionMode=DataGridViewSelectionMode.FullRowSelect,MultiSelect=false,BackgroundColor=Color.White,BorderStyle=BorderStyle.FixedSingle,
                ColumnHeadersHeightSizeMode=DataGridViewColumnHeadersHeightSizeMode.AutoSize,EditMode=DataGridViewEditMode.EditOnEnter};
            internal readonly FlowLayoutPanel Tools=new FlowLayoutPanel{Dock=DockStyle.Top,AutoSize=true,Padding=new Padding(0,4,0,6)};
            internal readonly Label Hint=new Label{Dock=DockStyle.Top,AutoSize=true,MaximumSize=new Size(748,0),Padding=new Padding(3,6,3,8),UseMnemonic=false};
            internal Func<string> ValidateInput;
            internal GridDialog(string title,string hint,string action="确定"){
                Text=title;Hint.Text=hint;BackColor=Color.White;Font=new System.Drawing.Font("Microsoft YaHei UI",9);
                AutoScaleMode=AutoScaleMode.Dpi;StartPosition=FormStartPosition.CenterParent;MinimizeBox=false;ShowInTaskbar=false;
                Padding=new Padding(16);ClientSize=new Size(790,508);MinimumSize=new Size(640,405);
                Grid.RowTemplate.Height=31;
                Grid.AlternatingRowsDefaultCellStyle.BackColor=Color.FromArgb(245,248,251);
                var bottom=new FlowLayoutPanel{Dock=DockStyle.Bottom,AutoSize=true,FlowDirection=System.Windows.Forms.FlowDirection.RightToLeft,Padding=new Padding(0,12,0,0)};
                var cancel=new Button{Text="取消",DialogResult=DialogResult.Cancel,Width=92,Height=34};
                var ok=new Button{Text=action,Width=135,Height=34,FlatStyle=FlatStyle.Flat,ForeColor=Color.White,BackColor=Color.FromArgb(25,92,151)};
                ok.Click+=(s,e)=>{
                    Grid.EndEdit();
                    try{
                        var message=ValidateInput?.Invoke();
                        if(!string.IsNullOrEmpty(message)){MessageBox.Show(this,message,Text);return;}
                        DialogResult=DialogResult.OK;
                    }catch(Exception error){MessageBox.Show(this,error.Message,Text);}
                };
                bottom.Controls.AddRange(new Control[]{cancel,ok});AcceptButton=ok;CancelButton=cancel;
                Controls.AddRange(new Control[]{Grid,Tools,Hint,bottom});
            }
            internal void Column(string label,int weight=100,bool edit=false){
                Grid.Columns.Add(new DataGridViewTextBoxColumn{HeaderText=label,ReadOnly=!edit,FillWeight=weight,SortMode=DataGridViewColumnSortMode.NotSortable});
            }
            internal void Checks(string title){
                Grid.Columns.Add(new DataGridViewCheckBoxColumn{HeaderText=title,Width=62,AutoSizeMode=DataGridViewAutoSizeColumnMode.None});
                foreach(bool on in new[]{true,false}){
                    var button=new Button{Text=on?"全选":"清空",Width=75,Height=30};
                    button.Click+=(s,e)=>{Grid.EndEdit();foreach(DataGridViewRow row in Grid.Rows)if(!row.Cells[0].ReadOnly)row.Cells[0].Value=on;};
                    Tools.Controls.Add(button);
                }
            }
            internal IEnumerable<DataGridViewRow> Selected=>Grid.Rows.Cast<DataGridViewRow>().Where(r=>Equals(r.Cells[0].Value,true));
            internal bool Confirm()=>AcUI.ShowModalDialog(this)==DialogResult.OK;
        }
        static List<Item> Choose(Snapshot src,Memory memory){
            var saved=memory.Find("source",src.Schema);
            using(var dialog=new GridDialog("复制属性 · "+src.Name,"勾选要复制的属性值。目标块保留原有文字样式。选择会在下次自动恢复。","选择目标图块")){
                dialog.Checks("复制");dialog.Column("属性名");dialog.Column("当前值",170);dialog.Column("说明",85);
                foreach(var item in src.Items){
                    bool on=item.Reason==null&&(saved==null||saved.Elements().Any(v=>(string)v.Attribute("id")==item.Key));
                    var row=dialog.Grid.Rows[dialog.Grid.Rows.Add(on,item.Label,item.Value,item.Reason??"")];
                    row.Tag=item;
                    if(item.Reason!=null){row.Cells[0].ReadOnly=true;row.DefaultCellStyle.ForeColor=Color.Gray;}
                }
                dialog.ValidateInput=()=>dialog.Selected.Any()?null:"请至少选择一个可复制的属性。";
                if(!dialog.Confirm())return null;
                var result=dialog.Selected.Select(r=>(Item)r.Tag).ToList();
                memory.Save("source",src.Schema,result.Select(item=>new XElement("item",new XAttribute("id",item.Key))));
                return result;
            }
        }
        internal static bool Match(List<Item> selected,Snapshot target,out int[] mapping,out string warning){
            var plan=Enumerable.Repeat(-1,target.Items.Count).ToArray();
            var issues=new List<string>();
            foreach(var group in selected.GroupBy(s=>s.Tag,Tags)){
                var rows=target.Items.Where(t=>Tags.Equals(t.Tag,group.Key)&&t.Reason==null).ToList();
                var from=group.ToList();
                if(rows.Count!=from.Count)issues.Add(group.Key+"（已选 "+from.Count+"，目标可写 "+rows.Count+"）");
                for(int i=0;i<Math.Min(rows.Count,from.Count);i++)plan[target.Items.IndexOf(rows[i])]=selected.IndexOf(from[i]);
            }
            mapping=plan;warning=string.Join("、",issues);return issues.Count==0;
        }
        static int[] Map(Snapshot src,List<Item> selected,Snapshot target,Memory memory,int count){
            if(Match(selected,target,out var plan,out var problem))return plan;
            string key=src.Schema+"->"+target.Schema+"|"+string.Join("|",selected.Select(a=>a.Key));
            var saved=memory.Find("pair",key);
            using(var f=new GridDialog("匹配属性 · "+target.Name+" × "+count,"请核对属性名和数量。"+problem+"。逐行选择来源，未指定的目标将保留原值。","确认复制")){
                f.Column("目标属性");f.Column("当前值（示例）",112);
                var choices=new DataGridViewComboBoxColumn{HeaderText="复制自源图块",FillWeight=170,FlatStyle=FlatStyle.Flat};
                string[] labels=new[]{"不复制"}.Concat(selected.Select((a,i)=>(i+1)+" · "+a.Example)).ToArray();
                choices.Items.AddRange(labels);f.Grid.Columns.Add(choices);
                for(int i=0;i<target.Items.Count;i++){
                    var a=target.Items[i];
                    var link=saved?.Elements().FirstOrDefault(v=>(string)v.Attribute("target")==a.Key);
                    int idx=link==null?plan[i]:selected.FindIndex(x=>x.Key==(string)link.Attribute("source"));
                    var row=f.Grid.Rows[f.Grid.Rows.Add(a.Label,a.Reason??a.Value,labels[a.Reason==null?idx+1:0])];
                    if(a.Reason!=null){row.Cells[2].ReadOnly=true;row.DefaultCellStyle.ForeColor=Color.Gray;}
                }
                f.ValidateInput=()=>{
                    foreach(DataGridViewRow row in f.Grid.Rows)plan[row.Index]=Array.IndexOf(labels,(string)row.Cells[2].Value)-1;
                    if(plan.All(v=>v<0))return "请至少指定一组对应关系，或取消本组。";
                    var omitted=selected.Where((v,i)=>!plan.Contains(i)).Select(v=>v.Label).ToList();
                    if(omitted.Count>0&&MessageBox.Show(f,"以下源属性将跳过\n"+string.Join("、",omitted)+"\n仅复制其余属性？",f.Text,MessageBoxButtons.OKCancel)!=DialogResult.OK)return "请调整对应关系。";
                    return null;
                };
                if(!f.Confirm())return null;
                memory.Save("pair",key,target.Items.Select((a,i)=>new XElement("map",new XAttribute("target",a.Key),new XAttribute("source",plan[i]<0?"":selected[plan[i]].Key))));
                return plan;
            }
        }
        internal static void Apply(Transaction tr,List<Item> selected,Snapshot target,int[] plan){
            var live=Read(tr,target.Id,true);
            if(live==null||live.Schema!=target.Schema)throw new InvalidOperationException("目标属性已变化，请重新选择。");
            for(int i=0;i<plan.Length;i++){
                if(plan[i]<0)continue;
                var item=live.Items[i];
                if(item.Reason!=null||item.Id!=target.Items[i].Id)throw new InvalidOperationException("目标属性不可写。");
                var a=(AttributeReference)tr.GetObject(item.Id,OpenMode.ForWrite);
                var value=selected[plan[i]].Value;
                if(item.Value==value)continue;
                if(a.IsMTextAttribute){
                    using(var mt=a.MTextAttribute){
                        mt.Contents=FrameNameLayout.Escape(value.Replace("\r\n","\n").Replace("\r","\n"));
                        a.MTextAttribute=mt;
                    }
                    a.UpdateMTextAttribute();
                }else{a.TextString=value.Replace("\r","").Replace("\n"," ");a.AdjustAlignment(a.Database);}
            }
        }
        internal static Snapshot Source(){
            var ids=Preselection();
            if(ids.Length>1)Tell("预选了多个对象，请重新指定一个源图块。");
            while(true){
                ObjectId id;
                if(ids.Length==1){id=ids[0];ids=Array.Empty<ObjectId>();}
                else{
                    var opts=new PromptEntityOptions("\n选择一个带属性的源图块");
                    opts.SetRejectMessage("\n请选择图块。");opts.AddAllowedClass(typeof(BlockReference),false);
                    var hit=Doc.Editor.GetEntity(opts);if(hit.Status!=PromptStatus.OK)return null;
                    id=hit.ObjectId;
                }
                using(var tr=Doc.Database.TransactionManager.StartTransaction()){
                    var src=Read(tr,id,false);
                    if(src!=null&&src.Items.Any(a=>a.Reason==null))return src;
                }
                Tell("没有可复制的属性，请重新选择。");
            }
        }
        internal static PromptSelectionResult PickTargets(){
            var filter=new SelectionFilter(new[]{new TypedValue(0,"INSERT")});
            var opts=new PromptSelectionOptions{MessageForAdding="\n点选或框选目标图块，回车结束",SingleOnly=true};
            return Doc.Editor.GetSelection(opts,filter);
        }
        [CommandMethod("XYD_COPYATTR",CommandFlags.UsePickSet|CommandFlags.NoBlockEditor)]
        public void CopyAttributes(){
            try{
                var memory=new Memory();var src=Source();if(src==null)return;
                var values=Choose(src,memory);if(values==null)return;
                var done=new HashSet<ObjectId>{src.Id};
                while(true){
                    var pick=PickTargets();if(pick.Status!=PromptStatus.OK)break;
                    var targets=new List<Snapshot>();
                    using(var tr=Doc.Database.TransactionManager.StartTransaction()){
                        foreach(var id in pick.Value.GetObjectIds().Distinct().Where(i=>!done.Contains(i))){
                            try{
                                var target=Read(tr,id,true);
                                if(target!=null&&target.Items.Any(a=>a.Reason==null))targets.Add(target);
                                else Tell("跳过没有可写属性的图块 "+id.Handle);
                            }catch(Exception ex){Tell("跳过 "+id.Handle+" "+ex.Message);}
                        }
                    }
                    foreach(var batch in targets.GroupBy(t=>t.Schema)){
                        var plan=Map(src,values,batch.First(),memory,batch.Count());
                        if(plan==null)continue;
                        foreach(var target in batch){
                            try{
                                using(var tr=Doc.Database.TransactionManager.StartTransaction()){
                                    Apply(tr,values,target,plan);tr.Commit();
                                }
                                done.Add(target.Id);
                            }catch(Exception ex){Tell("跳过 "+target.Id.Handle+" "+ex.Message);}
                        }
                    }
                    Doc.Editor.UpdateScreen();
                }
                Tell("已复制到 "+(done.Count-1)+" 个图块。");
            }catch(Exception e){Tell(e.Message);}
        }
    }
}
