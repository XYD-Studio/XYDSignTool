using System.Collections.Generic;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.EditorInput;
using Autodesk.AutoCAD.Runtime;
using Application = Autodesk.AutoCAD.ApplicationServices.Core.Application;

namespace XYDSignTool
{
    public class BlockLayerUnlockCommands
    {
        [CommandMethod("XYD_UNLOCKBLOCKLAYERS", CommandFlags.UsePickSet)]
        public void UnlockBlockLayers()
        {
            var doc = Application.DocumentManager.MdiActiveDocument;
            if (doc == null) return;
            var ed = doc.Editor;
            var selection = ed.SelectImplied();
            if (selection.Status != PromptStatus.OK || selection.Value.Count == 0)
            {
                var options = new PromptSelectionOptions { MessageForAdding = "\n请选择要解锁图层的图块: " };
                var inserts = new SelectionFilter(new[] { new TypedValue((int)DxfCode.Start, "INSERT") });
                selection = ed.GetSelection(options, inserts);
            }
            if (selection.Status != PromptStatus.OK || selection.Value.Count == 0) return;

            List<string> names;
            try
            {
                using (var tr = doc.Database.TransactionManager.StartTransaction())
                {
                    names = UnlockLayers(tr, selection.Value.GetObjectIds());
                    tr.Commit();
                }
            }
            catch (System.Exception ex)
            {
                ed.WriteMessage("\n[XYD] 解锁块图层失败：" + ex.Message);
                return;
            }

            if (names.Count == 0)
            {
                ed.WriteMessage("\n[XYD] 所选图块没有需要解锁的本地图层。");
                return;
            }
            names.Sort(System.StringComparer.OrdinalIgnoreCase);
            ed.WriteMessage($"\n[XYD] 已解锁 {names.Count} 个图层：{string.Join("、", names)}。");
            ed.Regen();
        }

        internal static List<string> UnlockLayers(Transaction tr, IEnumerable<ObjectId> selection)
        {
            var layers = new HashSet<ObjectId>();
            var records = new Stack<ObjectId>();
            foreach (ObjectId id in selection)
                if (ReadObject(tr, id) is BlockReference block)
                    CollectReference(tr, block, layers, records);

            var visited = new HashSet<ObjectId>();
            while (records.Count > 0)
            {
                ObjectId id = records.Pop();
                if (!visited.Add(id) || !(ReadObject(tr, id) is BlockTableRecord record) ||
                    record.IsLayout || record.IsDependent || record.IsFromExternalReference || record.IsFromOverlayReference)
                    continue;

                foreach (ObjectId child in record)
                {
                    if (!(ReadObject(tr, child) is Entity entity)) continue;
                    if (entity is BlockReference block) CollectReference(tr, block, layers, records);
                    else layers.Add(entity.LayerId);
                }
                if (record.IsDynamicBlock)
                    foreach (ObjectId variant in record.GetAnonymousBlockIds()) records.Push(variant);
            }

            var names = new List<string>();
            foreach (ObjectId id in layers)
            {
                if (!(ReadObject(tr, id) is LayerTableRecord layer) || layer.IsDependent || !layer.IsLocked) continue;
                tr.GetObject(id, OpenMode.ForWrite);
                layer.IsLocked = false;
                names.Add(layer.Name);
            }
            return names;
        }

        private static void CollectReference(Transaction tr, BlockReference block, HashSet<ObjectId> layers, Stack<ObjectId> records)
        {
            layers.Add(block.LayerId);
            foreach (ObjectId id in block.AttributeCollection)
                if (ReadObject(tr, id) is AttributeReference attribute) layers.Add(attribute.LayerId);
            records.Push(block.BlockTableRecord);
            if (block.IsDynamicBlock) records.Push(block.DynamicBlockTableRecord);
        }

        private static DBObject ReadObject(Transaction tr, ObjectId id)
        {
            return id.IsNull || !id.IsValid || id.IsErased ? null : tr.GetObject(id, OpenMode.ForRead);
        }
    }
}
