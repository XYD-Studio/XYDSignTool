using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.Geometry;
using Color = System.Drawing.Color;
using AcColor = Autodesk.AutoCAD.Colors.Color;
using Transparency = Autodesk.AutoCAD.Colors.Transparency;
using FontDescriptor = Autodesk.AutoCAD.GraphicsInterface.FontDescriptor;

namespace XYDSignTool.CdrImport
{
    internal sealed class Drawing
    {
        private readonly Database db;
        private readonly Settings opt;
        private readonly Dictionary<string,ObjectId> styles = new Dictionary<string,ObjectId>();
        private readonly Dictionary<string,ObjectId> linetypes = new Dictionary<string,ObjectId>();
        private Transaction tr;
        private BlockTable blocks;
        private BlockTableRecord owner;
        private Matrix3d transform;
        private V origin;
        private int serial;
        internal int Lines, Fills, Letters, Masks, References;
        internal readonly HashSet<string> Notes=new HashSet<string>();
        internal string Report => $"多段线 {Lines}，填充 {Fills}，文字 {Letters}，遮罩 {Masks}，块 {References}。"+string.Join("；",Notes);

        internal Drawing(Database db, Settings opt) { this.db=db; this.opt=opt; }
        private Point2d XY(V p) => new Point2d((p.X-origin.X)*opt.Scale,(p.Y-origin.Y)*opt.Scale);
        private Point3d XYZ(V p) { var q=XY(p); return new Point3d(q.X,q.Y,0); }

        internal void Insert(List<Item> items, Matrix3d placement)
        {
            if (items.Count==0 || !(opt.Scale>0) || double.IsInfinity(opt.Scale)) throw new ArgumentException("选区或倍率无效。");
            // Transaction rollback needs the database undo filer, even for exceptions
            // thrown before Commit. Preserve the host's original recording state.
            bool recording=db.UndoRecording;
            if (!recording) db.DisableUndoRecording(false);
            try
            {
                if (!db.UndoRecording) throw new InvalidOperationException("CAD 无法启用事务回滚，已停止写入。");
                InsertInTransaction(items,placement);
            }
            finally
            {
                if (!recording) db.DisableUndoRecording(true);
            }
        }

        private void InsertInTransaction(List<Item> items,Matrix3d placement)
        {
            using (tr=db.TransactionManager.StartTransaction())
            {
                blocks=(BlockTable)tr.GetObject(db.BlockTableId,OpenMode.ForRead);
                owner=(BlockTableRecord)tr.GetObject(db.CurrentSpaceId,OpenMode.ForWrite);
                origin=Artwork.Bounds(items).Anchor(opt.Anchor);
                transform=placement;
                if (((LayerTableRecord)tr.GetObject(db.Clayer,OpenMode.ForRead)).IsLocked)
                    throw new InvalidOperationException("当前图层已锁定，请切换到可写图层。");
                if (opt.Blocks==BlockMode.All) Block(items,true);
                else
                {
                    // All masks precede all artwork. A later group's wipeout must never
                    // hide previously drawn annotation. Independent masks stay in model space.
                    WriteMasks(items);
                    var done=new HashSet<int>();
                    foreach (var item in items)
                    {
                        if (opt.Blocks!=BlockMode.Groups || item.Group==0) Write(item);
                        else if (done.Add(item.Group)) Block(items.Where(a=>a.Group==item.Group).ToList(),false);
                    }
                }
                if (Lines+Fills+Letters==0) throw new InvalidOperationException("选区没有可生成的图形。");
                tr.Commit();
            }
        }

        private void Block(List<Item> items, bool all)
        {
            string name;
            do { name="XYD_CDR_"+(++serial).ToString("D3"); } while (blocks.Has(name));
            if (!blocks.IsWriteEnabled) blocks.UpgradeOpen();
            var def=new BlockTableRecord { Name=name, Explodable=true };
            blocks.Add(def);
            tr.AddNewlyCreatedDBObject(def,true);
            var saved=owner;
            V oldOrigin=origin;
            var oldTransform=transform;
            if (!all) origin=Artwork.Bounds(items).Anchor(4);
            V localOrigin=origin;
            owner=def;
            transform=Matrix3d.Identity;
            if (all) WriteMasks(items);
            foreach (var item in items) Write(item);
            owner=saved;
            transform=oldTransform;
            origin=oldOrigin;
            using (var reference=new BlockReference(XYZ(localOrigin),def.ObjectId))
            {
                Append(reference,Color.Empty);
                Place(reference);
            }
            References++;
        }

        private void Append(Entity entity,Color color)
        {
            entity.SetDatabaseDefaults(db);
            if (owner.ObjectId!=db.CurrentSpaceId) entity.LayerId=db.LayerZero;
            if (!color.IsEmpty)
            {
                entity.Color=AcColor.FromRgb(color.R,color.G,color.B);
                entity.Transparency=new Transparency(color.A);
            }
            owner.AppendEntity(entity);
            tr.AddNewlyCreatedDBObject(entity,true);
        }

