using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.EditorInput;

namespace XYDSignTool
{
    internal static class CurveEditSelection
    {
        internal static ObjectId[] Ids(PromptSelectionResult selection)
        {
            return selection.Status == PromptStatus.OK
                ? selection.Value.GetObjectIds().Distinct().OrderBy(id => id.Handle.Value).ToArray()
                : new ObjectId[0];
        }

        internal static BlockTableRecord RequireEditable(Entity source, Transaction tr)
        {
            if (((LayerTableRecord)tr.GetObject(source.LayerId, OpenMode.ForRead)).IsLocked)
                throw new InvalidOperationException("图层已锁定");
            var owner = (BlockTableRecord)tr.GetObject(source.OwnerId, OpenMode.ForRead);
            if (!owner.IsLayout || owner.IsFromExternalReference)
                throw new InvalidOperationException("对象位于图块定义或外参中");
            if (source.GetPersistentReactorIds().Count != 0)
                throw new InvalidOperationException("对象带有持久关联");
            return owner;
        }

        internal static void RequireReplaceable(Entity source)
        {
            if (!source.ExtensionDictionary.IsNull)
                throw new InvalidOperationException("对象带有扩展字典");
            using (var data = source.XData)
                if (data != null && data.AsArray().Any(value => value.TypeCode == 1005 || value.Value is ObjectId))
                    throw new InvalidOperationException("对象带有附加数据句柄引用");
        }

        internal static void Append(BlockTableRecord owner, Transaction tr, Entity source, Entity output, bool copyXData)
        {
            output.SetPropertiesFrom(source);
            if (!owner.IsWriteEnabled) owner.UpgradeOpen();
            owner.AppendEntity(output);
            tr.AddNewlyCreatedDBObject(output, true);
            if (copyXData)
                using (var data = source.XData)
                    if (data != null)
                        output.XData = data;
        }

        internal static void PlaceAtSource(BlockTableRecord owner, Transaction tr, Entity source, ObjectIdCollection outputs)
        {
            if (!owner.DrawOrderTableId.IsNull)
            {
                var order = (DrawOrderTable)tr.GetObject(owner.DrawOrderTableId, OpenMode.ForWrite);
                order.MoveBelow(outputs, source.ObjectId);
            }
        }

        internal static void ReportSkipped(Editor editor, List<KeyValuePair<ObjectId, string>> skipped)
        {
            foreach (var reason in skipped.GroupBy(item => item.Value))
            {
                var handles = string.Join("、", reason.Take(5).Select(item => item.Key.Handle.ToString()));
                editor.WriteMessage("\n保留 " + reason.Count() + " 个对象（" + handles +
                    (reason.Count() > 5 ? " 等" : "") + "）：" + reason.Key);
            }
        }
    }
}
