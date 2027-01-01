using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.EditorInput;
using Autodesk.AutoCAD.Geometry;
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

            InsertBlockFromLibraryCore(blockName, new[] { sourceDwgPath }, promptOnDuplicate, isCustomLibrary: true);
        }

        private static void InsertBlockFromLibraryCore(string blockName, string[] libraryFiles, bool promptOnDuplicate,
            string signState = null, string titlePaper = null, bool isCustomLibrary = false)
        {
            var doc = Application.DocumentManager.MdiActiveDocument;
            if (doc == null || string.IsNullOrWhiteSpace(blockName)) return;
            var db = doc.Database;
            var ed = doc.Editor;

            bool isTitleBlock = titlePaper == null && blockName.StartsWith("XYD-TITLEBLOCK_", StringComparison.OrdinalIgnoreCase);
            string layerSample = titlePaper == null ? null : TitleFrameLibrary.OriginalLibrarySample(blockName, titlePaper);
            LibraryBlockData libraryBlock = FindLibraryBlock(libraryFiles, blockName, layerSample);
            if (isCustomLibrary && !libraryBlock.Found)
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

                bool isolated = isCustomLibrary && libraryBlock.NativeFrame;
                if (promptOnDuplicate && !isolated)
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

                string displayName = titlePaper ?? (signState == null ? blockName : signState + "标识");
                var pointOptions = new PromptPointOptions($"\n请指定 [{displayName}] 的插入点: ");
                PromptPointResult point = ed.GetPoint(pointOptions);
                if (point.Status != PromptStatus.OK) return;

                try
                {
                    using (Transaction tr = db.TransactionManager.StartTransaction())
                    {
                        ObjectId insertionLayer = ObjectId.Null;
                        // 自定义图块按同名提示结果导入或保留现有定义。
                        if (isolated)
                            blockId = FrameUpgrade.Import(db, libraryBlock.LibraryPath, blockName);
                        else if (shouldImport)
                        {
                            if (!libraryBlock.Found)
                            {
                                if (blockId.IsNull)
                                    throw new InvalidOperationException($"扫描了所有母盘，均未找到图块 '{blockName}'。");

                                ed.WriteMessage($"\n[XYD 警告] 未找到图块母盘，已使用当前图纸中的旧定义插入 '{blockName}'。\n");
                            }
                            else if (!CloneLibraryBlockDefinition(db, libraryBlock.LibraryPath, blockName, cloneMode,
                                true, out string importError))
                            {
                                if (blockId.IsNull || isCustomLibrary)
                                    throw new InvalidOperationException($"导入图块 '{blockName}' 失败: {importError}");

                                ed.WriteMessage($"\n[XYD 警告] 刷新图块定义失败，将使用当前图纸中的旧定义: {importError}\n");
                            }

                            var blocks = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
                            if (!blocks.Has(blockName))
                                throw new InvalidOperationException($"导入后仍找不到图块 '{blockName}'。");
                            blockId = blocks[blockName];
                        }

                        // Clone dependencies first. Only fetch a separate layer if the block did not bring it over.
                        if (libraryBlock.Found)
                            insertionLayer = ResolveInsertionLayer(db, tr, libraryBlock);
                        var placement = signState != null || titlePaper != null
                            ? ed.CurrentUserCoordinateSystem : Matrix3d.Identity;
                        AppendLibraryBlock(db, tr, point.Value, placement, blockId, insertionLayer, blockName,
                            attributeData, signState, titlePaper);
                        tr.Commit();
                    }

                    ed.WriteMessage($"\n[XYD] 成功插入 [{displayName}]。\n");
                }
                catch (System.Exception ex)
                {
                    ed.WriteMessage("\n[XYD 错误] " + ex.Message);
                }
            }
        }

        private static void AppendLibraryBlock(Database db, Transaction tr, Point3d point, Matrix3d placement,
            ObjectId blockId, ObjectId layerId, string blockName, LibraryBlockData attributeData,
            string signState, string titlePaper)
        {
            var currentSpace = (BlockTableRecord)tr.GetObject(db.CurrentSpaceId, OpenMode.ForWrite);
            using (var block = new BlockReference(point, blockId))
            {
                currentSpace.AppendEntity(block);
                tr.AddNewlyCreatedDBObject(block, true);
                if (!layerId.IsNull) block.SetLayerId(layerId, true);
                if (signState != null) block.ScaleFactors = new Scale3d(SignBlockSchema.DefaultInsertionScale);

                var definition = (BlockTableRecord)tr.GetObject(blockId, OpenMode.ForRead);
                if (definition.HasAttributeDefinitions)
                {
                    foreach (ObjectId id in definition)
                    {
                        var attributeDefinition = tr.GetObject(id, OpenMode.ForRead) as AttributeDefinition;
                        if (attributeDefinition == null || attributeDefinition.Constant) continue;

                        using (var attribute = new AttributeReference())
                        {
                            attribute.SetAttributeFromBlock(attributeDefinition, block.BlockTransform);
                            if (!attributeDefinition.HasFields && !attribute.IsMTextAttribute)
                                attribute.TextString = ResolveAttributeValue(blockName, attributeDefinition, attributeData);
                            block.AttributeCollection.AppendAttribute(attribute);
                            tr.AddNewlyCreatedDBObject(attribute, true);
                        }
                    }
                }

                if (signState != null)
                {
                    SignBlockSchema.ProtectDefinition(definition, tr);
                    SignBlockSchema.SetState(block, signState);
                    SignBlockSchema.ProtectDefinition(definition, tr);
                }
                if (titlePaper != null) TitleFrameLibrary.SetPaper(block, blockName, titlePaper);

                // 属性实例附加后随块引用一起从插入平面变换到 WCS。
                if (!placement.IsEqualTo(Matrix3d.Identity)) block.TransformBy(placement);
            }
        }

        private static LibraryBlockData FindLibraryBlock(string[] libraryFiles, string blockName, string layerSample)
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
                                var definition = (BlockTableRecord)extTr.GetObject(resolvedId, OpenMode.ForRead);
                                Dictionary<string, string> defaults = ReadAttributeDefaults(extTr, resolvedId);
                                bool readReferenceAttributes = !definition.Name.Equals(SignBlockSchema.Definition, StringComparison.OrdinalIgnoreCase);
                                var referenceLayers = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                                foreach (var kvp in ReadLibraryReferences(extTr, extDb, resolvedId, readReferenceAttributes, referenceLayers))
                                    if (!defaults.ContainsKey(kvp.Key) || !string.IsNullOrWhiteSpace(kvp.Value))
                                        defaults[kvp.Key] = kvp.Value;
                                if (referenceLayers.Count == 0 && layerSample != null && extBt.Has(layerSample))
                                    ReadLibraryReferences(extTr, extDb, extBt[layerSample], false, referenceLayers);

                                LibraryBlockData data = new LibraryBlockData
                                {
                                    Found = true,
                                    NativeFrame = FrameTemplate.Read(definition, extTr)?.LayoutVersion >= 3,
                                    LibraryPath = libPath,
                                    AttributeDefaults = defaults,
                                    InsertionLayer = FindInsertionLayer(extTr, definition, referenceLayers)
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

        private static Dictionary<string, string> ReadLibraryReferences(Transaction tr, Database db, ObjectId definitionId,
            bool readAttributes, HashSet<string> layers)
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

                        ObjectId effectiveId = br.IsDynamicBlock ? br.DynamicBlockTableRecord : br.BlockTableRecord;
                        if (effectiveId != definitionId) continue;
                        layers?.Add(br.Layer);
                        if (!readAttributes) continue;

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

        private static string FindInsertionLayer(Transaction tr, BlockTableRecord definition, HashSet<string> referenceLayers)
        {
            if (referenceLayers.Count == 1)
            {
                foreach (string layer in referenceLayers) return layer;
            }

            string candidate = null;
            foreach (ObjectId id in definition)
            {
                var entity = tr.GetObject(id, OpenMode.ForRead) as Entity;
                if (entity == null || entity.Layer == "0") continue;
                if (candidate != null && !candidate.Equals(entity.Layer, StringComparison.OrdinalIgnoreCase))
                    return "0";
                candidate = entity.Layer;
            }
            return candidate ?? "0";
        }

        private static ObjectId ResolveInsertionLayer(Database target, Transaction tr, LibraryBlockData libraryBlock)
        {
            string name = libraryBlock.InsertionLayer;
            var layers = (LayerTable)tr.GetObject(target.LayerTableId, OpenMode.ForRead);
            if (layers.Has(name)) return layers[name];

            using (var source = new Database(false, true))
            {
                source.ReadDwgFile(libraryBlock.LibraryPath, FileShare.Read, true, "");
                source.CloseInput(true);
                using (Transaction sourceTr = source.TransactionManager.StartTransaction())
                {
                    var sourceLayers = (LayerTable)sourceTr.GetObject(source.LayerTableId, OpenMode.ForRead);
                    if (!sourceLayers.Has(name))
                        throw new InvalidOperationException($"图库中找不到插入图层 [{name}]。");

                    ObjectId sourceLayer = sourceLayers[name];
                    sourceTr.Commit();
                    using (var mapping = new IdMapping())
                    {
                        source.WblockCloneObjects(new ObjectIdCollection { sourceLayer }, target.LayerTableId,
                            mapping, DuplicateRecordCloning.Ignore, false);
                        ObjectId targetLayer = mapping[sourceLayer].Value;
                        if (targetLayer.IsNull)
                            throw new InvalidOperationException($"无法导入插入图层 [{name}]。");
                        return targetLayer;
                    }
                }
            }
        }

        private static bool ImportBlockDefinition(Database targetDb, string libraryPath, string blockName, DuplicateRecordCloning cloneMode, out string error)
        {
            return CloneLibraryBlockDefinition(targetDb, libraryPath, blockName, cloneMode, false, out error);
        }

        private static bool CloneLibraryBlockDefinition(Database targetDb, string libraryPath, string blockName,
            DuplicateRecordCloning cloneMode, bool preserveTargetLayers, out string error)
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

                        var sourceDefinition = (BlockTableRecord)extTr.GetObject(resolvedId, OpenMode.ForRead);
                        if (sourceDefinition.Name != blockName) { sourceDefinition.UpgradeOpen(); sourceDefinition.Name = blockName; }
                        ObjectIdCollection ids = new ObjectIdCollection { resolvedId };
                        using (var mapping = new IdMapping())
                        {
                            if (preserveTargetLayers && cloneMode == DuplicateRecordCloning.Replace)
                                MapExistingLayers(extDb, extTr, targetDb, mapping);
                            extTr.Commit();
                            extDb.CloseInput(true);
                            extDb.WblockCloneObjects(ids, targetDb.BlockTableId, mapping, cloneMode, false);
                        }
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

        private static void MapExistingLayers(Database source, Transaction sourceTr, Database target, IdMapping mapping)
        {
            // Replace 也会覆盖块的依赖项。先映射同名图层，继续使用目标图纸的图层记录。
            var sourceLayers = (LayerTable)sourceTr.GetObject(source.LayerTableId, OpenMode.ForRead);
            using (var targetTr = target.TransactionManager.StartTransaction())
            {
                var targetLayers = (LayerTable)targetTr.GetObject(target.LayerTableId, OpenMode.ForRead);
                foreach (ObjectId id in sourceLayers)
                {
                    var layer = (LayerTableRecord)sourceTr.GetObject(id, OpenMode.ForRead);
                    if (targetLayers.Has(layer.Name))
                        mapping.Add(new IdPair(id, targetLayers[layer.Name], false, false, true));
                }
                targetTr.Commit();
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

        private class LibraryBlockData
        {
            public bool Found { get; set; }
            public bool NativeFrame { get; set; }
            public string LibraryPath { get; set; }
            public Dictionary<string, string> AttributeDefaults { get; set; }
            public string InsertionLayer { get; set; }
        }
    }
}
