using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;

namespace XYDSignTool.CdrImport
{
    // Only this adapter touches VGCore. All calls stay on one STA, and the result
    // contains no COM objects. No Corel installation is required to load the plugin.
    internal sealed class CorelReader
    {
        private readonly Artwork art = new Artwork();
        private readonly CancellationToken cancel;
        private readonly Action<string> status;
        private MethodInfo bulk;
        private bool queryLabels=true;
        private FieldInfo x,y,kind,flags;
        // Keep a single large page in memory. Its immutable paths can be shared by
        // multiple imports; font choices, scaling and selection belong to the dialog.
        private static readonly object cacheLock=new object();
        private static string savedKey;
        private static Artwork savedPage;
        private static string Key(FileInfo info,int page) =>
            info.FullName+"|"+info.LastWriteTimeUtc.Ticks+"|"+info.Length+"|"+page;

        internal CorelReader(CancellationToken cancel, Action<string> status)
        {
            this.cancel=cancel;
            this.status=status;
        }

        internal Artwork Read(string source, int pageNumber)
        {
            cancel.ThrowIfCancellationRequested();
            var input=new FileInfo(source);
            string key=Key(input,pageNumber);
            lock(cacheLock)
                if(savedKey==key && savedPage!=null) return savedPage;
            var type=Type.GetTypeFromProgID("CorelDRAW.Application");
            if (type==null) throw new InvalidOperationException("未找到 CorelDRAW。请安装并启动一次 CorelDRAW 后重试。");
            // Corel opens files under %TEMP% as unnamed recovered drawings.
            string folder=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"XYDSignTool","CdrCopies");
            Directory.CreateDirectory(folder);
            string file=Path.Combine(folder,"XYD_"+Guid.NewGuid().ToString("N")+".cdr");
            File.Copy(source,file,false);
            dynamic doc=null, previous=null, app=null;
            bool owned=false;
            try
            {
                File.SetAttributes(file,FileAttributes.Normal);
                status("正在连接 CorelDRAW…");
                app=Activator.CreateInstance(type);
                if (app.Documents.Count>0) previous=app.ActiveDocument;
                cancel.ThrowIfCancellationRequested();
                status("正在打开文件副本，首次启动可能需要稍候…");
                doc=app.OpenDocument(file);
                if (doc==null || !SameDocument(doc,file)) throw new InvalidOperationException("无法确认临时副本，已停止读取。");
                owned=true;
                cancel.ThrowIfCancellationRequested();
                doc.Unit=3; // cdrMillimeter
                art.Count=doc.Pages.Count;
                art.Page=pageNumber;
                dynamic page=doc.Pages[pageNumber];
                page.Activate();
                BindCurveReader((string)app.ProgramPath);
                // Avoid thousands of interprocess property calls. FindShapes also
                // counts the contents of a single very large top-level group.
                int count=page.Shapes.Count;
                if(count<120)
                {
                    try { count=page.Shapes.FindShapes("",0,true,"").Count; }
                    catch(COMException) { }
                }
                if(count>=120 && bulk!=null)
                {
                    try
                    {
                        var result=ReadVectors(app,doc,page,file);
                        cancel.ThrowIfCancellationRequested();
                        input.Refresh();
                        if(input.Exists && Key(input,pageNumber)==key)
                            lock(cacheLock) { savedKey=key; savedPage=result; }
                        return result;
                    }
                    catch(Exception ex) when(ex is COMException || ex is TargetInvocationException ||
                        ex is FormatException || ex is InvalidDataException || ex is NotSupportedException ||
                        ex is Microsoft.CSharp.RuntimeBinder.RuntimeBinderException || ex is System.Xml.XmlException)
                    {
                        string reason=ex.GetBaseException().Message;
                        art.Warn("快速读取不可用，已改用逐项读取（"+reason+"）");
                        status("正在切换到逐项读取… "+reason);
                    }
                }
                ReadList(page.Shapes,0,true,255,255);
                cancel.ThrowIfCancellationRequested();
                return art;
            }
            finally
            {
                bool restore=false;
                try
                {
                    if (owned && SameDocument(doc,file))
                    {
                        restore=SameDocument(app.ActiveDocument,file);
                        doc.Dirty=false;
                        doc.Close();
                    }
                }
                finally
                {
                    try { if (restore && previous!=null) previous.Activate(); } catch (COMException) { }
                    try { File.Delete(file); } catch (IOException) { } catch (UnauthorizedAccessException) { }
                }
            }
        }