        private void Place(Entity entity)
        {
            if (!transform.Equals(Matrix3d.Identity)) entity.TransformBy(transform);
        }

        private void Write(Item item)
        {
            if (item.Text!=null && opt.Editable)
            {
                WriteText(item);
                return;
            }
            if (item.Paths.Count==0) throw new InvalidOperationException("文字无法转曲，请保留文字可编辑后重试。");
            var paths=item.Paths.Select(p=>CadPath.Fit(p,opt.Scale)).Where(p=>p.Points.Count>=2).ToList();
            bool solid=opt.Fill!=FillMode.Edges && !item.Fill.IsEmpty;
            var rings=paths.Where(p=>p.Closed && p.Points.Count>=3 && Math.Abs(Contour.Area(p.Sample))>1e-12)
                           .OrderByDescending(p=>Math.Abs(Contour.Area(p.Sample))).ToList();
            if (solid && rings.Count>0)
            {
                using (var hatch=new Hatch())
                {
                    Append(hatch,item.Fill);
                    hatch.SetHatchPattern(HatchPatternType.PreDefined,"SOLID");
                    hatch.HatchStyle=HatchStyle.Normal;
                    hatch.Associative=false;
                    var prior=new List<CadPath>();
                    foreach (var ring in rings)
                    {
                        bool hole=prior.Count(p=>Contour.Inside(p.Sample,ring.Points[0]))%2!=0;
                        var pts=new Point2dCollection();
                        var arcs=new DoubleCollection();
                        for (int i=0;i<ring.Points.Count;i++) { pts.Add(XY(ring.Points[i])); arcs.Add(ring.Bulges[i]); }
                        // Unlike Polyline.Closed, a native hatch requires a final vertex
                        // for the last segment (including the last arc's bulge).
                        pts.Add(pts[0]);
                        arcs.Add(0);
                        hatch.AppendLoop(hole ? HatchLoopTypes.Default : HatchLoopTypes.External,pts,arcs);
                        prior.Add(ring);
                    }
                    hatch.EvaluateHatch(true);
                    Place(hatch);
                    Fills++;
                }
            }
            foreach (var path in paths)
            {
                if (solid && opt.Fill==FillMode.Color && item.Stroke.IsEmpty && rings.Contains(path)) continue;
                using (var line=new Polyline(path.Points.Count))
                {
                    double width=item.Width*opt.Scale;
                    for (int i=0;i<path.Points.Count;i++)
                        line.AddVertexAt(i,XY(path.Points[i]),path.Bulges[i],width,width);
                    line.Closed=path.Closed;
                    Append(line,item.Stroke);
                    if(item.Dashes!=null)
                    {
                        line.LinetypeId=DashPattern(item.Dashes);
                        line.LinetypeScale=opt.Scale/db.Ltscale;
                        line.Plinegen=true;
                    }
                    Place(line);
                    Lines++;
                }
            }
        }

        private ObjectId DashPattern(double[] parts)
        {
            string key=string.Join("_",parts.Select(x=>x.ToString("R",System.Globalization.CultureInfo.InvariantCulture)));
            if(linetypes.TryGetValue(key,out ObjectId saved))return saved;
            var table=(LinetypeTable)tr.GetObject(db.LinetypeTableId,OpenMode.ForRead);
            string stem="XYD_CDR_DASH_"+key.Replace('.','_');
            string name=stem;
            int suffix=1;
            while(table.Has(name))
            {
                var existing=(LinetypeTableRecord)tr.GetObject(table[name],OpenMode.ForRead);
                if(existing.NumDashes==parts.Length && Enumerable.Range(0,parts.Length)
                    .All(i=>Math.Abs(existing.DashLengthAt(i)-(i%2==0?parts[i]:-parts[i]))<1e-8))
                    return linetypes[key]=existing.ObjectId;
                name=stem+"_"+(++suffix);
            }
            if(!table.IsWriteEnabled) table.UpgradeOpen();
            var pattern=new LinetypeTableRecord {Name=name,PatternLength=parts.Sum(),NumDashes=parts.Length};
            for(int i=0;i<parts.Length;i++) pattern.SetDashLengthAt(i,i%2==0?parts[i]:-parts[i]);
            table.Add(pattern);
            tr.AddNewlyCreatedDBObject(pattern,true);
            return linetypes[key]=pattern.ObjectId;
        }

