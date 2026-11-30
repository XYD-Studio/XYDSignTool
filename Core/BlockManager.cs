using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.EditorInput;
using Autodesk.AutoCAD.Runtime;
using System;
using System.Collections.Generic;
using System.IO;
using Application = Autodesk.AutoCAD.ApplicationServices.Core.Application;

namespace XYDSignTool
{
    public static class BlockManager
    {
        public static void InsertBlockFromLibrary(string blockName)
        {
            InsertBuiltInBlock(blockName, null);
        }

        internal static void InsertSignFromLibrary(string state)
        {
            InsertBuiltInBlock(SignBlockSchema.Definition, state);
        }

        private static void InsertBuiltInBlock(string blockName, string signState)
        {
            var doc = Application.DocumentManager.MdiActiveDocument;
            if (doc == null) return;
            var ed = doc.Editor;

            string dllPath = System.Reflection.Assembly.GetExecutingAssembly().Location;
            string dllDir = Path.GetDirectoryName(dllPath);
            string blocksDir = Path.Combine(dllDir, "Blocks");

            if (!Directory.Exists(blocksDir))
            {
                ed.WriteMessage($"\n[XYD 错误] 找不到图库文件夹: {blocksDir}\n");
                return;
            }

            string[] libraryFiles = Directory.GetFiles(blocksDir, "*.dwg");
            if (libraryFiles.Length == 0) return;

            TitleFrameLibrary.TryGetInsertion(blockName, out var definition, out var paper);
            InsertBlockFromLibraryCore(definition, libraryFiles, false, signState, paper);
        }

        public static void InsertBlockFromLibrary(string blockName, string sourceDwgPath, bool promptOnDuplicate)
        {
            var doc = Application.DocumentManager.MdiActiveDocument;
            if (doc == null) return;
            var ed = doc.Editor;

            if (string.IsNullOrWhiteSpace(sourceDwgPath) || !File.Exists(sourceDwgPath))
            {
                ed.WriteMessage($"\n[XYD 错误] 自定义图库文件不存在: {sourceDwgPath}\n");
                return;
            }

            InsertBlockFromLibraryCore(blockName, new[] { sourceDwgPath }, promptOnDuplicate);
        }