        private Artwork ReadVectors(dynamic app,dynamic doc,dynamic page,string file)
        {
            var result=new Artwork{Page=art.Page,Count=art.Count,Fast=true};
            var labels=new Dictionary<string,LabelData>();
            var prefix="XYDtext"+Guid.NewGuid().ToString("N").Substring(0,8);
            dynamic texts=page.Shapes.FindShapes("",6,true,"");
            int n=texts.Count,index=0;
            foreach(dynamic shape in texts)
            {
                cancel.ThrowIfCancellationRequested();
                if(index%10==0) status("快速读取文字　"+(index+1)+" / "+n);
                string id=prefix+(++index).ToString("D6");
                var label=ReadLabel(shape,result);
                if(string.IsNullOrWhiteSpace(label.Value)) continue;
                labels[id]=label;
                // Tag only the verified working copy. The first outlined glyph will
                // carry this ID, even for fonts that cannot be embedded as SVG text.
                shape.Name=id;
            }
            string folder=Path.ChangeExtension(file,"vectors");
            Directory.CreateDirectory(folder);
            try
            {
                cancel.ThrowIfCancellationRequested();
                status("正在整页提取矢量图形…");
                string svg=Path.Combine(folder,"page.svg");
                var lib=bulk.DeclaringType.Assembly;
                var method=lib.GetType("Corel.Interop.VGCore.IVGDocument",true).GetMethod("ExportEx");
                var args=method.GetParameters();
                object options=app.CreateStructExportOptions();
                dynamic filter=method.Invoke((object)doc,new object[]{svg,Enum.ToObject(args[1].ParameterType,1345),
                    Enum.ToObject(args[2].ParameterType,1),options,null});
                filter.TextAsCurves=true;
                filter.Finish();
                cancel.ThrowIfCancellationRequested();
                status("正在建立预览和可编辑文字…");
                new VectorPage(result,labels,cancel).Read(svg,(double)page.SizeWidth,(double)page.SizeHeight);
                return result;
            }
            finally
            {
                // The directory is unique to this copy and may include image sidecars.
                try { Directory.Delete(folder,true); } catch(IOException) { } catch(UnauthorizedAccessException) { }
            }
        }

        private LabelData ReadLabel(dynamic shape,Artwork result)
        {
            LabelData label=null;
            int alignment=0;
            if(queryLabels)
            {
                // Evaluate a constant expression inside Corel. No input text is executed.
                // Run content comes last so embedded punctuation cannot shift the fields.
                const string query="'' + @com.text.story.size + '|XYD|' + @com.rotationangle + '|XYD|' + "+
                    "@com.text.story.bold + '|XYD|' + @com.text.story.italic + '|XYD|' + @com.text.type + "+
                    "'|XYD|' + @com.text.story.alignment + '|XYD|' + @com.text.story.font + '|XYD|' + @com.text.story.text";
                try
                {
                    string raw=shape.Evaluate(query);
                    var fields=raw.Split(new[]{"|XYD|"},8,StringSplitOptions.None);
                    if(fields.Length==8)
                    {
                        double Numeric(string field)=>double.Parse(field.Replace(',','.'),System.Globalization.CultureInfo.InvariantCulture);
                        alignment=int.Parse(fields[5],System.Globalization.CultureInfo.InvariantCulture);
                        label=new LabelData { Height=Numeric(fields[0])*25.4/72,Angle=Numeric(fields[1])*Math.PI/180,
                            Bold=bool.Parse(fields[2]),Italic=bool.Parse(fields[3]),Paragraph=fields[4]=="1",
                            Font=fields[6],Value=fields[7] };
                    }
                }
                catch(Exception ex) when(ex is COMException || ex is FormatException || ex is Microsoft.CSharp.RuntimeBinder.RuntimeBinderException)
                { queryLabels=false; }
            }
            if(label==null)
            {
                dynamic text=shape.Text,story=text.Story;
                label=new LabelData { Value=story.Text,Font=story.Font,Height=(double)story.Size*25.4/72,
                    Bold=story.Bold,Italic=story.Italic,Angle=(double)shape.RotationAngle*Math.PI/180,Paragraph=text.Type==1 };
                try { alignment=(int)story.Alignment; }
                catch(Exception ex) when (OptionalTextProperty(ex)) { result.Warn("文字对齐信息不可用，按左对齐处理"); }
            }
            label.Value=(label.Value??"").Replace("\r\n","\n").Replace('\r','\n').TrimEnd('\n','\v');
            ReadAlignment(shape,label,alignment,result);
            label.Value=label.Value.Replace('\v','\n');
            label.Paragraph|=label.Value.Contains("\n") || label.NeedsParagraphCodes;
            if(string.IsNullOrWhiteSpace(label.Font)){label.Font="宋体";result.Warn("混合字体需复核");}
            return label;
        }

