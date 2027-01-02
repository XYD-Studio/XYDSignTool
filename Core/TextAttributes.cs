using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.EditorInput;
using Autodesk.AutoCAD.Geometry;
using Autodesk.AutoCAD.Runtime;
using Exception=System.Exception;
using Font=System.Drawing.Font;
using DBText=Autodesk.AutoCAD.DatabaseServices.DBText;

namespace XYDSignTool
{
    public sealed partial class AttributeTools
    {
        internal sealed class LabelText
        {
            internal ObjectId Id;
            internal string Text, Style, Tag;
            internal bool Field;
            internal Point3d Position;
        }
        static T Get<T>(Transaction tr,ObjectId id) where T:DBObject=>(T)tr.GetObject(id,OpenMode.ForRead);
        static void Write(DBObject obj){if(!obj.IsWriteEnabled)obj.UpgradeOpen();}
        static void Add(Transaction tr,BlockTableRecord owner,Entity e){
            Write(owner);owner.AppendEntity(e);tr.AddNewlyCreatedDBObject(e,true);
        }
        internal static List<LabelText> Candidates(Transaction tr,IEnumerable<ObjectId> ids){
            var items=new List<LabelText>();
            foreach(var id in ids){
                var e=Get<Entity>(tr,id);
                if(e.GetType()==typeof(DBText)){
                    var t=(DBText)e;
                    items.Add(new LabelText{Id=id,Text=t.TextString,Position=t.Position,Style=t.TextStyleName,Field=t.HasFields});
                }else if(e is MText m){
                    items.Add(new LabelText{Id=id,Text=m.Text,Position=m.Location,Style=m.TextStyleName,Field=m.HasFields});
                }
            }
            items=items.OrderByDescending(t=>t.Position.Y).ThenBy(t=>t.Position.X).ToList();
            for(int i=0;i<items.Count;i++)items[i].Tag="属性"+(i+1).ToString("00");
            return items;
        }
        static BlockTableRecord NewDefinition(Database db,Transaction tr,string name){
            SymbolUtilityServices.ValidateSymbolName(name,false);
            var table=Get<BlockTable>(tr,db.BlockTableId);
            if(name.StartsWith("*")||table.Has(name))throw new ArgumentException("图块名称已使用或无效，请换一个名称。");
            var def=new BlockTableRecord{Name=name,Units=db.Insunits};
            Write(table);table.Add(def);tr.AddNewlyCreatedDBObject(def,true);
            return def;
        }
        static Dictionary<ObjectId,ObjectId> CloneEntities(Database db,Transaction tr,ObjectId[] ids,BlockTableRecord dest,Point3d origin){
            var lookup=new Dictionary<ObjectId,ObjectId>();
            using(var map=new IdMapping()){
                db.DeepCloneObjects(new ObjectIdCollection(ids),dest.ObjectId,map,false);
                foreach(var id in ids){
                    var copy=map[id];
                    if(!copy.IsCloned||copy.Value.IsNull)throw new InvalidOperationException("复制不完整，已取消转换。");
                    lookup.Add(id,copy.Value);
                    if(origin==Point3d.Origin)continue;
                    var e=Get<Entity>(tr,copy.Value);
                    Write(e);e.TransformBy(Matrix3d.Displacement(Point3d.Origin-origin));
                }
            }
            return lookup;
        }
        static AttributeDefinition ConvertText(Transaction tr,BlockTableRecord def,Entity e,string tag){
            if(e.HasFields)throw new InvalidOperationException("不能覆盖文字中的字段。");
            var a=new AttributeDefinition();
            a.SetDatabaseDefaults(def.Database);a.SetPropertiesFrom(e);
            a.Tag=tag;a.Prompt=tag;a.Preset=true;a.LockPositionInBlock=false;
            if(e is MText mt){
                a.TextStyleId=mt.TextStyleId;a.Normal=mt.Normal;a.Rotation=mt.Rotation;
                a.Height=mt.TextHeight;a.Justify=mt.Attachment;
                a.Position=mt.Location;a.AlignmentPoint=mt.Location;
                a.IsMTextAttributeDefinition=true;
                using(var copy=a.MTextAttributeDefinition){
                    copy.SetPropertiesFrom(mt);
                    copy.TextStyleId=mt.TextStyleId;copy.Normal=mt.Normal;copy.Rotation=mt.Rotation;
                    copy.Attachment=mt.Attachment;copy.Location=mt.Location;
                    copy.TextHeight=mt.TextHeight;copy.Width=mt.Width;
                    copy.LineSpacingStyle=mt.LineSpacingStyle;copy.LineSpacingFactor=mt.LineSpacingFactor;
                    copy.Contents=mt.Contents;
                    a.MTextAttributeDefinition=copy;
                }
            }else{
                var t=(DBText)e;
                a.TextStyleId=t.TextStyleId;a.Normal=t.Normal;a.Thickness=t.Thickness;
                a.Height=t.Height;a.WidthFactor=t.WidthFactor;a.Oblique=t.Oblique;
                a.Rotation=t.Rotation;a.TextString=t.TextString;
                a.IsMirroredInX=t.IsMirroredInX;a.IsMirroredInY=t.IsMirroredInY;
                a.HorizontalMode=t.HorizontalMode;a.VerticalMode=t.VerticalMode;
                a.Position=t.Position;
                if(!t.IsDefaultAlignment)a.AlignmentPoint=t.AlignmentPoint;
            }
            Add(tr,def,a);
            if(!a.IsMTextAttributeDefinition)a.AdjustAlignment(def.Database);
            var order=Get<DrawOrderTable>(tr,def.DrawOrderTableId);
            Write(order);order.SwapOrder(a.ObjectId,e.ObjectId);
            Write(e);e.Erase();
            return a;
        }
        static void AddValue(Transaction tr,BlockReference br,AttributeDefinition a){
            Write(br);
            var attr=new AttributeReference();
            attr.SetAttributeFromBlock(a,br.BlockTransform);
            br.AttributeCollection.AppendAttribute(attr);tr.AddNewlyCreatedDBObject(attr,true);
            if(!a.IsMTextAttributeDefinition)attr.AdjustAlignment(br.Database);
            else{
                using(var original=a.MTextAttributeDefinition)
                using(var mt=attr.MTextAttribute){
                    original.TransformBy(br.BlockTransform);
                    mt.Attachment=original.Attachment;
                    mt.Location=original.Location;
                    mt.Rotation=original.Rotation;
                    mt.TextHeight=original.TextHeight;
                    mt.Width=original.Width;
                    mt.Contents=original.Contents;
                    attr.MTextAttribute=mt;
                }
            }
        }
        static void CheckTags(IEnumerable<LabelText> labels,IEnumerable<string> existing){
            var tags=new HashSet<string>(existing,Tags);
            foreach(var item in labels){
                var tag=item.Tag?.Trim();
                if(string.IsNullOrEmpty(tag)||tag.Length>255||tag.Any(c=>c=='!'||char.IsWhiteSpace(c)||char.IsControl(c)))
                    throw new ArgumentException("属性名不能为空，最长 255 字符，不能含空白或感叹号。");
                if(!tags.Add(tag))throw new ArgumentException("属性名重复或已经存在。请修改「"+tag+"」。");
                item.Tag=tag;
            }
        }
        static IEnumerable<string> Defined(Transaction tr,BlockTableRecord def)=>
            def.Cast<ObjectId>().Select(id=>Get<Entity>(tr,id)).OfType<AttributeDefinition>().Select(a=>a.Tag);
        static BlockReference[] References(Transaction tr,BlockTableRecord def){
            var ids=def.GetBlockReferenceIds(true,true).Cast<ObjectId>().ToList();
            // New references created in an enclosing transaction may not yet be indexed.
            if(ids.Count==0){
                foreach(ObjectId blockId in Get<BlockTable>(tr,def.Database.BlockTableId)){
                    var record=Get<BlockTableRecord>(tr,blockId);
                    if(!record.IsLayout)continue;
                    foreach(ObjectId id in record)
                        if(Get<Entity>(tr,id) is BlockReference candidate&&candidate.BlockTableRecord==def.ObjectId)ids.Add(id);
                }
            }
            return ids.Distinct().Select(id=>Get<BlockReference>(tr,id)).Where(br=>br.BlockTableRecord==def.ObjectId).ToArray();
        }
        internal static ObjectId ConvertSelection(Database db,Transaction tr,ObjectId[] ids,List<LabelText> selected,
            string name,Point3d origin,bool sync){
            if(selected.Count==0)throw new ArgumentException("请勾选要转换的文字。");
            var existing=ids.Length==1?Get<Entity>(tr,ids[0]) as BlockReference:null;
            var prior=existing==null?null:BlockForConversion(tr,existing);
            CheckTags(selected,prior==null?Enumerable.Empty<string>():Defined(tr,prior));
            BlockTableRecord def;BlockReference[] refs;
            Dictionary<ObjectId,ObjectId> lookup;
            if(existing==null){
                var owner=Get<BlockTableRecord>(tr,Get<Entity>(tr,ids[0]).OwnerId);
                foreach(var id in ids){
                    var e=Get<Entity>(tr,id);
                    if(e.OwnerId!=owner.ObjectId||Get<LayerTableRecord>(tr,e.LayerId).IsLocked||e is AttributeDefinition||e is AttributeReference||e is Viewport)
                        throw new InvalidOperationException("选区含锁定图层、视口、已有属性定义或不同空间的对象，已保留原图。");
                }
                def=NewDefinition(db,tr,name);lookup=CloneEntities(db,tr,ids,def,origin);
                var br=new BlockReference(origin,def.ObjectId);br.SetDatabaseDefaults(db);
                Add(tr,owner,br);refs=new[]{br};
                foreach(var id in ids){var e=Get<Entity>(tr,id);Write(e);e.Erase();}
            }else if(sync){
                def=prior;
                refs=References(tr,def);
                if(!refs.Any(br=>br.ObjectId==existing.ObjectId))throw new InvalidOperationException("图块引用列表已改变，已取消同步。");
                foreach(var br in refs){
                    var reason=Restricted(tr,br);
                    if(reason!=null)throw new InvalidOperationException("无法同步 "+br.Handle+"，"+reason+"。所有实例维持原样。");
                }
                lookup=selected.ToDictionary(v=>v.Id,v=>v.Id);
            }else{
                def=NewDefinition(db,tr,name);
                def.Units=prior.Units;def.Origin=prior.Origin;def.Explodable=prior.Explodable;def.BlockScaling=prior.BlockScaling;
                lookup=CloneEntities(db,tr,prior.Cast<ObjectId>().ToArray(),def,Point3d.Origin);
                refs=new[]{existing};
                Write(existing);existing.BlockTableRecord=def.ObjectId;
            }
            foreach(var item in selected){
                var e=Get<Entity>(tr,lookup[item.Id]);
                if(e.OwnerId!=def.ObjectId||Get<LayerTableRecord>(tr,e.LayerId).IsLocked)throw new InvalidOperationException("文字属于其他图块或图层已锁定。");
                var a=ConvertText(tr,def,e,item.Tag);
                foreach(var br in refs)AddValue(tr,br,a);
            }
            foreach(var br in refs)br.RecordGraphicsModified(true);
            return refs[0].ObjectId;
        }
        static BlockTableRecord BlockForConversion(Transaction tr,BlockReference br){
            var reason=Restricted(tr,br);if(reason!=null)throw new InvalidOperationException(reason);
            if(br.IsDynamicBlock||Rail.Sign.Metadata(br)!=null)
                throw new InvalidOperationException("该图块带动态动作或专用标识数据，直接替换文字可能破坏联动。已保留原块。");
            var def=Get<BlockTableRecord>(tr,br.BlockTableRecord);
            if(def.IsAnonymous||def.IsLayout||def.IsDependent)throw new InvalidOperationException("该块定义无法独立修改。");
            return def;
        }
        static string SuggestName(Transaction tr,Database db,string prefix){
            var table=Get<BlockTable>(tr,db.BlockTableId);
            for(int i=1;;i++){string value=prefix+"_"+i.ToString("000");if(!table.Has(value))return value;}
        }
        [CommandMethod("XYD_TEXT2ATTR",CommandFlags.UsePickSet|CommandFlags.NoBlockEditor)]
        public void TextToAttributes(){
            var db=Doc.Database;var ed=Doc.Editor;
            try{
                var ids=Preselection();
                if(ids.Length==0){
                    var pick=ed.GetSelection(new PromptSelectionOptions{MessageForAdding="\n选择文字、图形或一个已有图块"});
                    if(pick.Status!=PromptStatus.OK)return;ids=pick.Value.GetObjectIds();
                }
                ids=ids.Distinct().ToArray();
                using(var tr=db.TransactionManager.StartTransaction()){
                    var br=ids.Length==1?Get<Entity>(tr,ids[0]) as BlockReference:null;
                    var prior=br==null?null:BlockForConversion(tr,br);
                    var texts=Candidates(tr,prior==null?ids:prior.Cast<ObjectId>());
                    if(!texts.Any(t=>!t.Field))throw new InvalidOperationException("未找到可转换的单行或多行文字。已有图块请单独选择，嵌套图形和字段会保留。");
                    var existing=prior==null?new string[0]:Defined(tr,prior).ToArray();
                    var count=prior==null?0:References(tr,prior).Length;
                    var origin=prior?.Origin??texts[0].Position;
                    if(prior==null){
                        var input=ed.GetPoint(new PromptPointOptions("\n指定新块基点 <第一项文字位置>"){AllowNone=true});
                        if(input.Status==PromptStatus.OK)origin=input.Value.TransformBy(ed.CurrentUserCoordinateSystem);
                        else if(input.Status!=PromptStatus.None)return;
                    }
                    using(var f=new GridDialog("文字转属性",br==null?"选区将组成一个图块。勾选要转换的文字并填写属性名，其余图形和文字保留原样。":"默认只转换所选图块。原有属性值保持不变。","确认转换")){
                        var name=new TextBox{Text=SuggestName(tr,db,prior?.Name??"属性块"),Width=196,MaxLength=210};
                        var sync=new CheckBox{Text="同步当前图纸全部同名图块（"+count+" 个）",AutoSize=true,Visible=br!=null,Margin=new Padding(6,6,0,0)};
                        sync.CheckedChanged+=(s,e)=>name.Enabled=!sync.Checked;
                        f.Checks("转换");
                        f.Tools.Controls.AddRange(new Control[]{new Label{Text="新块名",AutoSize=true,Margin=new Padding(10,6,2,0)},name,sync});
                        f.Column("原文字",155);f.Column("属性名（可修改）",106,true);f.Column("文字样式",90);f.Column("位置 X, Y",94);
                        foreach(var t in texts){
                            var row=f.Grid.Rows[f.Grid.Rows.Add(!t.Field,t.Text,t.Field?"字段保留":t.Tag,t.Style,
                                t.Position.X.ToString("0.##")+", "+t.Position.Y.ToString("0.##"))];
                            row.Tag=t;
                            if(t.Field){row.ReadOnly=true;row.DefaultCellStyle.ForeColor=Color.Gray;}
                        }
                        LabelText current=null;
                        void Highlight(bool on){
                            if(current==null)return;
                            try{
                                if(br==null){
                                    var entity=Get<Entity>(tr,current.Id);
                                    if(on)entity.Highlight();else entity.Unhighlight();
                                }else{
                                    var path=new FullSubentityPath(new[]{br.ObjectId,current.Id},new SubentityId(SubentityType.Null,IntPtr.Zero));
                                    if(on)br.Highlight(path,false);else br.Unhighlight(path,false);
                                }
                                ed.UpdateScreen();
                            }catch(Autodesk.AutoCAD.Runtime.Exception){/* A hidden layer has no graphics to highlight. */}
                        }
                        void SelectRow(){
                            Highlight(false);current=f.Grid.CurrentRow?.Tag as LabelText;Highlight(true);
                        }
                        f.Grid.SelectionChanged+=(s,e)=>SelectRow();f.Shown+=(s,e)=>SelectRow();
                        var selected=new List<LabelText>();
                        f.ValidateInput=()=>{
                            if(!sync.Checked){
                                SymbolUtilityServices.ValidateSymbolName(name.Text.Trim(),false);
                                if(Get<BlockTable>(tr,db.BlockTableId).Has(name.Text.Trim()))return "图块名称已存在。";
                            }
                            selected.Clear();
                            foreach(var row in f.Selected){
                                var t=(LabelText)row.Tag;t.Tag=row.Cells[2].Value?.ToString();selected.Add(t);
                            }
                            if(selected.Count==0)return "请选择要转换的文字。";
                            CheckTags(selected,existing);
                            if(sync.Checked&&MessageBox.Show(f,"将修改「"+prior.Name+"」定义并同步 "+count+" 个图块，是否继续？",
                                "确认同步",MessageBoxButtons.OKCancel,MessageBoxIcon.Warning,MessageBoxDefaultButton.Button2)!=DialogResult.OK)
                                return "已暂停同步，可取消勾选或返回。";
                            return null;
                        };
                        try{if(!f.Confirm())return;}finally{Highlight(false);current=null;}
                        ConvertSelection(db,tr,ids,selected,name.Text.Trim(),origin,sync.Checked);
                        tr.Commit();Tell("已转换 "+selected.Count+" 项文字，更新 "+(sync.Checked?count:1)+" 个图块。");
                    }
                }
                ed.Regen();
            }catch(Exception e){Tell("未完成转换。"+e.Message);}
        }
    }
}