        private static void InsertBlockFromLibraryCore(string blockName, string[] libraryFiles, bool promptOnDuplicate, string signState = null, string titlePaper = null)
        {
            var doc = Application.DocumentManager.MdiActiveDocument;
            if (doc == null || string.IsNullOrWhiteSpace(blockName)) return;
            var db = doc.Database;
            var ed = doc.Editor;

            bool isTitleBlock = titlePaper == null && blockName.StartsWith("XYD-TITLEBLOCK_", StringComparison.OrdinalIgnoreCase);
            LibraryBlockData libraryBlock = FindLibraryBlock(libraryFiles, blockName);
            if (promptOnDuplicate && (libraryBlock == null || !libraryBlock.Found))
            {
                ed.WriteMessage($"\n[XYD 错误] 所选自定义图库中已找不到图块 '{blockName}'，请刷新图库后重试。\n");
                return;
            }

            ObjectId blockId = ObjectId.Null;
            LibraryBlockData attributeData = libraryBlock;

            using (DocumentLock loc = doc.LockDocument())
            {
                // 1. 尝试从当前图纸获取块定义
                bool hasBlockInCurrentDrawing = false;
                using (Transaction tr = db.TransactionManager.StartTransaction())
                {
                    BlockTable bt = tr.GetObject(db.BlockTableId, OpenMode.ForRead) as BlockTable;
                    if (bt.Has(blockName))
                    {
                        blockId = bt[blockName];
                        hasBlockInCurrentDrawing = true;
                    }
                    tr.Commit();
                }

                bool shouldImport = blockId == ObjectId.Null || isTitleBlock;
                DuplicateRecordCloning cloneMode = hasBlockInCurrentDrawing && isTitleBlock
                    ? DuplicateRecordCloning.Replace
                    : DuplicateRecordCloning.Ignore;

                if (promptOnDuplicate)
                {
                    shouldImport = true;
                    cloneMode = hasBlockInCurrentDrawing ? DuplicateRecordCloning.Replace : DuplicateRecordCloning.Ignore;
                    if (hasBlockInCurrentDrawing)
                    {
                        System.Windows.MessageBoxResult choice = System.Windows.MessageBox.Show(
                            $"当前图纸已经存在同名图块 [{blockName}]。\n\n" +
                            "选择“是”：使用所选图库替换定义，图中已有的同名图块也会更新。\n" +
                            "选择“否”：保留并使用当前图纸中的定义。\n" +
                            "选择“取消”：停止本次插入。",
                            "同名图块处理",
                            System.Windows.MessageBoxButton.YesNoCancel,
                            System.Windows.MessageBoxImage.Warning);

                        if (choice == System.Windows.MessageBoxResult.Cancel) return;
                        if (choice == System.Windows.MessageBoxResult.No)
                        {
                            shouldImport = false;
                            attributeData = null;
                        }
                    }
                }

                // 2. 内置图框每次刷新；自定义图块按同名提示结果决定是否导入。
                if (shouldImport)
                {
                    if (libraryBlock == null || !libraryBlock.Found)
                    {
                        if (blockId == ObjectId.Null)
                        {
                            ed.WriteMessage($"\n[XYD 错误] 扫描了所有母盘，均未找到图块 '{blockName}'！\n");
                            return;
                        }

                        ed.WriteMessage($"\n[XYD 警告] 未找到图块母盘，已使用当前图纸中的旧定义插入 '{blockName}'。\n");
                    }
                    else
                    {
                        string importError;
                        if (!ImportBlockDefinition(db, libraryBlock.LibraryPath, blockName, cloneMode, out importError))
                        {
                            if (blockId == ObjectId.Null || promptOnDuplicate)
                            {
                                ed.WriteMessage($"\n[XYD 错误] 导入图块 '{blockName}' 失败: {importError}\n");
                                return;
                            }

                            ed.WriteMessage($"\n[XYD 警告] 刷新图块定义失败，将使用当前图纸中的旧定义: {importError}\n");
                        }
                    }

                    // 重新获取新克隆的 ID
                    using (Transaction tr2 = db.TransactionManager.StartTransaction())
                    {
                        BlockTable bt2 = tr2.GetObject(db.BlockTableId, OpenMode.ForRead) as BlockTable;
                        if (bt2 == null || !bt2.Has(blockName))
                        {
                            ed.WriteMessage($"\n[XYD 错误] 导入后仍找不到图块 '{blockName}'。\n");
                            return;
                        }
                        blockId = bt2[blockName];
                        tr2.Commit();
                    }
                }

                if (blockId == ObjectId.Null) return;

                // 3. 提示用户插入点
                string displayName = titlePaper ?? (signState == null ? blockName : signState + "标识");
                PromptPointOptions ppo = new PromptPointOptions($"\n请指定 [{displayName}] 的插入点: ");
                PromptPointResult ppr = ed.GetPoint(ppo);

                if (ppr.Status == PromptStatus.OK)
                {
                    using (Transaction tr3 = db.TransactionManager.StartTransaction())
                    {
                        BlockTableRecord currentSpace = tr3.GetObject(db.CurrentSpaceId, OpenMode.ForWrite) as BlockTableRecord;
                        BlockReference br = new BlockReference(ppr.Value, blockId);
                        currentSpace.AppendEntity(br);
                        tr3.AddNewlyCreatedDBObject(br, true);

                        // 4. ★ 核心修复：遍历块定义（无论是新克隆的还是以前就在图里的），直接把定义的默认值赋给新的块引用！
                        BlockTableRecord btr = tr3.GetObject(blockId, OpenMode.ForRead) as BlockTableRecord;
                        if (btr.HasAttributeDefinitions)
                        {
                            foreach (ObjectId id in btr)
                            {
                                DBObject obj = tr3.GetObject(id, OpenMode.ForRead);
                                AttributeDefinition attDef = obj as AttributeDefinition;
                                if (attDef != null && !attDef.Constant)
                                {
                                    using (AttributeReference attRef = new AttributeReference())
                                    {
                                        attRef.SetAttributeFromBlock(attDef, br.BlockTransform);
                                        if (!attDef.HasFields)
                                            attRef.TextString = ResolveAttributeValue(blockName, attDef, attributeData);
                                        br.AttributeCollection.AppendAttribute(attRef);
                                        tr3.AddNewlyCreatedDBObject(attRef, true);
                                    }
                                }
                            }
                        }
                        if (signState != null)
                        {
                            try
                            {
                                SignBlockSchema.ProtectDefinition(btr, tr3);
                                SignBlockSchema.SetState(br, signState);
                                SignBlockSchema.ProtectDefinition(btr, tr3);
                            }
                            catch (System.Exception ex)
                            {
                                ed.WriteMessage("\n[XYD 错误] " + ex.Message);
                                return;
                            }
                        }
                        if (titlePaper != null)
                        {
                            try { TitleFrameLibrary.SetPaper(br, blockName, titlePaper); }
                            catch (System.Exception ex)
                            {
                                ed.WriteMessage("\n[XYD 错误] " + ex.Message);
                                return;
                            }
                        }
                        tr3.Commit();
                    }
                    ed.WriteMessage($"\n[XYD] 成功插入 [{displayName}]。\n");
                }
            }
        }