        private void ReadAlignment(dynamic shape,LabelData label,int alignment,Artwork result)
        {
            // Artistic text has no paragraph frame. Keep its alignment in the
            // single Evaluate call, including when reading hundreds of labels.
            if (label.Paragraph)
            {
                try
                {
                    dynamic text=shape.Text,frame=text.Frame;
                    int vertical=frame.VerticalAlignment;
                    label.Vertical=vertical==1 ? LabelVertical.Middle : vertical==2 ? LabelVertical.Bottom : LabelVertical.Top;
                    if(vertical==3) result.Warn("段落垂直分散对齐按顶部对齐处理");
                    // Multicolumn can be true even for a frame with one column.
                    if (frame.ColumnCount==1)
                    {
                        label.FrameCenter=new V(shape.CenterX,shape.CenterY);
                        label.FrameLines=text.Story.Lines.Count;
                        label.FrameWidth=frame.ColumnWidth[1];
                    }
                    else result.Warn("多栏段落按单栏处理");
                }
                catch(Exception ex) when (OptionalTextProperty(ex)) { result.Warn("段落框信息不完整，按字形定位"); }
            }
            if(alignment==6) // cdrMixedAlignment
            {
                try
                {
                    dynamic paragraphs=shape.Text.Story.Paragraphs;
                    var lines=new List<LabelAlignment>();
                    int index=0;
                    foreach(string paragraph in label.Value.Split('\n'))
                    {
                        cancel.ThrowIfCancellationRequested();
                        var mode=Alignment((int)paragraphs[++index].Alignment);
                        lines.Add(mode);
                        foreach(char c in paragraph) if(c=='\v') lines.Add(mode);
                    }
                    label.LineAlignments=lines.ToArray();
                    label.Alignment=lines[0];
                }
                catch(Exception ex) when (OptionalTextProperty(ex)) { result.Warn("混合段落对齐读取失败，按左对齐处理"); }
            }
            else label.Alignment=Alignment(alignment);
        }

        private static bool OptionalTextProperty(Exception ex) => ex is COMException ||
            ex is Microsoft.CSharp.RuntimeBinder.RuntimeBinderException;

        private static LabelAlignment Alignment(int corel)
        {
            // VGCore cdrAlignment. cdrNoAlignment (0) lays out like cdrLeftAlignment (1).
            switch(corel)
            {
                case 2: return LabelAlignment.Right;
                case 3: return LabelAlignment.Center;
                case 4: return LabelAlignment.Justify;
                case 5: return LabelAlignment.Distribute;
                default: return LabelAlignment.Left;
            }
        }

        private static bool SameDocument(dynamic doc,string file) =>
            doc!=null && string.Equals((string)doc.FullFileName,file,StringComparison.OrdinalIgnoreCase);

        private void BindCurveReader(string folder)
        {
            // GetCurveInfo returns a SAFEARRAY of records. The CLR needs the installed
            // interop assembly to unmarshal them. Older installations use Segments.
            string path=Path.Combine(folder,"Assemblies","Corel.Interop.VGCore.dll");
            if (!File.Exists(path)) return;
            try
            {
                var lib=Assembly.LoadFrom(path);
                var element=lib.GetType("Corel.Interop.VGCore.CurveElement",true);
                x=element.GetField("PositionX"); y=element.GetField("PositionY");
                kind=element.GetField("ElementType"); flags=element.GetField("Flags");
                if (x!=null && y!=null && kind!=null && flags!=null)
                    bulk=lib.GetType("Corel.Interop.VGCore.IVGCurve",true).GetMethod("GetCurveInfo");
            }
            catch (Exception) { bulk=null; }
        }

