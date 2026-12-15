using System.Collections.Generic;
using System.Windows.Forms;
using Autodesk.AutoCAD.Colors;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.EditorInput;
using Autodesk.AutoCAD.Runtime;
using Application = Autodesk.AutoCAD.ApplicationServices.Core.Application;
using ColorDialog = Autodesk.AutoCAD.Windows.ColorDialog;

namespace XYDSignTool
{
    public class ObjectColorCommands
    {
        [CommandMethod("XYD_SETCOLOR", CommandFlags.UsePickSet)]
        public void SetObjectColor()
        {
            var doc = Application.DocumentManager.MdiActiveDocument;
            if (doc == null) return;
            var editor = doc.Editor;
            var selection = editor.SelectImplied();
            if (selection.Status != PromptStatus.OK)
                selection = editor.GetSelection(new PromptSelectionOptions
                {
                    MessageForAdding = "\n请选择要批量改色的对象: "
                });
            if (selection.Status != PromptStatus.OK || selection.Value.Count == 0) return;

            var dialog = new ColorDialog { IncludeByBlockByLayer = false };
            if (dialog.ShowDialog() != DialogResult.OK) return;
            using (Color color = dialog.Color)
            {
                if (color.IsByBlock || color.IsByLayer) return;
                int changed;
                int skipped;
                try
                {
                    using (var tr = doc.Database.TransactionManager.StartTransaction())
                    {
                        changed = ApplyColor(tr, selection.Value.GetObjectIds(), color, out skipped);
                        tr.Commit();
                    }
                }
                catch (System.Exception ex)
                {
                    editor.WriteMessage("\n[XYD] 批量改色已回滚。原因：" + ex.Message);
                    return;
                }

                editor.WriteMessage($"\n[XYD] 批量改色完成，修改 {changed} 个对象，跳过 {skipped} 个对象。");
                if (changed > 0) editor.Regen();
            }
        }

        internal static int ApplyColor(Transaction tr, IEnumerable<ObjectId> selection, Color color, out int skipped)
        {
            var pending = new Stack<ObjectId>();
            var visitedEntities = new HashSet<ObjectId>();
            var visitedDefinitions = new HashSet<ObjectId>();
            int changed = 0;
            skipped = 0;

            // 检查选中对象所在的图层。允许改色的块，其内部实体继承本次操作权限。
            foreach (ObjectId id in new HashSet<ObjectId>(selection))
            {
                Entity entity = ReadEntity(tr, id);
                if (entity == null) continue;
                var layer = (LayerTableRecord)tr.GetObject(entity.LayerId, OpenMode.ForRead);
                if (layer.IsLocked)
                {
                    skipped++;
                    continue;
                }
                pending.Push(id);
            }

            while (pending.Count > 0)
            {
                ObjectId id = pending.Pop();
                if (!visitedEntities.Add(id)) continue;
                Entity entity = ReadEntity(tr, id);
                if (entity == null) continue;

                var block = entity as BlockReference;
                BlockTableRecord definition = block == null ? null : ReadDefinition(tr, block.BlockTableRecord);
                var layer = (LayerTableRecord)tr.GetObject(entity.LayerId, OpenMode.ForRead);
                if (layer.IsDependent || (block != null && !IsLocalBlock(definition)))
                {
                    skipped++;
                    continue;
                }

                using (Color original = entity.Color)
                {
                    if (!color.Equals(original))
                    {
                        try
                        {
                            tr.GetObject(id, OpenMode.ForWrite, false, layer.IsLocked);
                            entity.Color = color;
                            changed++;
                        }
                        catch (Autodesk.AutoCAD.Runtime.Exception ex) when (ex.ErrorStatus == ErrorStatus.NotApplicable ||
                            ex.ErrorStatus == ErrorStatus.NotImplementedYet || ex.ErrorStatus == ErrorStatus.NotAllowedForThisProxy)
                        {
                            skipped++;
                        }
                    }
                }

                if (block == null) continue;
                foreach (ObjectId attribute in block.AttributeCollection) pending.Push(attribute);

                if (block.IsDynamicBlock)
                {
                    var originalDefinition = ReadDefinition(tr, block.DynamicBlockTableRecord);
                    if (EnqueueDefinition(originalDefinition, visitedDefinitions, pending))
                    {
                        foreach (ObjectId variant in originalDefinition.GetAnonymousBlockIds())
                            EnqueueDefinition(ReadDefinition(tr, variant), visitedDefinitions, pending);
                    }
                }
                EnqueueDefinition(definition, visitedDefinitions, pending);
            }
            return changed;
        }

        private static Entity ReadEntity(Transaction tr, ObjectId id)
        {
            return id.IsNull || !id.IsValid || id.IsErased
                ? null : tr.GetObject(id, OpenMode.ForRead) as Entity;
        }

        private static BlockTableRecord ReadDefinition(Transaction tr, ObjectId id)
        {
            return id.IsNull || !id.IsValid || id.IsErased
                ? null : tr.GetObject(id, OpenMode.ForRead) as BlockTableRecord;
        }

        private static bool IsLocalBlock(BlockTableRecord definition)
        {
            return definition != null && !definition.IsLayout && !definition.IsDependent &&
                   !definition.IsFromExternalReference && !definition.IsFromOverlayReference;
        }

        private static bool EnqueueDefinition(BlockTableRecord definition, HashSet<ObjectId> visited, Stack<ObjectId> pending)
        {
            if (!IsLocalBlock(definition) || !visited.Add(definition.ObjectId)) return false;
            foreach (ObjectId entity in definition) pending.Push(entity);
            return true;
        }
    }
}