        private static LibraryBlockData FindLibraryBlock(string[] libraryFiles, string blockName)
        {
            foreach (string libPath in libraryFiles)
            {
                using (Database extDb = new Database(false, true))
                {
                    try
                    {
                        extDb.ReadDwgFile(libPath, FileShare.Read, true, "");
                        using (Transaction extTr = extDb.TransactionManager.StartTransaction())
                        {
                            BlockTable extBt = extTr.GetObject(extDb.BlockTableId, OpenMode.ForRead) as BlockTable;
                            ObjectId resolvedId = ResolveLibraryBlock(extBt, extTr, blockName);
                            if (!resolvedId.IsNull)
                            {
                                ObjectId srcBlockId = resolvedId;
                                Dictionary<string, string> defaults = ReadAttributeDefaults(extTr, srcBlockId);
                                string actualName = ((BlockTableRecord)extTr.GetObject(srcBlockId, OpenMode.ForRead)).Name;
                                if (!actualName.Equals(SignBlockSchema.Definition, StringComparison.OrdinalIgnoreCase))
                                {
                                    foreach (var kvp in ReadLibraryReferenceAttributes(extTr, extDb, actualName))
                                        if (!defaults.ContainsKey(kvp.Key) || !string.IsNullOrWhiteSpace(kvp.Value))
                                            defaults[kvp.Key] = kvp.Value;
                                }

                                LibraryBlockData data = new LibraryBlockData
                                {
                                    Found = true,
                                    LibraryPath = libPath,
                                    AttributeDefaults = defaults
                                };
                                extTr.Commit();
                                return data;
                            }
                            extTr.Commit();
                        }
                    }
                    catch { }
                }
            }

            return new LibraryBlockData
            {
                Found = false,
                AttributeDefaults = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            };
        }

        private static Dictionary<string, string> ReadAttributeDefaults(Transaction tr, ObjectId blockId)
        {
            Dictionary<string, string> defaults = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            BlockTableRecord btr = tr.GetObject(blockId, OpenMode.ForRead) as BlockTableRecord;
            if (btr == null) return defaults;

            foreach (ObjectId id in btr)
            {
                AttributeDefinition attDef = tr.GetObject(id, OpenMode.ForRead) as AttributeDefinition;
                if (attDef == null || attDef.Constant) continue;
                defaults[attDef.Tag] = attDef.TextString ?? "";
            }

            return defaults;
        }

        private static Dictionary<string, string> ReadLibraryReferenceAttributes(Transaction tr, Database db, string blockName)
        {
            Dictionary<string, string> values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

            try
            {
                DBDictionary layoutDict = tr.GetObject(db.LayoutDictionaryId, OpenMode.ForRead) as DBDictionary;
                if (layoutDict == null) return values;

                foreach (DBDictionaryEntry entry in layoutDict)
                {
                    Layout layout = tr.GetObject(entry.Value, OpenMode.ForRead) as Layout;
                    if (layout == null) continue;

                    BlockTableRecord space = tr.GetObject(layout.BlockTableRecordId, OpenMode.ForRead) as BlockTableRecord;
                    if (space == null) continue;

                    foreach (ObjectId id in space)
                    {
                        BlockReference br = tr.GetObject(id, OpenMode.ForRead) as BlockReference;
                        if (br == null) continue;

                        string effectiveName = GetEffectiveBlockName(br, tr);
                        if (!effectiveName.Equals(blockName, StringComparison.OrdinalIgnoreCase)) continue;

                        foreach (ObjectId attId in br.AttributeCollection)
                        {
                            AttributeReference attRef = tr.GetObject(attId, OpenMode.ForRead) as AttributeReference;
                            if (attRef == null) continue;

                            string text = attRef.TextString ?? "";
                            if (!values.ContainsKey(attRef.Tag) || !string.IsNullOrWhiteSpace(text))
                            {
                                values[attRef.Tag] = text;
                            }
                        }
                    }
                }
            }
            catch { }

            return values;
        }

