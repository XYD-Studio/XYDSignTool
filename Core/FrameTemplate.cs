using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml;
using System.Xml.Serialization;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.Geometry;

namespace XYDSignTool
{
    // Coordinate values in the template are local drawing units, before the INSERT transform.
    public class FrameField
    {
        public string Tag { get; set; }
        public string Purpose { get; set; }
        public string Kind { get; set; } = "文字";
        public int Row { get; set; }
        public string Style { get; set; }
        public string Layer { get; set; }
        public string Value { get; set; }
        public double Height { get; set; } = 2.5;
        public double Rotation { get; set; }
        public double WidthFactor { get; set; } = 1;
        public int Justification { get; set; } = (int)AttachmentPoint.MiddleCenter;
        public bool IsSign => Kind == "岗位" || Kind == "会签";
        internal bool IsLongName => Kind == "文字" && (Purpose == "项目名称" || Purpose == "建设单位");
        [System.ComponentModel.DefaultValue(false)]
        public bool WidthSpecifiedByUser { get; set; }
        [System.ComponentModel.DefaultValue(false)]
        public bool HeightSpecifiedByUser { get; set; }
        public bool AllowWrap { get; set; }
        internal bool CanWrap => Kind == "文字" && AllowWrap;
        internal void CenterInWrapBox()
        {
            Rotation = 0;
            Justification = (int)AttachmentPoint.MiddleCenter;
        }
        internal bool WasWrappable => IsLongName || Kind == "文字" && Purpose == "图纸名称";
        public int TradeSlot { get; set; }
    }

