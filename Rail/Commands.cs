using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Autodesk.AutoCAD.Runtime;
using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.EditorInput;
using Autodesk.AutoCAD.Geometry;
using Ap=Autodesk.AutoCAD.ApplicationServices.Core.Application;

namespace XYDSignTool.Rail
{
    public sealed class Commands
    {
        static Document Doc=>Ap.DocumentManager.MdiActiveDocument;
        static void Say(string s)=>Doc?.Editor.WriteMessage("\n[铁路标识] "+s);
        [DllImport("user32.dll")] static extern short GetAsyncKeyState(int key);
        [DllImport("kernel32.dll",CharSet=CharSet.Unicode)] static extern IntPtr GetModuleHandle(string name);
        static readonly Stopwatch clock=new Stopwatch();
        static int processed;
        static void Tick()
        {
            if(GetAsyncKeyState(27)<0)throw new OperationCanceledException();
            ++processed;
            if(clock.ElapsedMilliseconds<600)return;
            Say("处理中，已完成 "+processed+" 项操作。按住 Esc 可取消。");
            clock.Restart();
        }
        static void Execute(Action task)
        {
            if(Monitor.Busy)return;
            Monitor.Busy=true;
            processed=0;clock.Restart();
            try{task();}
            catch(OperationCanceledException){Say("已取消，未提交修改。");}
            catch(System.Exception ex){Say("操作未完成。"+ex.GetBaseException().Message);}
            finally{Monitor.Busy=false;clock.Stop();}
        }
        static void Change(Action<Drawing> action)
        {
            Execute(()=>{
                var db=Doc.Database;
                using(var tr=db.TransactionManager.StartTransaction()){
                    action(new Drawing(db,tr));tr.Commit();
                }
                Doc.Editor.Regen();
            });
        }
        static ObjectId[] Pick(bool text=false)
        {
            var filter=new SelectionFilter(new[]{new TypedValue(0,text?"INSERT,TEXT,MTEXT":"INSERT")});
            var set=Doc.Editor.GetSelection(new PromptSelectionOptions{MessageForAdding=text?"\n选择铁路标识或单行、多行文字":"\n选择铁路标识"},filter);
            if(set.Status!=PromptStatus.OK)throw new OperationCanceledException();
            return set.Value.GetObjectIds();
        }
        static Sign Editable(Drawing d,BlockReference br){
            if(br.IsDynamicBlock)return d.Load(br.ObjectId);
            if(Drawing.IsCoachRow(d.Get<BlockTableRecord>(br.BlockTableRecord)))
                return d.ChooseCoach(br,items=>RailDialog.Choose("车厢位置标 · 选择编组内成员（从左到右）",items));
            return Recovery.Read(d.Tr,br);
        }
        static Sign One(Drawing d,bool ordinary=false)
        {
            var opt=new PromptEntityOptions("\n选择铁路标识");
            opt.SetRejectMessage("\n请选择铁路标识图块");opt.AddAllowedClass(typeof(BlockReference),false);
            var result=Doc.Editor.GetEntity(opt);
            if(result.Status!=PromptStatus.OK)throw new OperationCanceledException();
            var br=d.Get<BlockReference>(result.ObjectId);
            return (ordinary?Editable(d,br):d.Load(result.ObjectId))??
                throw new InvalidOperationException("该块不含可恢复的铁路标识数据。");
        }
        [CommandMethod("XYD_RAIL_INSERT")]
        public void Insert()=>Change(d=>{
            var lib=ReadLibrary();
            int k=RailDialog.ChooseSign(lib);
            if(k<0)return;
            var template=k<Sign.Names.Length?lib.Templates.FirstOrDefault(t=>t.Base==k):lib.Templates[k-Sign.Names.Length];
            var s=template==null?new Sign(k):new Sign(template.Snapshot());
            d.CurrentFonts(s);
            int[] rows=null;double gap=40;
            if(s.Mode=="coach"&&!RailDialog.Coaches(s,out rows,out gap))return;
            if(rows==null&&!RailDialog.Edit(s,true,d))return;
            var pt=Doc.Editor.GetPoint("\n指定标识中心点");
            if(pt.Status!=PromptStatus.OK)return;
            if(rows!=null){
                int n=d.PlaceCoaches(s,pt.Value.TransformBy(Doc.Editor.CurrentUserCoordinateSystem),rows,gap);
                Say("已插入 "+rows.Length+" 个编组块，共 "+n+" 块车厢位置标。");return;
            }
            var id=d.Prepare(new[]{s})[s.Key];
            d.Place(s,id,pt.Value.TransformBy(Doc.Editor.CurrentUserCoordinateSystem),d.Db.CurrentSpaceId);
        });
        static StudioLibrary ReadLibrary(){
            try{return StudioLibrary.Open();}
            catch(System.Exception ex){Say("独立图库未能加载。"+ex.Message);return new StudioLibrary();}
        }
        [CommandMethod("XYD_RAIL_MAKE",CommandFlags.NoBlockEditor)]
        public void MakeLibrary()=>Execute(()=>{
            using(var f=new IntakeWindow(StudioLibrary.Open()))
                if(Autodesk.AutoCAD.ApplicationServices.Application.ShowModalDialog(f)==DialogResult.OK)Say("已保存。使用「插入标识」选择标识与状态。");
        });
        internal static Sign SelectedForFree(Drawing d,IEnumerable<ObjectId> ids){
            Sign result=null;
            foreach(var id in ids.Distinct()){
                if(!(d.Tr.GetObject(id,OpenMode.ForRead) is BlockReference br))continue;
                var sign=Editable(d,br);
                if(sign==null)continue;
                if(result!=null)throw new ArgumentException("自由编辑一次只能修改一个标识。请只选一个标识，或取消选择后新建。");
                result=sign;
            }
            return result;
        }
        internal static Sign ReadPreselection(Drawing d){
            var pick=Doc.Editor.SelectImplied();
            if(pick.Status!=PromptStatus.OK)return null;
            var ids=pick.Value.GetObjectIds();
            Doc.Editor.SetImpliedSelection(new ObjectId[0]);
            if(ids.Count(id=>d.Tr.GetObject(id,OpenMode.ForRead) is BlockReference)>1){
                Say("请指定一个要编辑的标识。");
                return One(d,true);
            }
            return SelectedForFree(d,ids);
        }
        [CommandMethod("XYD_RAIL_FREE",CommandFlags.UsePickSet|CommandFlags.NoBlockEditor)]
        public void Free()=>Change(d=>{
            Plate p=null;int kind=-1;string source=null;Sign editing=null;
            void Begin(Sign existing){
                p=StudioCopy.ForEdit(d,existing);
                editing=existing;kind=existing.Standalone?-1:existing.Kind;
                source=existing.Custom?.Id;
            }
            var selected=ReadPreselection(d);
            if(selected!=null)Begin(selected);
            var lib=StudioLibrary.Free();
            while(true){
                using(var f=new FreeEditor(lib,p,kind,source,editing)){
                    var result=Autodesk.AutoCAD.ApplicationServices.Application.ShowModalDialog(f);
                    if(f.EditRequested){
                        p=f.Draft;
                        try{
                            var existing=One(d,true);
                            if(p.Parts.Count>0&&!StudioWindow.Ask(null,"切换为编辑图中标识？当前草稿未保存的改动会丢失。"))continue;
                            Begin(existing);
                        }catch(OperationCanceledException){}
                        catch(System.Exception ex){MessageBox.Show(ex.Message,"原位编辑");}
                        continue;
                    }
                    if(f.CopyRequested){
                        p=f.Draft;
                        try{
                            var existing=One(d,true);int side=0;
                            if(existing.Screen){
                                int choice=RailDialog.Choose("仅复制静态指引，原电子屏和夹点保持不变",new[]{"左侧静态牌","右侧静态牌"});
                                if(choice<0)continue;
                                side=choice==0?-1:1;
                            }
                            if(existing.CurrentPlate==null&&existing.Mode=="round"&&
                               MessageBox.Show("自由编辑会把指引内容排入单一矩形牌面。圆角保留在原标识上。继续复制？","复制指引",MessageBoxButtons.OKCancel)!=DialogResult.OK)continue;
                            var copy=StudioCopy.Current(d,existing,true,side);
                            if(p.Parts.Count>0&&MessageBox.Show("用所选标识替换编辑中的副本？","自由编辑",MessageBoxButtons.OKCancel)!=DialogResult.OK)continue;
                            p=copy;kind=existing.Standalone||existing.Screen?-1:existing.Kind;source=existing.Custom?.Id;
                        }catch(OperationCanceledException){}
                        catch(System.Exception ex){MessageBox.Show(ex.Message,"复制图中标识");}
                        continue;
                    }
                    if(result!=DialogResult.OK||f.Result==null)return;
                    if(editing!=null){
                        var updated=editing.ApplyFree(f.Result.CurrentPlate);
                        updated.Tint=f.Result.Tint;updated.Wipe=f.Result.Wipe;
                        d.IsolateCoach(updated);d.Replace(new[]{updated});Say("已原位更新所选标识。");return;
                    }
                    var pt=Doc.Editor.GetPoint("\n指定标识中心点");if(pt.Status!=PromptStatus.OK)return;
                    var m=f.Result;var def=d.Prepare(new[]{m})[m.Key];
                    d.Place(m,def,pt.Value.TransformBy(Doc.Editor.CurrentUserCoordinateSystem),d.Db.CurrentSpaceId);
                    return;
                }
            }
        });
        [CommandMethod("XYD_RAIL_LIBRARY")]
        public void Library()=>Change(d=>{
            var pt=Doc.Editor.GetPoint("\n指定全套标识左上第一块的中心点（八列排列）");
            if(pt.Status!=PromptStatus.OK)return;
            int n=d.PlaceLibrary(pt.Value.TransformBy(Doc.Editor.CurrentUserCoordinateSystem),Tick);
            Say("已插入 "+Sign.Names.Length+" 种标识，共 "+n+" 个示例。");
        });
        [CommandMethod("XYD_RAIL_EDIT",CommandFlags.UsePickSet|CommandFlags.NoBlockEditor)]
        public void Edit()=>Change(d=>{
            var s=ReadPreselection(d)??One(d,true);
            if(!s.Ordinary&&!s.Previous&&!s.OldGuide){
                var next=ReadLibrary().Templates.FirstOrDefault(t=>s.Custom==null?t.Base==s.Kind:t.Id==s.Custom.Id&&t.Version>s.Custom.Version);
                if(next!=null){
                    var lost=s.Fields.Where(p=>!next.Plates.Any(page=>page.Parts.Any(q=>q.Id==p.Id&&q.IsText)))
                        .Select(p=>s.Pages[s.Page(s.Index(p))]+"  /  "+p.Label+"  "+s.Text[s.Index(p)]).ToList();
                    if(MessageBox.Show("图库有新版「"+next.Name+"」，共 "+(next.Offset+next.Plates.Count)+" 个状态。"+
                        (lost.Count>0?"\n升级后不再保留下列 "+lost.Count+" 个文字字段\n"+string.Join("\n",lost.Take(8))+(lost.Count>8?"\n…":""):"")+
                        "\n仅升级所选标识？选否继续编辑原版本。","图稿更新",MessageBoxButtons.YesNo,MessageBoxIcon.Question,MessageBoxDefaultButton.Button2)==DialogResult.Yes)
                        s=s.Upgrade(next.Snapshot());
                }
            }
            if(!RailDialog.Edit(s,false,d))return;
            d.IsolateCoach(s);
            var br=d.Get<BlockReference>(s.Id);
            if(s.Ordinary||s.Legacy||s.Key!=Sign.Read(br).Key||
               Sign.Metadata(d.Get<BlockTableRecord>(br.DynamicBlockTableRecord))!=s.Signature)
                d.Replace(new[]{s});
            else {Drawing.Write(br);s.Parameters(br,true);s.Update(d.Tr,br);}
        });
        [CommandMethod("XYD_RAIL_REFRESH")]
        public void Refresh()=>Change(d=>d.Refresh(d.All().ToList(),true));
        [CommandMethod("XYD_RAIL_FONT",CommandFlags.UsePickSet)]
        public void Font()=>Change(d=>{
            int scope=RailDialog.Choose("标识字体 · 修改范围",new[]{"单个标识","框选标识","全图标识（模型与全部布局）"});
            if(scope<0)return;
            var targets=new List<Sign>();
            if(scope==0)targets.Add(One(d));
            else foreach(var id in scope==1?Pick():d.All().ToArray()){
                Tick();
                var s=d.Load(id,false);
                if(s!=null&&s.Mask!=s.Full)targets.Add(s);
            }
            if(scope!=2&&(targets.Count==0||targets[0].Mask==targets[0].Full)){
                Say("所选对象中没有可编辑的铁路标识文字。");return;
            }
            var font=scope==0?targets[0]:new Sign(0);
            if(scope!=0)d.CurrentFonts(font);
            if(!RailDialog.Fonts(font,targets,scope,out string cn,out string en,out string source))
                throw new OperationCanceledException();
            bool remember=scope==2&&source==null;
            var work=targets.Select(s=>d.Load(s.Id));
            int n=d.ApplyFonts(work,cn,en,source,remember,Tick);
            Say("已更新 "+n+" 个标识。"+(remember?"后续插入沿用本次统一的字体。":""));
        });
        static void Background(bool all,bool add,bool wipe=false)
        {
            Change(d=>{
                var list=new List<Sign>();
                var ids=all?d.All().ToArray():d.SelectedRows(Pick(),wipe,add).ToArray();
                foreach(var id in ids){
                    Tick();
                    var s=Sign.Read(d.Get<BlockReference>(id));
                    if(s==null||!s.Legacy&&(wipe?s.Wipe:s.Tint)==add)continue;
                    s=d.Load(id);
                    s.CorrectCaptions();
                    if(wipe)s.Wipe=add;else s.Tint=add;
                    list.Add(s);
                }
                d.Replace(list,Tick);Say("已"+(add?"添加":"移除")+(wipe?"遮罩":"底色")+"，共 "+list.Count+" 个标识。");
            });
        }
        [CommandMethod("XYD_RAIL_WIPE",CommandFlags.UsePickSet)]
        public void Wipe()=>Background(false,true,true);
        [CommandMethod("XYD_RAIL_NOWIPE",CommandFlags.UsePickSet)]
        public void Unmask()=>Background(false,false,true);
        [CommandMethod("XYD_RAIL_WIPEALL")]
        public void WipeAll()=>Background(true,true,true);
        [CommandMethod("XYD_RAIL_NOWIPEALL")]
        public void UnmaskAll()=>Background(true,false,true);
        [CommandMethod("XYD_RAIL_BG",CommandFlags.UsePickSet)]
        public void Add()=>Background(false,true);
        [CommandMethod("XYD_RAIL_NOBG",CommandFlags.UsePickSet)]
        public void Remove()=>Background(false,false);
        [CommandMethod("XYD_RAIL_BGALL")]
        public void AddAll()=>Background(true,true);
        [CommandMethod("XYD_RAIL_NOBGALL")]
        public void RemoveAll()=>Background(true,false);
        [CommandMethod("XYD_RAIL_CURVE",CommandFlags.UsePickSet)]
        public void Curve()=>Change(d=>{
            var ids=Pick(true);var list=new List<Sign>();var words=new List<Entity>();
            foreach(var id in ids){
                var entity=d.Get<Entity>(id);
                if(!(entity is BlockReference))words.Add(entity);
            }
            bool edges=false;
            if(words.Count>0){
                var prompt=new PromptKeywordOptions("\n普通文字转曲是否添加独立边线？");
                prompt.Keywords.Add("Yes","Y","添加边线(Y)");
                prompt.Keywords.Add("No","N","仅填充(N)");
                prompt.Keywords.Default="No";prompt.AllowNone=true;
                var answer=Doc.Editor.GetKeywords(prompt);
                if(answer.Status==PromptStatus.Cancel||answer.Status==PromptStatus.Error)throw new OperationCanceledException();
                edges=answer.StringResult=="Yes";
            }
            bool batch=ids.Length-words.Count>1;
            foreach(var id in ids){
                Tick();
                var obj=d.Get<Entity>(id);
                if(obj is BlockReference br){
                    var s=br.IsDynamicBlock?d.Load(id):Recovery.Read(d.Tr,br);if(s==null||s.Mask==s.Full)continue;
                    var mask=s.Mask;
                    if(batch)s.Mask=s.Full;
                    else if(!RailDialog.Curve(s))throw new OperationCanceledException();
                    if(mask!=s.Mask)list.Add(s);
                }else TextOutline.Convert(d,obj,edges);
            }
            d.Replace(list,Tick);
            Say("转曲完成，铁路标识 "+list.Count+" 个，普通文字 "+words.Count+" 个。");
        });
        [CommandMethod("XYD_RAIL_RESTORE",CommandFlags.UsePickSet)]
        public void Restore()=>Change(d=>{
            var list=new List<Sign>();
            foreach(var id in Pick()){
                Tick();
                var br=d.Get<BlockReference>(id);
                var s=br.IsDynamicBlock?d.Load(id):Recovery.Read(d.Tr,br);
                if(s==null||!s.EditableSlots.Any(s.Outlined))continue;
                s.Restore();list.Add(s);
            }
            d.Replace(list,Tick);
            Say("已恢复 "+list.Count+" 个铁路标识的文字。仅支持带有原文的标识，固定图形保持原样。");
        });
        internal static string ChooseExport(){
            var opt=new PromptKeywordOptions("\n选择转曲导出方式");
            opt.Keywords.Add("C","C","转曲另存(C)");
            opt.Keywords.Add("T","T","转曲+天正导出(T)");
            opt.Keywords.Add("F","F","最终态另存(F)");
            opt.Keywords.Add("B","B","最终态+天正导出(B)");
            opt.Keywords.Default="C";opt.AllowNone=true;
            var a=Doc.Editor.GetKeywords(opt);
            if(a.Status==PromptStatus.None)return "C";
            return a.Status==PromptStatus.OK?a.StringResult:null;
        }
        [CommandMethod("XYD_RAIL_EXPORT")]
        public static void ExportMenu(){
            // Prompt in the document context. Only the Tianzheng commands switch documents.
            var choice=ChooseExport();
            switch(choice){
                case "C":SaveCopy(false);break;
                case "F":SaveCopy(true);break;
                case "B":case "T":
                    if(!TianLoaded){Say(TianRequired);return;}
                    Doc.SendStringToExecute(choice=="B"?"XYD_RAIL_FINALT3\n":"XYD_RAIL_T3\n",true,false,false);
                    break;
            }
        }
        [CommandMethod("XYD_RAIL_OUT")]
        public void Export()=>SaveCopy(false);
        [CommandMethod("XYD_RAIL_FINAL")]
        public void FinalCopy()=>SaveCopy(true);
        static void SaveCopy(bool freeze)=>Execute(()=>{
            var doc=Doc;
            using(var dialog=new SaveFileDialog{Title=freeze?"另存当前可见状态的转曲普通块":"另存全图铁路标识转曲副本",Filter="AutoCAD 2018 图形 (*.dwg)|*.dwg",
                FileName=Path.GetFileNameWithoutExtension(doc.Name)+(freeze?"_铁路标识最终态.dwg":"_铁路标识转曲.dwg"),OverwritePrompt=true,RestoreDirectory=true}){
                if(dialog.ShowDialog()!=DialogResult.OK)return;
                if(Ap.DocumentManager.Cast<Document>().Any(d=>string.Equals(d.Name,dialog.FileName,StringComparison.OrdinalIgnoreCase)))
                    throw new IOException("请选择未打开的目标文件");
                int count=Delivery.Copy(doc.Database,dialog.FileName,true,Tick,null,freeze);
                Say("副本已保存并重新打开核查，共 "+count+" 个标识。"+dialog.FileName);
            }
        });