        private ObjectId Style(LabelData label)
        {
            string family=opt.FontFor(label.Font);
            string key=family+"|"+label.Bold+"|"+label.Italic;
            if (styles.TryGetValue(key,out ObjectId id)) return id;
            var table=(TextStyleTable)tr.GetObject(db.TextStyleTableId,OpenMode.ForRead);
            string stem="XYD_CDR_"+string.Concat(family.Take(80).Select(c=>char.IsLetterOrDigit(c)?c:'_'))+
                        (label.Bold?"_B":"")+(label.Italic?"_I":"");
            string name=stem;
            int suffix=1;
            while (table.Has(name))
            {
                var existing=(TextStyleTableRecord)tr.GetObject(table[name],OpenMode.ForRead);
                var font=existing.Font;
                if (font.TypeFace==family && font.Bold==label.Bold && font.Italic==label.Italic && existing.TextSize==0 &&
                    !string.IsNullOrWhiteSpace(existing.FileName) && !existing.FileName.EndsWith(".shx",StringComparison.OrdinalIgnoreCase))
                    return styles[key]=existing.ObjectId;
                name=stem+"_"+(++suffix);
            }
            if (!table.IsWriteEnabled) table.UpgradeOpen();
            var style=new TextStyleTableRecord { Name=name };
            table.Add(style);
            tr.AddNewlyCreatedDBObject(style,true);
            bool chinese=family.Any(c=>c>255) || label.Value.Any(c=>c>255);
            style.Font=new FontDescriptor(family,label.Bold,label.Italic,chinese?134:0,34);
            // A valid Windows family name alone does not guarantee a usable CAD font.
            // In particular some user-installed CFF fonts leave the file field blank.
            if (string.IsNullOrWhiteSpace(style.FileName) || style.FileName.EndsWith(".shx",StringComparison.OrdinalIgnoreCase))
            {
                string file=chinese ? "simhei.ttf" : "arial.ttf";
                if (chinese && !System.IO.File.Exists(System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Fonts),file)))
                    file="simsun.ttc";
                string fallback=chinese ? (file=="simhei.ttf"?"SimHei":"SimSun") : "Arial";
                style.FileName=file;
                style.Font=new FontDescriptor(fallback,label.Bold,label.Italic,chinese?134:0,34);
                Notes.Add(family+" 在 CAD 中不可用，已用 "+fallback+" 替代");
            }
            return styles[key]=style.ObjectId;
        }

        private static readonly AttachmentPoint[] Attachments={
            AttachmentPoint.TopLeft, AttachmentPoint.TopCenter, AttachmentPoint.TopRight,
            AttachmentPoint.MiddleLeft, AttachmentPoint.MiddleCenter, AttachmentPoint.MiddleRight,
            AttachmentPoint.BottomLeft, AttachmentPoint.BottomCenter, AttachmentPoint.BottomRight
        };

        private static string ParagraphCode(LabelAlignment mode)
        {
            switch(mode)
            {
                case LabelAlignment.Center: return @"\pxqc;";
                case LabelAlignment.Right: return @"\pxqr;";
                case LabelAlignment.Justify: return @"\pxqj;";
                case LabelAlignment.Distribute: return @"\pxqd;";
                default: return @"\pxql;";
            }
        }

        private void WriteText(Item item)
        {
            var label=item.Text;
            var color=item.Fill.IsEmpty?item.Stroke:item.Fill;
            double angle=label.Angle;
            // The left/right edge of rotated text is measured along its baseline,
            // not along the page axes. A paragraph's frame may exceed its visible ink.
            var axis=new V(Math.Cos(angle),Math.Sin(angle));
            IEnumerable<V> points=item.Paths.Count==0 ? item.Bounds.Corners : item.Paths.SelectMany(p=>p.Preview);
            Box local=Box.Around(points.Select(p=>new V(p.Dot(axis),p.Dot(axis.Left))));
            int column=label.Alignment==LabelAlignment.Right ? 2 : label.Alignment==LabelAlignment.Center ? 1 : 0;
            int anchor=3*(int)label.Vertical+column;
            V pin=local.Anchor(anchor);
            if (label.FrameWidth>0)
                pin=new V(label.FrameCenter.Dot(axis)+(column-1)*label.FrameWidth*.5,pin.Y);
            Point3d target=XYZ(axis*pin.X+axis.Left*pin.Y);
            double width=local.W*opt.Scale, height=local.H*opt.Scale;
            // Without glyph outlines the only available dimensions belong to the
            // frame. Keep the original type size instead of filling the frame.
            if (label.FrameWidth>0 && item.Paths.Count==0) width=height=0;
            double size=Math.Max(.0001,label.Height*opt.Scale);
            if (label.Paragraph || label.Value.Length>255 || label.Value.Contains("%%"))
            {
                using (var text=new MText())
                {
                    Append(text,color);
                    text.TextStyleId=Style(label);
                    text.Attachment=Attachments[anchor];
                    text.Width=0;
                    text.TextHeight=size;
                    var lines=label.Value.Replace(@"\",@"\\").Replace("{",@"\{").Replace("}",@"\}").Split('\n');
                    bool wrap=label.FrameLines>lines.Length;
                    bool formatted=label.NeedsParagraphCodes;
                    // Measure before applying paragraph codes. CAD uses a zero-width
                    // reference for explicit right/center paragraph overrides at Width=0.
                    text.Contents=wrap ? string.Join(@"\P",Enumerable.Repeat("M",label.FrameLines)) : string.Join(@"\P",lines);
                    if (text.ActualHeight>1e-8 && height>0) text.TextHeight*=height/text.ActualHeight;
                    double natural=text.ActualWidth;
                    if (formatted)
                        for(int i=0;i<lines.Length;i++)
                            lines[i]=ParagraphCode(label.LineAlignments?[i]??label.Alignment)+lines[i];
                    string content=string.Join(@"\P",lines);
                    // Mixed and justified paragraphs can span the whole frame even
                    // when every line is short. Stretching them would destroy the gaps.
                    if (!wrap && (!formatted || label.FrameWidth==0) && natural>1e-8 && width>0)
                    {
                        string factor=Math.Max(.1,Math.Min(10,width/natural)).ToString("0.#####",System.Globalization.CultureInfo.InvariantCulture);
                        content=@"{\W"+factor+";"+content+"}";
                    }
                    if(label.FrameWidth>0) text.Width=label.FrameWidth*opt.Scale;
                    else if(formatted && width>0) text.Width=width*1.00001;
                    text.Contents=content;
                    text.Rotation=angle;
                    text.Location=target;
                    Place(text);
                }
            }
            else
            {
                using (var text=new DBText())
                {
                    Append(text,color);
                    text.TextStyleId=Style(label);
                    text.TextString=label.Value;
                    text.Height=size;
                    text.Position=Point3d.Origin;
                    var extent=text.GeometricExtents;
                    var span=extent.MaxPoint-extent.MinPoint;
                    if (span.Y>1e-8 && height>0) text.Height*=height/span.Y;
                    extent=text.GeometricExtents;
                    span=extent.MaxPoint-extent.MinPoint;
                    if (span.X>1e-8 && width>0) text.WidthFactor=Math.Max(.01,Math.Min(100,width/span.X));
                    if (column!=0)
                    {
                        text.HorizontalMode=column==1 ? TextHorizontalMode.TextCenter : TextHorizontalMode.TextRight;
                        text.AlignmentPoint=Point3d.Origin;
                        text.AdjustAlignment(db);
                    }
                    extent=text.GeometricExtents;
                    span=extent.MaxPoint-extent.MinPoint;
                    var reference=extent.MinPoint+new Vector3d(span.X*column*.5,span.Y*.5,0);
                    text.TransformBy(Matrix3d.Displacement(target-reference));
                    text.TransformBy(Matrix3d.Rotation(angle,Vector3d.ZAxis,target));
                    Place(text);
                }
            }
            Letters++;
        }

        private void WriteMasks(List<Item> items)
        {
            if (opt.Mask==MaskMode.None) return;
            if (opt.Mask==MaskMode.All) Mask(Artwork.Bounds(items).Corners);
            if (opt.Mask==MaskMode.Groups)
            {
                foreach (var group in items.Where(i=>i.Group!=0).GroupBy(i=>i.Group)) Mask(Artwork.Bounds(group).Corners);
                if (items.Any(i=>i.Group==0)) Notes.Add("分组遮罩仅覆盖原稿群组");
            }
            if (opt.Mask==MaskMode.Contour)
            {
                var contours=items.Where(i=>i.Text==null).SelectMany(i=>i.Paths).Where(p=>p.Closed)
                    .Select(p=>p.Flatten(Math.Max(.0001,Math.Min(.05,.1/opt.Scale))))
                    .Where(p=>p.Count>=4).OrderByDescending(p=>Math.Abs(Contour.Area(p)));
                var outer=new List<List<V>>();
                foreach (var p in contours)
                {
                    if (outer.Any(r=>p.All(v=>Contour.Inside(r,v)))) continue;
                    if (Math.Abs(Contour.Area(p))<1e-10) continue;
                    outer.Add(p);
                    Mask(p.Take(p.Count-1));
                }
            }
            if (Masks==0) Notes.Add("没有适用的群组或闭合外形，未生成遮罩");
        }

        private void Mask(IEnumerable<V> points)
        {
            var list=points.ToList();
            if (Math.Abs(Contour.Area(list))<1e-12) return;
            var loop=new Point2dCollection();
            foreach (var p in list) loop.Add(XY(p));
            loop.Add(loop[0]);
            using (var mask=new Wipeout())
            {
                mask.SetFrom(loop,Vector3d.ZAxis);
                Append(mask,Color.Empty);
                Place(mask);
                Masks++;
            }
        }
    }
}