        private List<Contour> Curves(dynamic curve)
        {
            var result=new List<Contour>();
            if (curve==null) return result;
            if (bulk!=null)
            {
                try
                {
                    Contour path=null;
                    V a=default(V),b=default(V);
                    int controls=0;
                    foreach (object element in (Array)bulk.Invoke((object)curve,null))
                    {
                        V p=new V((double)x.GetValue(element),(double)y.GetValue(element));
                        switch (Convert.ToInt32(kind.GetValue(element)))
                        {
                            case 0:
                                path=new Contour { Start=p,Closed=((byte)flags.GetValue(element)&8)!=0 };
                                result.Add(path); controls=0; break;
                            case 1: path.Edges.Add(new Edge(p)); break;
                            case 3: if (controls++==0) a=p; else b=p; break;
                            case 2:
                                if (controls!=2) throw new InvalidDataException();
                                path.Edges.Add(new Edge(a,b,p)); controls=0; break;
                            default: throw new InvalidDataException();
                        }
                    }
                    return result;
                }
                catch (Exception) { bulk=null; result.Clear(); }
            }
            dynamic subs=curve.SubPaths;
            int n=subs.Count;
            for (int i=1;i<=n;i++)
            {
                dynamic sub=subs[i], segments=sub.Segments;
                var path=new Contour { Closed=sub.Closed };
                int count=segments.Count;
                for (int j=1;j<=count;j++)
                {
                    cancel.ThrowIfCancellationRequested();
                    dynamic seg=segments[j];
                    if (j==1) path.Start=Node(seg.StartNode);
                    V end=Node(seg.EndNode);
                    path.Edges.Add(seg.Type==0 ? new Edge(end) :
                        new Edge(new V(seg.StartingControlPointX,seg.StartingControlPointY),
                                 new V(seg.EndingControlPointX,seg.EndingControlPointY),end));
                }
                result.Add(path);
            }
            return result;
        }

        private static V Node(dynamic p) => new V(p.PositionX,p.PositionY);

        // Mixed paragraphs can convert to a group of curves. Keep their outlines
        // together so the ink, not the empty part of the frame, sets the text size.
        private void TextOutlines(dynamic shape,List<Contour> paths)
        {
            cancel.ThrowIfCancellationRequested();
            dynamic curve=shape.DisplayCurve;
            if (curve!=null) paths.AddRange(Curves(curve));
            else if (shape.Type==7)
                foreach(dynamic child in shape.Shapes) TextOutlines(child,paths);
        }

        private void ReadList(dynamic shapes,int group,bool top,int fillAlpha,int strokeAlpha)
        {
            // Snapshot the z order before duplicates, text conversion or symbol expansion.
            int n=shapes.Count;
            var list=new object[n];
            for (int i=0;i<n;i++)
            {
                cancel.ThrowIfCancellationRequested();
                list[i]=shapes[n-i];
            }
            for (int i=0;i<n;i++)
            {
                cancel.ThrowIfCancellationRequested();
                if (top) status("读取第 "+art.Page+" 页　"+(i+1)+" / "+n);
                try { ReadShape(list[i],group,n-i,fillAlpha,strokeAlpha); }
                catch (COMException e) when (e.ErrorCode!=unchecked((int)0x80010108) && e.ErrorCode!=unchecked((int)0x80010001))
                { art.Warn("跳过无法读取的对象 ("+e.ErrorCode.ToString("X")+")"); }
            }
        }