    public class FramePosition
    {
        public string Tag { get; set; }
        public string TextHandle { get; set; }
        [System.ComponentModel.DefaultValue(false)]
        public bool Fixed { get; set; }
        [System.ComponentModel.DefaultValue(false)]
        public bool Inherited { get; set; }
        public string SourceTextHandle { get; set; }
        [System.ComponentModel.DefaultValue(false)]
        public bool NeedsReview { get; set; }
        internal FramePosition Copy() => (FramePosition)MemberwiseClone();
        public double X { get; set; }
        public double Y { get; set; }
        public double SignX { get; set; }
        public double SignY { get; set; }
        public double Width { get; set; }
        public double Height { get; set; }
        public double Rotation { get; set; }
        public bool Hidden { get; set; }
        [System.ComponentModel.DefaultValue(0d)]
        public double WrapWidth { get; set; }
        [System.ComponentModel.DefaultValue(0d)]
        public double WrapHeight { get; set; }
        internal bool HasWrapBox => WrapWidth > 0 && WrapHeight > 0;
        public double TextScale { get; set; } = 1;
        public double NameWidth { get; set; }
        public double PairWidth { get; set; }
    }
    public class FrameSheet
    {
        public string Size { get; set; }
        public string SourceSize { get; set; }
        public double Left { get; set; }
        public double Bottom { get; set; }
        public double Width { get; set; }
        public double Height { get; set; }
        public double BaseX { get; set; }
        public double BaseY { get; set; }
        public double UnitScale { get; set; } = 1;
        public List<FramePosition> Points { get; set; } = new List<FramePosition>();
        public List<string> Handles { get; set; } = new List<string>();
        public FramePosition Find(string tag) => Points.FirstOrDefault(x => x.Tag == tag);
        internal bool ContainsLocalPoint(double x, double y) =>
            x >= Left - .01 && y >= Bottom - .01 && x <= Left + Width + .01 && y <= Bottom + Height + .01;
        internal bool FitsWrapBox(FramePosition p) => p.HasWrapBox &&
            ContainsLocalPoint(p.X - p.WrapWidth / 2, p.Y - p.WrapHeight / 2) &&
            ContainsLocalPoint(p.X + p.WrapWidth / 2, p.Y + p.WrapHeight / 2);
    }
    public class FrameStamp
    {
        public string Tag { get; set; }
        public string Person { get; set; }
        public string Definition { get; set; }
        public string Status { get; set; }
        public int Index { get; set; }
        public string Specialty { get; set; }
        public string BlockName { get; set; }
        public List<FrameInk> Original { get; set; }
    }
    public class FrameInk
    {
        public string Size { get; set; }
        public double X, Y, Scale, Angle;
    }
    public class FrameIdentity
    {
        public string Tag, Value;
    }
    public partial class FrameTemplate
    {
        public string Name { get; set; }
        public string Id { get; set; } = Guid.NewGuid().ToString("N");
        public string Source { get; set; }
        public bool Dynamic { get; set; } = true;
        public bool CompactProperties { get; set; }
        public int LayoutVersion { get; set; }
        public List<string> UpgradeIds { get; set; } = new List<string>();
        public List<FrameIdentity> Identities { get; set; } = new List<FrameIdentity>();
        public List<FrameIdentity> TradeLabels { get; set; } = new List<FrameIdentity>();
        public bool UseSongFont { get; set; }
        // Optional explicit link from a revised library's sidecar to its previous definition.
        public string WrapForId { get; set; }
        public string SignaturePattern { get; set; } = "--{姓名}-手签";
        public List<FrameSheet> Sheets { get; set; } = new List<FrameSheet>();
        public List<FrameField> Fields { get; set; } = new List<FrameField>();
        public List<FrameStamp> Stamps { get; set; } = new List<FrameStamp>();
        public List<FrameUnit> Units { get; set; } = new List<FrameUnit>();
        public double UnitPivotX { get; set; }
        public double UnitPivotY { get; set; }
        public double UnitGripX { get; set; }
        public double UnitGripY { get; set; }
        public string SlotPrefix { get; set; }
        internal const string Key = "XYD_FRAME_V2";
        internal static readonly string[] SheetFields = { "图纸名称", "图纸编号", "图纸比例" };
        internal string DataPrefix => "XYD$" + Id + "_D";
        internal bool IsShared(FrameField field) => CompactProperties && !SheetFields.Contains(field.Purpose);
        internal IEnumerable<AttributeReference> SharedAttributes(BlockTableRecord master, Transaction tr)
        {
            if (!CompactProperties)
                yield break;
            foreach (ObjectId id in master)
            {
                var part = tr.GetObject(id, OpenMode.ForRead) as BlockReference;
                if (part == null || !part.Name.StartsWith(DataPrefix, StringComparison.OrdinalIgnoreCase))
                    continue;
                foreach (ObjectId attribute in part.AttributeCollection)
                    yield return (AttributeReference)tr.GetObject(attribute, OpenMode.ForRead);
            }
        }
        internal void ReadShared(BlockReference br, Transaction tr, Dictionary<string, string> values)
        {
            if (!CompactProperties)
                return;
            var master = (BlockTableRecord)tr.GetObject(br.IsDynamicBlock ? br.DynamicBlockTableRecord : br.BlockTableRecord, OpenMode.ForRead);
            foreach (var attr in SharedAttributes(master, tr))
                values.Add(attr.Tag, attr.TextString ?? "");
            if (Fields.Any(f => IsShared(f) && !values.ContainsKey(f.Tag)))
                throw new InvalidDataException("图框的公共属性不完整，请检查图块定义。");
        }
        internal static readonly string[] BaseFields = { "建设单位", "项目名称", "子项名称", "项目编号", "图纸名称", "图纸编号", "图纸比例", "图纸类别", "出图日期", "当前版本" };
        internal static readonly string[] Jobs = { "项目总负责人", "项目经理", "项目建筑师", "主创建筑师", "审定", "审核", "专业负责人", "校对", "设计", "制图" };
        internal static readonly string[] Trades = { "建筑", "结构", "给排水", "暖通", "电气", "智能化", "总图", "燃气" };
        internal static readonly string[] RevisionColumns = { "版本号", "日期", "备注" };
        internal static readonly XmlSerializer Serializer = new XmlSerializer(typeof(FrameTemplate));
        internal string Tag(string purpose) => Fields.FirstOrDefault(x => x.Kind == "文字" && x.Purpose == purpose && x.Row == 0)?.Tag;
        internal FrameField DateFor(FrameField sign) => Fields.FirstOrDefault(x => x.Kind == "会签日期" &&
            (sign.TradeSlot > 0 ? x.TradeSlot == sign.TradeSlot : x.TradeSlot == 0 && !string.IsNullOrEmpty(sign.Purpose) && x.Purpose == sign.Purpose));
        internal string RevisionTag(string purpose, int row) => Fields.FirstOrDefault(x => x.Row == row && x.Purpose == purpose)?.Tag;
        // Previous templates stored the choice only as per-sheet rectangles.
        internal void RestoreWrapSettings()
        {
            if (LayoutVersion < 3) return;
            foreach (var f in Fields.Where(x => x.WasWrappable && !x.AllowWrap))
                if (Sheets.Any(sh => sh.Find(f.Tag)?.HasWrapBox == true)) f.AllowWrap = true;
        }
        internal static FrameTemplate Load(Stream s)
        {
            using (var reader = XmlReader.Create(s, new XmlReaderSettings { XmlResolver = null, DtdProcessing = DtdProcessing.Prohibit, MaxCharactersInDocument = 4000000 }))
            {
                var result = (FrameTemplate)Serializer.Deserialize(reader);
                result.RestoreWrapSettings();
                return result;
            }
        }
        internal FrameTemplate Copy()
        {
            using (var s = new MemoryStream())
            {
                Serializer.Serialize(s, this);
                s.Position = 0;
                return Load(s);
            }
        }
        internal void Store(BlockTableRecord block, Transaction tr)
        {
            if (block.ExtensionDictionary.IsNull)
                block.CreateExtensionDictionary();
            var dict = (DBDictionary)tr.GetObject(block.ExtensionDictionary, OpenMode.ForWrite);
            Xrecord record;
            if (dict.Contains(Key))
                record = (Xrecord)tr.GetObject(dict.GetAt(Key), OpenMode.ForWrite);
            else
            {
                record = new Xrecord();
                dict.SetAt(Key, record);
                tr.AddNewlyCreatedDBObject(record, true);
            }
            using (var buf = new ResultBuffer())
            using (var stream = new MemoryStream())
            {
                Serializer.Serialize(stream, this);
                stream.Position = 0;
                while (stream.Position < stream.Length)
                {
                    byte[] chunk = new byte[Math.Min(120, stream.Length - stream.Position)];
                    stream.Read(chunk, 0, chunk.Length);
                    buf.Add(new TypedValue(310, chunk));
                }
                record.Data = buf;
            }
        }
        internal static FrameTemplate Read(BlockReference br, Transaction tr)
        {
            var block = (BlockTableRecord)tr.GetObject(br.IsDynamicBlock ? br.DynamicBlockTableRecord : br.BlockTableRecord, OpenMode.ForRead);
            return Read(block, tr);
        }
        internal static FrameTemplate Read(BlockTableRecord block, Transaction tr)
        {
            if (block.ExtensionDictionary.IsNull)
                return null;
            var dict = tr.GetObject(block.ExtensionDictionary, OpenMode.ForRead) as DBDictionary;
            if (dict == null || !dict.Contains(Key))
                return null;
            var record = tr.GetObject(dict.GetAt(Key), OpenMode.ForRead) as Xrecord;
            using (var stream = new MemoryStream())
            using (var data = record?.Data)
            {
                if (data == null)
                    return null;
                foreach (TypedValue v in data)
                {
                    if (!(v.Value is byte[] bytes) || stream.Length > 4000000)
                        throw new InvalidDataException("图框设置无效。");
                    stream.Write(bytes, 0, bytes.Length);
                }
                stream.Position = 0;
                return Load(stream);
            }
        }
        internal static string State(BlockReference br, string key, string fallback = "")
        {
            if (br.IsDynamicBlock)
                foreach (DynamicBlockReferenceProperty p in br.DynamicBlockReferencePropertyCollection)
                    if (p.PropertyName == key)
                        return p.Value as string ?? fallback;
            return fallback;
        }
        internal static string[] Choices(BlockReference br, string key)
        {
            if (br.IsDynamicBlock)
                foreach (DynamicBlockReferenceProperty p in br.DynamicBlockReferencePropertyCollection)
                    if (p.PropertyName == key)
                        return p.GetAllowedValues().OfType<string>().ToArray();
            return new string[0];
        }
        internal FrameSheet Sheet(BlockReference br)
        {
            var size = State(br, "图幅", Sheets[0].Size);
            return Sheets.FirstOrDefault(x => x.Size == size) ?? throw new InvalidDataException("未知图幅：" + size);
        }
        internal static void Set(BlockReference br, string key, string value)
        {
            if (br.IsDynamicBlock)
                foreach (DynamicBlockReferenceProperty p in br.DynamicBlockReferencePropertyCollection)
                    if (p.PropertyName == key)
                    {
                        if (!p.GetAllowedValues().Contains(value))
                            throw new ArgumentException("不支持的" + key + "：" + value);
                        if (!Equals(p.Value, value))
                            p.Value = value;
                        if (State(br, key) != value)
                            throw new InvalidOperationException(key + "切换失败。");
                        return;
                    }
            throw new ArgumentException("缺少动态属性：" + key);
        }
        internal static bool ValidFactor(double value) => value >= 0.01 && value <= 100;
        internal void Validate() => ValidateForExport(null);