        private static bool ImportBlockDefinition(Database targetDb, string libraryPath, string blockName, DuplicateRecordCloning cloneMode, out string error)
        {
            error = null;

            try
            {
                using (Database extDb = new Database(false, true))
                {
                    extDb.ReadDwgFile(libraryPath, FileShare.Read, true, "");
                    using (Transaction extTr = extDb.TransactionManager.StartTransaction())
                    {
                        BlockTable extBt = extTr.GetObject(extDb.BlockTableId, OpenMode.ForRead) as BlockTable;
                        ObjectId resolvedId = ResolveLibraryBlock(extBt, extTr, blockName);
                        if (resolvedId.IsNull)
                        {
                            error = "母盘中不存在该图块。";
                            return false;
                        }

                        var sourceDefinition = (BlockTableRecord)extTr.GetObject(resolvedId, OpenMode.ForWrite);
                        if (sourceDefinition.Name != blockName) sourceDefinition.Name = blockName;
                        ObjectIdCollection ids = new ObjectIdCollection { resolvedId };
                        IdMapping mapping = new IdMapping();
                        targetDb.WblockCloneObjects(ids, targetDb.BlockTableId, mapping, cloneMode, false);
                        extTr.Commit();
                    }
                }
                return true;
            }
            catch (System.Exception ex)
            {
                error = ex.Message;
                return false;
            }
        }

        private static string ResolveAttributeValue(string blockName, AttributeDefinition attDef, LibraryBlockData libraryBlock)
        {
            string value = "";
            bool hasLibraryDefault = libraryBlock != null &&
                                     libraryBlock.AttributeDefaults != null &&
                                     libraryBlock.AttributeDefaults.TryGetValue(attDef.Tag, out value);

            if (!hasLibraryDefault) value = attDef.TextString ?? "";

            if (attDef.Tag.Equals("PAGESIZE", StringComparison.OrdinalIgnoreCase) && string.IsNullOrWhiteSpace(value))
            {
                string inferred = InferPageSizeFromBlockName(blockName);
                if (!string.IsNullOrWhiteSpace(inferred)) value = inferred;
            }

            return value ?? "";
        }

        private static ObjectId ResolveLibraryBlock(BlockTable blocks, Transaction tr, string requested)
        {
            if (blocks.Has(requested)) return blocks[requested];
            const string prefix = "XYD-TITLEBLOCK_";
            if (TitleFrameLibrary.IsNativeFrame(requested) || !requested.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                return ObjectId.Null;
            string suffix = requested.Substring(prefix.Length);
            string size = TitleBlockRecognitionSettings.ExtractPageSizeFromBlockName(suffix);
            bool cover = suffix.Contains("封面");
            var matches = new List<ObjectId>();
            foreach (ObjectId id in blocks)
            {
                var btr = (BlockTableRecord)tr.GetObject(id, OpenMode.ForRead);
                if (btr.IsLayout || btr.IsAnonymous || !btr.HasAttributeDefinitions || btr.Name.Contains("封面") != cover) continue;
                if (TitleFrameLibrary.IsNativeFrame(btr.Name)) continue;
                if (TitleBlockRecognitionSettings.ExtractPageSizeFromBlockName(btr.Name) != size) continue;
                bool title = false;
                foreach (ObjectId child in btr) { var a = tr.GetObject(child, OpenMode.ForRead) as AttributeDefinition; if (a != null && a.Tag.Equals("DRAWTITLE", StringComparison.OrdinalIgnoreCase)) title = true; }
                if (title) matches.Add(id);
            }
            if (matches.Count > 1) throw new InvalidOperationException("图库存在多个同图幅候选，请统一块名：" + requested);
            return matches.Count == 1 ? matches[0] : ObjectId.Null;
        }

        private static string InferPageSizeFromBlockName(string blockName)
        {
            const string prefix = "XYD-TITLEBLOCK_";
            if (string.IsNullOrWhiteSpace(blockName)) return "";
            if (!blockName.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) return "";
            string suffix = blockName.Substring(prefix.Length).Trim();
            string extracted = TitleBlockRecognitionSettings.ExtractPageSizeFromBlockName(suffix);
            return string.IsNullOrWhiteSpace(extracted) ? suffix : extracted;
        }

        private static string GetEffectiveBlockName(BlockReference br, Transaction tr)
        {
            try
            {
                if (br.IsDynamicBlock)
                {
                    BlockTableRecord dynamicBtr = tr.GetObject(br.DynamicBlockTableRecord, OpenMode.ForRead) as BlockTableRecord;
                    if (dynamicBtr != null) return dynamicBtr.Name;
                }
            }
            catch { }

            return br.Name;
        }

        private class LibraryBlockData
        {
            public bool Found { get; set; }
            public string LibraryPath { get; set; }
            public Dictionary<string, string> AttributeDefaults { get; set; }
        }
    }
}