        private void ReadShape(dynamic s,int group,int index,int fillAlpha,int strokeAlpha)
        {
            int type=s.Type;
            if (type==0 || type==9 || !s.Visible || !s.Layer.Visible) return;
            if (type==5 || type==16 || type==11)
            {
                art.Warn(type==5?"跳过位图":type==16?"跳过阴影":"跳过立体效果");
                return;
            }
            ApplyTransparency(s,ref fillAlpha,ref strokeAlpha);
            if (type==7 || type==23)
            {
                dynamic children = type==7 ? s.Shapes : s.Duplicate(0d,0d).Symbol.RevertToShapes();
                ReadList(children,group==0?index:group,false,fillAlpha,strokeAlpha);
                return;
            }
            var item=new Item { Group=group };
            double l=0,b=0,w=0,h=0;
            s.GetBoundingBox(ref l,ref b,ref w,ref h,true);
            item.Bounds=new Box(new V(l,b),new V(l+w,b+h));
            if (type==6)
            {
                item.Text=ReadLabel(s,art);
                if(string.IsNullOrWhiteSpace(item.Text.Value)) return;
            }
            if (!(type<=4 || type==6 || type==14 || type==19 || type==20 || type==21 || type==26))
            { art.Warn("跳过特殊效果或对象"); return; }

            dynamic fill=s.Fill;
            int fillType=fill.Type;
            if (fillType==1) item.Fill=Rgb(fill.UniformColor,fillAlpha);
            else if (fillType!=0)
            {
                item.Fill=Color.FromArgb(fillAlpha,128,128,128);
                if (fillType==2)
                {
                    dynamic gradient=fill.Fountain;
                    Color a=Rgb(gradient.StartColor,fillAlpha), z=Rgb(gradient.EndColor,fillAlpha);
                    item.Fill=Color.FromArgb(fillAlpha,(a.R+z.R)/2,(a.G+z.G)/2,(a.B+z.B)/2);
                }
                art.Warn(fillType==2?"渐变取近似纯色":"特殊填充取灰色");
            }
            dynamic outline=s.Outline;
            Item extra=null;
            if (outline.Type!=0)
            {
                item.Width=Math.Max(0d,(double)outline.Width);
                item.Stroke=Rgb(outline.Color,strokeAlpha);
                bool special=outline.StartArrow.Index!=0 || outline.EndArrow.Index!=0 || outline.NibStretch!=100;
                try { special |= outline.Style.DashCount>0; }
                catch (COMException) { }
                try { special |= outline.VariableWidthNodes.Count>0; }
                catch (COMException) { }
                catch (Microsoft.CSharp.RuntimeBinder.RuntimeBinderException) { } // older CorelDRAW
                if (special && type!=6)
                {
                    try
                    {
                        dynamic expanded=s.Duplicate(0d,0d).Outline.ConvertToObject();
                        List<Contour> paths=Curves(expanded.DisplayCurve);
                        if (paths.Count>0)
                        {
                            extra=new Item { Paths=paths, Group=group, Fill=item.Stroke, Bounds=item.Bounds };
                            item.Stroke=Color.Empty; item.Width=0;
                        }
                        else art.Warn("特殊描边按等宽处理");
                    }
                    catch (COMException) { art.Warn("特殊描边按等宽处理"); }
                }
            }
            if (!item.Stroke.IsEmpty || !item.Fill.IsEmpty || extra==null)
            {
                dynamic curve=type==6 ? null : s.DisplayCurve;
                if (curve==null)
                {
                    dynamic shape=s.Duplicate(0d,0d);
                    shape.ConvertToCurves();
                    if (type==6) TextOutlines(shape,item.Paths);
                    else curve=shape.DisplayCurve;
                }
                if (curve!=null) item.Paths=Curves(curve);
                item.Paths.RemoveAll(p=>p.Edges.Count==0);
                if (item.Text?.FrameWidth>0 && item.Paths.Count>0)
                {
                    var ink=Box.Around(item.Paths.SelectMany(p=>p.Preview));
                    var pad=new V(item.Width*.5,item.Width*.5);
                    item.Bounds=new Box(ink.Min-pad,ink.Max+pad);
                }
                if (item.Paths.Count>0 || item.Text!=null) art.Items.Add(item);
                else art.Warn("跳过无路径对象");
            }
            if (extra!=null) art.Items.Add(extra);
        }

        private static Color Rgb(dynamic source,int alpha)
        {
            dynamic c=source.GetCopy();
            c.ConvertToRGB();
            return Color.FromArgb(alpha,(int)c.RGBRed,(int)c.RGBGreen,(int)c.RGBBlue);
        }

        private void ApplyTransparency(dynamic s,ref int fill,ref int stroke)
        {
            dynamic value=s.Transparency;
            int type=value.Type;
            if (type==0) return;
            int target=value.AppliedTo;
            int percent=type==1 ? (int)value.Uniform : 50;
            if (type!=1 || value.MergeMode!=0) art.Warn("复杂透明度近似处理");
            double opacity=Math.Max(0,Math.Min(1,1-percent*.01));
            if (target!=1) fill=(int)Math.Round(fill*opacity);
            if (target!=0) stroke=(int)Math.Round(stroke*opacity);
        }
    }
}