        internal void ValidateForExport(Action<FrameSheet, FrameField> locate)
        {
            if (string.IsNullOrWhiteSpace(Name) || Sheets.Count == 0 || Fields.Count == 0)
                throw new InvalidDataException("请指定图块名、图幅和属性。");
            RestoreWrapSettings();
            SymbolUtilityServices.ValidateSymbolName(Name, false);
            if (Sheets.Any(s => string.IsNullOrWhiteSpace(s.Size) || s.Size.IndexOfAny(new[] { '\r', '\n' }) >= 0 || s.Width <= 0 || s.Height <= 0)
                || Sheets.GroupBy(s => s.Size, StringComparer.OrdinalIgnoreCase).Any(g => g.Count() > 1))
                throw new InvalidDataException("图幅名称或外框范围无效，请检查重名及空值。");
            if (Fields.GroupBy(f => f.Tag, StringComparer.OrdinalIgnoreCase).Any(g => g.Count() > 1))
                throw new InvalidDataException("属性名称不能重复。");
            if (Fields.Any(f => f.TradeSlot < 0 || f.Kind.StartsWith("专业") && f.TradeSlot == 0))
                throw new InvalidDataException("可编辑专业名称需要正整数会签栏号。");
            foreach (var group in Fields.Where(f => f.TradeSlot > 0).GroupBy(f => f.TradeSlot))
            {
                var kinds = group.Any(f => f.Kind.StartsWith("专业"))
                    ? new[] { "专业中文", "专业英文", "会签", "会签日期" } : new[] { "会签", "会签日期" };
                if (group.Count() != kinds.Length || kinds.Any(k => group.Count(f => f.Kind == k) != 1))
                    throw new InvalidDataException("请为会签栏 " + group.Key + " 配齐各一项：" + string.Join("、", kinds));
            }
            if (Fields.Where(f => f.Kind == "修订").GroupBy(f => new { f.Row, f.Purpose }).Any(g => g.Count() > 1))
                throw new InvalidDataException("同一修订行不能有重复的列。");
            if (Fields.Any(f => f.IsSign) && (string.IsNullOrWhiteSpace(SignaturePattern) || !SignaturePattern.Contains("{姓名}")))
                throw new InvalidDataException("请在手签块名中包含 {姓名}。");
            foreach (var s in Sheets)
                if (s.Points.Where(p => !string.IsNullOrEmpty(p.TextHandle)).GroupBy(p => p.TextHandle, StringComparer.OrdinalIgnoreCase).Any(g => g.Count() > 1))
                    throw new InvalidDataException(s.Size + " 有文字重复绑定。");
            foreach (var f in Fields)
            {
                bool wrap = LayoutVersion >= 3 && f.CanWrap || CompactProperties && f.IsLongName && Sheets.Any(s => s.Find(f.Tag)?.HasWrapBox == true);
                if (f.Kind == "修订" ? (f.Row <= 0 || !RevisionColumns.Contains(f.Purpose)) : f.Row != 0)
                    throw new InvalidDataException("请检查修订列及行号：" + f.Tag);
                if (string.IsNullOrWhiteSpace(f.Tag) || f.Tag.Any(char.IsWhiteSpace) || f.Tag.IndexOfAny(new[] { '=', ',', ';', '|' }) >= 0 || !(f.Height > 0) || double.IsInfinity(f.Height) || !ValidFactor(f.WidthFactor))
                    throw new InvalidDataException("请检查属性名称、字高和宽度因子：" + f.Tag);
                foreach (var s in Sheets)
                {
                    var pt = s.Find(f.Tag);
                    if (pt?.NeedsReview == true)
                    {
                        locate?.Invoke(s, f);
                        throw new InvalidDataException($"{s.Size} 的“{f.Tag}”需要核对原文字。请点击“指定原文字”或“确认空白”。");
                    }
                    if (pt == null || !pt.Hidden && f.IsSign && (pt.Width <= 0 || pt.Height <= 0))
                        throw new InvalidDataException(s.Size + " 缺少定位：" + f.Tag);
                    if (wrap && !pt.Hidden && !s.FitsWrapBox(pt))
                    {
                        var source = pt.Inherited ? ParentOf(s) ?? s : s;
                        locate?.Invoke(source, f);
                        string reason = pt.HasWrapBox ? "的换行区域超出外框" : "尚未框选换行区域";
                        throw new InvalidDataException($"{s.Size} 的“{f.Tag}”{reason}。请在 {source.Size} 的“定位文字与手签”中点击“框选换行区域”，框出填写格内侧的两个对角。");
                    }
                    if (!pt.Hidden && f.IsSign)
                    {
                        double w = (Math.Abs(Math.Cos(pt.Rotation)) * pt.Width + Math.Abs(Math.Sin(pt.Rotation)) * pt.Height) / 2;
                        double h = (Math.Abs(Math.Sin(pt.Rotation)) * pt.Width + Math.Abs(Math.Cos(pt.Rotation)) * pt.Height) / 2;
                        if (pt.SignX - w < s.Left - .01 || pt.SignX + w > s.Left + s.Width + .01 || pt.SignY - h < s.Bottom - .01 || pt.SignY + h > s.Bottom + s.Height + .01)
                            throw new InvalidDataException(s.Size + " 手签超出外框：" + f.Tag);
                    }
                    if (!pt.Hidden && !s.ContainsLocalPoint(pt.X, pt.Y))
                        throw new InvalidDataException(s.Size + " 文字超出外框：" + f.Tag);
                }
                // A user-defined rectangle supplies the alignment for the generated
                // attribute, independent of the original text or an older XML's angle.
                if (wrap && Sheets.Any(s => !s.Find(f.Tag).Hidden)) f.CenterInWrapBox();
            }
        }
    }
}
