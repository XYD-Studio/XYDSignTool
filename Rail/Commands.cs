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
        static Sign One(Drawing d,bool ordinary=false)
        {
            var opt=new PromptEntityOptions("\n选择铁路标识");
            opt.SetRejectMessage("\n请选择铁路标识图块");opt.AddAllowedClass(typeof(BlockReference),false);
            var result=Doc.Editor.GetEntity(opt);
            if(result.Status!=PromptStatus.OK)throw new OperationCanceledException();
            var br=d.Get<BlockReference>(result.ObjectId);
            return (ordinary&&!br.IsDynamicBlock?Recovery.Read(d.Tr,br):d.Load(result.ObjectId))??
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
        [CommandMethod("XYD_RAIL_FREE",CommandFlags.NoBlockEditor)]
        public void Free()=>Change(d=>{
            var lib=ReadLibrary();Plate p=null;int kind=-1;string source=null;
            while(true){
                using(var f=new FreeEditor(lib,p,kind,source)){
                    var result=Autodesk.AutoCAD.ApplicationServices.Application.ShowModalDialog(f);
                    if(f.CopyRequested){
                        p=f.Draft;
                        try{
                            var existing=One(d,true);int side=0;
                            if(existing.Screen){
                                int choice=RailDialog.Choose("仅复制静态指引，原电子屏和夹点保持不变",new[]{"左侧静态牌","右侧静态牌"});
                                if(choice<0)continue;
                                side=choice==0?-1:1;
                            }
                            if(existing.CurrentPlate==null&&(existing.Mode=="split"||existing.Mode=="round")&&
                               MessageBox.Show("自由编辑会把指引内容排入单一矩形牌面。原图分区和圆角保留在原标识上。继续复制？","复制指引",MessageBoxButtons.OKCancel)!=DialogResult.OK)continue;
                            var copy=StudioCopy.Current(d,existing,true,side);
                            if(p.Parts.Count>0&&MessageBox.Show("用所选标识替换编辑中的副本？","自由编辑",MessageBoxButtons.OKCancel)!=DialogResult.OK)continue;
                            p=copy;kind=existing.Standalone||existing.Screen?-1:existing.Kind;source=existing.Custom?.Id;
                        }catch(OperationCanceledException){}
                        catch(System.Exception ex){MessageBox.Show(ex.Message,"复制图中标识");}
                        continue;
                    }
                    if(result!=DialogResult.OK||f.Result==null)return;
                    var pt=Doc.Editor.GetPoint("\n指定标识中心点");if(pt.Status!=PromptStatus.OK)return;
                    var m=f.Result;d.CurrentFonts(m);var def=d.Prepare(new[]{m})[m.Key];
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
        [CommandMethod("XYD_RAIL_EDIT")]
        public void Edit()=>Change(d=>{
            var s=One(d,true);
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
            var ids=Pick(true);var list=new List<Sign>();int texts=0;
            foreach(var id in ids){
                Tick();
                var obj=d.Get<Entity>(id);
                if(obj is BlockReference br){
                    var s=br.IsDynamicBlock?d.Load(id):Recovery.Read(d.Tr,br);if(s==null||s.Mask==s.Full)continue;
                    var mask=s.Mask;
                    if(!RailDialog.Curve(s))throw new OperationCanceledException();
                    if(mask!=s.Mask)list.Add(s);
                }else{TextOutline.Convert(d,obj);texts++;}
            }
            d.Replace(list,Tick);
            Say("转曲完成，铁路标识 "+list.Count+" 个，普通文字 "+texts+" 个。");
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
        [CommandMethod("XYD_RAIL_OUT")]
        public void Export()=>Execute(()=>{
            var doc=Doc;
            using(var dialog=new SaveFileDialog{Title="另存全图铁路标识转曲副本",Filter="AutoCAD 2018 图形 (*.dwg)|*.dwg",
                FileName=Path.GetFileNameWithoutExtension(doc.Name)+"_铁路标识转曲.dwg",OverwritePrompt=true,RestoreDirectory=true}){
                if(dialog.ShowDialog()!=DialogResult.OK)return;
                if(Ap.DocumentManager.Cast<Document>().Any(d=>string.Equals(d.Name,dialog.FileName,StringComparison.OrdinalIgnoreCase)))
                    throw new IOException("请选择未打开的目标文件");
                int count=Delivery.Copy(doc.Database,dialog.FileName,true,Tick);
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
        static void StartTianzheng(bool freeze)=>Execute(()=>{
            if(temporary!=null)throw new InvalidOperationException("天正导出正在进行");
            if(GetModuleHandle("tch_kernal.arx")==IntPtr.Zero&&GetModuleHandle("tch.dll")==IntPtr.Zero)
                throw new InvalidOperationException("未加载天正，请在天正中启动本命令。没有生成普通另存文件。");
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