        static Document source,temporary;
        static string scratch,exported;
        static int expected,expectedRecords;
        static DateTime invoked;
        static bool started,finalState;
        [CommandMethod("XYD_RAIL_FINALT3",CommandFlags.Session)]
        public static void FinalTianzheng()=>StartTianzheng(true);
        [CommandMethod("XYD_RAIL_T3",CommandFlags.Session)]
        public static void Tianzheng()=>StartTianzheng(false);
        const string TianRequired="未加载天正，请在天正中启动本命令。没有生成普通另存文件。";
        static bool TianLoaded=>GetModuleHandle("tch_kernal.arx")!=IntPtr.Zero||GetModuleHandle("tch.dll")!=IntPtr.Zero;
        static void StartTianzheng(bool freeze)=>Execute(()=>{
            if(temporary!=null)throw new InvalidOperationException("天正导出正在进行");
            if(!TianLoaded)throw new InvalidOperationException(TianRequired);
            source=Doc;
            finalState=freeze;
            var parent=Path.IsPathRooted(source.Name)?Path.GetDirectoryName(source.Name):null;
            string folder=Path.Combine(Path.GetTempPath(),"XYD_T3_"+Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);
            scratch=Path.Combine(folder,Path.GetFileNameWithoutExtension(source.Name)+(freeze?"_标识最终状态.dwg":"_铁路标识转曲.dwg"));
            try{
                using(source.LockDocument())expected=Delivery.Copy(source.Database,scratch,true,Tick,null,freeze,n=>expectedRecords=n);
                temporary=Ap.DocumentManager.Open(scratch,false);
                Ap.DocumentManager.MdiActiveDocument=temporary;
                started=false;exported=null;invoked=DateTime.UtcNow;
                temporary.CommandWillStart+=TStarted;
                temporary.CommandFailed+=TFailed;
                temporary.CommandCancelled+=TFailed;
                temporary.CommandEnded+=TEnded;
                Say("请选择交付目录，沿用天正预选的版本和绑定设置。请勿覆盖原图。"+(parent==null?"":" 原图目录为 "+parent));
                temporary.SendStringToExecute("TSaveAs\nXYD_RAIL_RETURN\n",true,false,false);
            }catch{Finish();throw;}
        });
        static bool IsT(CommandEventArgs e)=>string.Equals(e.GlobalCommandName,"TSaveAs",StringComparison.OrdinalIgnoreCase)||
            string.Equals(e.GlobalCommandName,"ZTDC",StringComparison.OrdinalIgnoreCase);
        static void TStarted(object sender,CommandEventArgs e){if(IsT(e))started=true;}
        static void TFailed(object sender,CommandEventArgs e){if(IsT(e)){started=false;Ap.Idle+=ReturnOnIdle;}}
        static void TEnded(object sender,CommandEventArgs e)
        {
            if(!IsT(e))return;
            Ap.Idle+=ReturnOnIdle;
            try{
                // T30 writes the final DWG path to the command line after a successful TSaveAs.
                string prompt=Convert.ToString(Ap.GetSystemVariable("LASTPROMPT"));
                var path=System.Text.RegularExpressions.Regex.Match(prompt??"", @"[A-Za-z]:[\\/][^\r\n""]+\.dwg\s*$",
                    System.Text.RegularExpressions.RegexOptions.IgnoreCase);
                if(path.Success)exported=path.Value.TrimEnd();
            }catch(Autodesk.AutoCAD.Runtime.Exception){}
        }
        static void ReturnOnIdle(object sender,EventArgs e)
        {
            if(Doc!=null&&!Doc.Editor.IsQuiescent)return;
            Ap.Idle-=ReturnOnIdle;Finish();
        }
        [CommandMethod("XYD_RAIL_RETURN",CommandFlags.Session)]
        public static void Finish()
        {
            if(source==null)return;
            var docs=Ap.DocumentManager;
            Ap.Idle-=ReturnOnIdle;
            try{
                if(docs.Cast<Document>().Contains(source))docs.MdiActiveDocument=source;
                if(temporary!=null&&docs.Cast<Document>().Contains(temporary)){
                    temporary.CommandWillStart-=TStarted;temporary.CommandFailed-=TFailed;
                    temporary.CommandCancelled-=TFailed;temporary.CommandEnded-=TEnded;
                    if(string.Equals(temporary.Name,scratch,StringComparison.OrdinalIgnoreCase))temporary.CloseAndDiscard();
                }
                if(File.Exists(scratch))File.Delete(scratch);
                string folder=Path.GetDirectoryName(scratch);
                if(Directory.Exists(folder)&&!File.Exists(exported))
                    exported=Directory.EnumerateFiles(folder,"*.dwg").FirstOrDefault();
                if(Directory.Exists(folder)&&!Directory.EnumerateFileSystemEntries(folder).Any())Directory.Delete(folder);
                if(started&&File.Exists(exported)&&File.GetLastWriteTimeUtc(exported)>=invoked.AddSeconds(-2)&&
                   !string.Equals(exported,source.Name,StringComparison.OrdinalIgnoreCase)){
                    try{
                        if(finalState)FinalState.Verify(exported,expected,expectedRecords);else Delivery.Verify(exported,expected);
                        Say((finalState?"天正输出已核查普通块与转曲结果。":"天正输出已核查动态定义和状态数量。")+exported);
                        if(string.Equals(Path.GetDirectoryName(exported),folder,StringComparison.OrdinalIgnoreCase))
                            Say("文件位于临时目录，请及时移到交付目录。");
                    }catch(System.Exception ex){Say("天正文件未通过复核，请勿交付。"+exported+" "+ex.Message);}
                }else Say("未能自动确认天正输出。若另选了目录，请复核所选文件。");
            }catch(System.Exception ex){Say("请检查临时副本。"+ex.Message);}
            finally{source=temporary=null;scratch=null;started=false;}
        }
    }
}
