using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Autodesk.AutoCAD.DatabaseServices;

namespace XYDSignTool
{
    internal static partial class FrameBuilder
    {
        // Handles in a saved XML can refer to objects erased since the sample was
        // selected. Never ask AutoCAD to create a placeholder for a missing object.
        internal static ObjectId Resolve(Database db, string text)
        {
            if (!long.TryParse(text, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var value) || value <= 0)
                return ObjectId.Null;
            try
            {
                var id = db.GetObjectId(false, new Handle(value), 0);
                return !id.IsNull && id.IsValid && !id.IsErased && !id.IsEffectivelyErased &&
                    id.ObjectClass.IsDerivedFrom(Autodesk.AutoCAD.Runtime.RXObject.GetClass(typeof(Entity)))
                    ? id : ObjectId.Null;
            }
            catch (Autodesk.AutoCAD.Runtime.Exception ex) when (ex.ErrorStatus == Autodesk.AutoCAD.Runtime.ErrorStatus.UnknownHandle)
            {
                return ObjectId.Null;
            }
        }

        internal static void ReplaceSelection(FrameSheet sheet, IEnumerable<string> selected)
        {
            var ordered = selected.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            var handles = new HashSet<string>(ordered, StringComparer.OrdinalIgnoreCase);
            if (handles.Count == 0) throw new InvalidDataException("没有选中图元，原样板保持不变。");
            // Never change the existing paper rectangle, origin, coordinates or ink.
            // A replacement label has to be confirmed before it can be excluded from the background.
            foreach (var point in sheet.Points.Where(p => !string.IsNullOrEmpty(p.TextHandle) && !handles.Contains(p.TextHandle)))
            {
                if (point.Hidden) point.TextHandle = null;
                else point.NeedsReview = true;
            }
            sheet.Handles = ordered;
        }

        static ObjectId[] OutlineIds(Database db, FrameSheet sheet, out List<string> missing)
        {
            var result = new List<ObjectId>();
            missing = new List<string>();
            // Text being replaced by attributes is intentionally absent from the background.
            foreach (var handle in sheet.Handles.Except(sheet.Points.Select(p => p.TextHandle), StringComparer.OrdinalIgnoreCase))
            {
                var id = Resolve(db, handle);
                if (id.IsNull) missing.Add(handle);
                else result.Add(id);
            }
            if (result.Count == 0)
                throw new InvalidDataException(sheet.Size + " 没有可用的样板底图。请确认当前 DWG 是原始样板，在“选取样板”页点击“重选图元”。已有定位会保留。");
            return result.Distinct().ToArray();
        }

        static string DescribeMissing(FrameSheet sheet, List<string> missing) =>
            $"{sheet.Size} 有 {missing.Count} 个样板图元已失效（{string.Join("、", missing.Take(10))}{(missing.Count > 10 ? "…" : "")}）。";

        // Work on a copy so cancelling the dialog or a failed export cannot alter
        // the template the user has open. Keep the XML and the exported DWG in sync.
        internal static FrameTemplate ReviewSources(Database db, FrameTemplate template, Func<string, bool> confirm)
        {
            FrameTemplate repaired = null;
            var problems = new List<string>();
            for (int i = 0; i < template.Sheets.Count; i++)
            {
                var sheet = template.Sheets[i];
                OutlineIds(db, sheet, out var missing);
                if (missing.Count == 0) continue;
                if (repaired == null) repaired = template.Copy();
                var invalid = new HashSet<string>(missing, StringComparer.OrdinalIgnoreCase);
                repaired.Sheets[i].Handles.RemoveAll(invalid.Contains);
                problems.Add(DescribeMissing(sheet, missing));
            }
            if (repaired == null) return template;
            string message = string.Join("\n", problems) +
                "\n\n原样板可能删除或替换过这些图元。请确认打开了对应的原始 DWG。" +
                "\n\n如果已删除的都是旧文字等不再需要的内容，可以忽略失效引用，保留当前属性、换行区域和手签定位。" +
                "\n\n如果替换了框线、标识等底图内容，请返回“选取样板”，点“重选图元”选入新图元。忽略失效引用不会自动加入新图元。";
            return confirm(message) ? repaired : null;
        }
    }
}
