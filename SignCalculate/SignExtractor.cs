using System;
using System.Collections.Generic;
using System.IO;
using System.Globalization;
using System.Linq;
using System.Runtime.Serialization.Json;
using System.Text;
using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.Runtime;

namespace XYDSignTool
{
    internal static class SignBlockSchema
    {
        internal const string Definition = "XYD-SIGNBLOCK_DYNAMIC_1TO1";
        internal const double DefaultInsertionScale = 300.0;
        private const string PreviousDefinition = "XYD-SIGNBLOCK_DYNAMIC";
        internal const string Visibility = "可见性";
        internal const string CountTag = "--XYDISCOUNT";
        internal const string Prefix = "XYD-SIGNBLOCK_";

        internal static bool TryClassify(BlockReference block, string name, IDictionary<string, string> tags,
            out string state, out bool bilingual)
        {
            bool knownDynamic = name.Equals(Definition, StringComparison.OrdinalIgnoreCase) ||
                                name.Equals(PreviousDefinition, StringComparison.OrdinalIgnoreCase);
            bool hasDynamicTags = false;
            if (!knownDynamic)
                foreach (char key in "ADEFG")
                    if (HasSignTags(tags, key + "_", key == 'D'))
                    {
                        hasDynamicTags = true;
                        break;
                    }

            state = knownDynamic || hasDynamicTags ? ReadState(block) : null;
            if (state != null && (knownDynamic || HasSignTags(tags, state.Substring(0, 1) + "_", state == "D型")))
            {
                bilingual = state == "D型";
                return true;
            }

            state = null;
            bool knownLegacy = name.StartsWith(Prefix, StringComparison.OrdinalIgnoreCase);
            if (knownLegacy && name.Length == Prefix.Length + 1 && "ABCDEFG".IndexOf(char.ToUpperInvariant(name[Prefix.Length])) >= 0)
            {
                bilingual = name.Equals(Prefix + "D", StringComparison.OrdinalIgnoreCase);
                return true;
            }

            bilingual = HasSignTags(tags, "", true);
            return !knownDynamic && (knownLegacy || bilingual || HasSignTags(tags, "", false));
        }

        private static bool HasSignTags(IDictionary<string, string> tags, string prefix, bool bilingual)
        {
            return tags.ContainsKey(prefix + "--XYDNAME") && tags.ContainsKey(prefix + "XYD-NUMBER") &&
                (bilingual
                    ? tags.ContainsKey(prefix + "XYD-CNSIZE") && tags.ContainsKey(prefix + "XYD-ENSIZE")
                    : tags.ContainsKey(prefix + "XYD-SIZE"));
        }

        internal static int ProtectDefinition(BlockTableRecord definition, Transaction tr)
        {
            if (definition.IsLayout || definition.IsFromExternalReference || definition.IsFromOverlayReference ||
                definition.IsDependent) return 0;

            int changed = ProtectRecord(definition);
            if (definition.IsDynamicBlock)
                foreach (ObjectId id in definition.GetAnonymousBlockIds())
                    if (tr.GetObject(id, OpenMode.ForRead, false) is BlockTableRecord representation)
                        changed += ProtectRecord(representation);
            return changed;
        }

        private static int ProtectRecord(BlockTableRecord definition)
        {
            if (!definition.Explodable) return 0;
            if (!definition.IsWriteEnabled) definition.UpgradeOpen();
            definition.Explodable = false;
            return 1;
        }

        internal static string ResolveTag(string tag, string state)
        {
            return string.IsNullOrEmpty(tag) || string.IsNullOrEmpty(state) || tag == CountTag
                ? tag : state.Substring(0, 1) + "_" + tag;
        }

        internal static string ReadState(BlockReference block)
        {
            if (!block.IsDynamicBlock) return null;
            foreach (DynamicBlockReferenceProperty property in block.DynamicBlockReferencePropertyCollection)
                if (property.PropertyName == Visibility && property.Value is string state && IsState(state))
                    return state;
            return null;
        }

        internal static void SetState(BlockReference block, string state)
        {
            if (block.IsDynamicBlock && IsState(state))
                foreach (DynamicBlockReferenceProperty property in block.DynamicBlockReferencePropertyCollection)
                    if (!property.ReadOnly && property.PropertyName == Visibility)
                    {
                        if (!Equals(property.Value, state)) property.Value = state;
                        if (ReadState(block) == state) return;
                        break;
                    }
            throw new InvalidOperationException("图库中的标识动态图块缺少可见性状态：" + state);
        }

        internal static bool IsState(string state)
        {
            return state != null && state.Length == 2 && state[1] == '型' && "ADEFG".IndexOf(state[0]) >= 0;
        }
    }

    public static class SignExtractor
    {
        public static List<SignItem> ExtractFromDatabase(Database db)
        {
            return ExtractFromDatabase(db, false);
        }

        public static List<SignItem> ExtractFromDatabase(Database db, bool includeExcluded)
        {
            List<SignItem> results = new List<SignItem>();
            using (Transaction tr = db.TransactionManager.StartTransaction())
            {
                BlockTable bt = tr.GetObject(db.BlockTableId, OpenMode.ForRead) as BlockTable;
                BlockTableRecord ms = tr.GetObject(bt[BlockTableRecord.ModelSpace], OpenMode.ForRead) as BlockTableRecord;

                results.AddRange(ExtractFromBlockTableRecord(db, ms, tr, includeExcluded));
                tr.Commit();
            }
            return results;
        }

        public static List<SignItem> ExtractExternalDatabase(string dwgPath)
        {
            List<SignItem> results = new List<SignItem>();
            if (!File.Exists(dwgPath)) return results;

            using (Database extDb = new Database(false, true))
            {
                try
                {
                    extDb.ReadDwgFile(dwgPath, FileShare.Read, true, "");
                    results.AddRange(ExtractFromDatabase(extDb));
                    foreach (var item in results)
                    {
                        item.ObjId = ObjectId.Null;
                        item.SourceRecord.ObjectId = ObjectId.Null;
                        item.SourceRecord.OpenDatabase = null;
                        item.SourceRecord.FilePath = Path.GetFullPath(dwgPath);
                    }
                }
                catch (System.Exception) { }
            }
            return results;
        }

        public static List<SignItem> ReadJson(string jsonPath)
        {
            var serializer = new DataContractJsonSerializer(typeof(List<Dictionary<string, object>>), new DataContractJsonSerializerSettings { UseSimpleDictionaryFormat = true });
            using (var stream = new MemoryStream(Encoding.UTF8.GetBytes(File.ReadAllText(jsonPath, Encoding.UTF8))))
            {
                var raw = (List<Dictionary<string, object>>)serializer.ReadObject(stream);
                if (raw == null) throw new InvalidDataException("JSON 数据库应为记录数组。");
                return raw.Select(r => FormatJsonToItem(r.ToDictionary(k => k.Key, k => Convert.ToString(k.Value, CultureInfo.InvariantCulture), StringComparer.OrdinalIgnoreCase))).ToList();
            }
        }

        private static SignItem FormatJsonToItem(Dictionary<string, string> raw)
        {
            SignItem item = new SignItem
            {
                ObjId = ObjectId.Null, // 外部导入的 JSON 没有实体 ID
                BlockName = string.IsNullOrEmpty(GetDictValue(raw, "BLOCKNAME")) ? "EXT_JSON" : GetDictValue(raw, "BLOCKNAME"),
                Mode = string.IsNullOrEmpty(GetDictValue(raw, "MODE")) ? "NORMAL" : GetDictValue(raw, "MODE"),
                Area = GetDictValue(raw, "AREA"),
                No = GetDictValue(raw, "NO"),
                Name = GetDictValue(raw, "NAME"),
                InstallType = GetDictValue(raw, "TYPE"),
                Width = double.TryParse(GetDictValue(raw, "WIDTH"), NumberStyles.Float, CultureInfo.InvariantCulture, out double w) ? w : 0,
                Height = double.TryParse(GetDictValue(raw, "HEIGHT"), NumberStyles.Float, CultureInfo.InvariantCulture, out double h) ? h : 0,
                Thickness = GetDictValue(raw, "THICKNESS"),
                Weight = GetDictValue(raw, "WEIGHT"),
                Qty = int.TryParse(GetDictValue(raw, "QTY"), out int q) ? q : 1,
                Tech = GetDictValue(raw, "TECH"),
                Power = GetDictValue(raw, "POWER"),
                Remarks = GetDictValue(raw, "REMARKS"),
                IsCount = NormalizeCountValue(GetDictValue(raw, "ISCOUNT")),
                CategoryId = int.TryParse(GetDictValue(raw, "CATEGORY_ID"), out int category) ? category : 0,
                BasePrice = double.TryParse(GetDictValue(raw, "BASEPRICE"), NumberStyles.Float, CultureInfo.InvariantCulture, out double price) ? price : 0
            };
            return item;
        }

        internal static int ProtectLocalSigns(Database db)
        {
            using (var tr = db.TransactionManager.StartTransaction())
            {
                var blocks = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
                var matched = new HashSet<ObjectId>();
                foreach (ObjectId ownerId in blocks)
                {
                    var owner = (BlockTableRecord)tr.GetObject(ownerId, OpenMode.ForRead);
                    if (owner.IsFromExternalReference || owner.IsFromOverlayReference || owner.IsDependent) continue;
                    foreach (ObjectId id in owner)
                    {
                        if (!(tr.GetObject(id, OpenMode.ForRead) is BlockReference block)) continue;
                        var definitionId = block.IsDynamicBlock ? block.DynamicBlockTableRecord : block.BlockTableRecord;
                        if (matched.Contains(definitionId)) continue;
                        if (SignBlockSchema.TryClassify(block, GetEffectiveBlockName(block, tr), GetAttributes(block, tr), out _, out _))
                            matched.Add(definitionId);
                    }
                }

                int changed = 0;
                foreach (var id in matched)
                    changed += SignBlockSchema.ProtectDefinition((BlockTableRecord)tr.GetObject(id, OpenMode.ForRead), tr);
                tr.Commit();
                return changed;
            }
        }

        private static List<SignItem> ExtractFromBlockTableRecord(Database db, BlockTableRecord btr, Transaction tr, bool includeExcluded)
        {
            List<SignItem> items = new List<SignItem>();
            foreach (ObjectId id in btr)
            {
                DBObject dbObj = tr.GetObject(id, OpenMode.ForRead);
                BlockReference br = dbObj as BlockReference;

                if (br != null)
                {
                    string blockName = GetEffectiveBlockName(br, tr);
                    var attrDict = GetAttributes(br, tr);
                    if (SignBlockSchema.TryClassify(br, blockName, attrDict, out string state, out bool bilingual))
                    {
                        if (!includeExcluded && NormalizeCountValue(GetDictValue(attrDict, SignBlockSchema.CountTag)) == "否") continue;
                        if (state != null)
                        {
                            string prefix = state.Substring(0, 1) + "_";
                            var active = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                            {
                                [SignBlockSchema.CountTag] = GetDictValue(attrDict, SignBlockSchema.CountTag)
                            };
                            foreach (var attribute in attrDict)
                                if (attribute.Key.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                                    active[attribute.Key.Substring(prefix.Length)] = attribute.Value;
                            attrDict = active;
                        }

                        string areaName = attrDict.ContainsKey("--XYDAREA") ? attrDict["--XYDAREA"] : "未分配区域";
                        if (string.IsNullOrEmpty(areaName)) areaName = "未分配区域";

                        if (bilingual)
                        {
                            // ★ 修正：传入 id (实体的 ObjectId)
                            items.Add(BuildItem(db, tr, br, blockName, attrDict, areaName, "CN", state));
                            items.Add(BuildItem(db, tr, br, blockName, attrDict, areaName, "EN", state));
                        }
                        else
                        {
                            items.Add(BuildItem(db, tr, br, blockName, attrDict, areaName, "NORMAL", state));
                        }
                    }
                }
            }
            return items;
        }

        private static SignItem BuildItem(Database db, Transaction tr, BlockReference block, string blockName,
            Dictionary<string, string> attrs, string area, string mode, string state)
        {
            var record = AttributeMappingService.Capture(db, db.Filename, "Model", block, tr);
            record.Mode = mode;
            record.SignState = state;
            SignItem item = new SignItem
            {
                ObjId = block.ObjectId,
                SourceRecord = record,
                BlockName = blockName,
                Mode = mode,
                Area = area,
                No = GetDictValue(attrs, "XYD-NUMBER"),
                InstallType = GetDictValue(attrs, "XYD-TYPE"),
                Tech = GetDictValue(attrs, "XYD-TECH"),
                Power = GetDictValue(attrs, "XYD-POWER"),
                Weight = GetDictValue(attrs, "XYD-WEIGHT"),
                Remarks = GetDictValue(attrs, "XYD-REMARKS"),
                IsCount = NormalizeCountValue(GetDictValue(attrs, "--XYDISCOUNT"))
            };

            string name = GetDictValue(attrs, "--XYDNAME");
            string sizeStr = "";
            string qtyStr = "";

            if (mode == "CN")
            {
                item.Name = name + "中文";
                sizeStr = GetDictValue(attrs, "XYD-CNSIZE");
                qtyStr = GetDictValue(attrs, "XYD-CNQTY");
                item.Qty = ParseQty(qtyStr, item.No);
            }
            else if (mode == "EN")
            {
                item.Name = name + "英文";
                sizeStr = GetDictValue(attrs, "XYD-ENSIZE");
                qtyStr = GetDictValue(attrs, "XYD-ENQTY");
                item.Qty = ParseQty(qtyStr, item.No);
            }
            else
            {
                item.Name = name;
                sizeStr = GetDictValue(attrs, "XYD-SIZE");
                qtyStr = GetDictValue(attrs, "XYD-QTY");
                item.Qty = ParseQty(qtyStr, item.No);
            }

            ParseSize(sizeStr, item);
            return item;
        }

        private static void ParseSize(string sizeStr, SignItem item)
        {
            if (string.IsNullOrEmpty(sizeStr)) return;
            string[] parts = sizeStr.Split('*');
            if (parts.Length >= 1 && double.TryParse(parts[0], out double w)) item.Width = w;
            if (parts.Length >= 2 && double.TryParse(parts[1], out double h)) item.Height = h;
            if (parts.Length >= 3) item.Thickness = parts[2];
        }

        private static int ParseQty(string qtyStr, string numberStr)
        {
            if (!string.IsNullOrEmpty(qtyStr) && int.TryParse(qtyStr, out int q)) return q;
            if (!string.IsNullOrEmpty(numberStr) && numberStr.Contains("~"))
            {
                string[] parts = numberStr.Split('~');
                if (parts.Length == 2)
                {
                    int startNum = ExtractEndNumber(parts[0]);
                    int endNum = ExtractEndNumber(parts[1]);
                    if (startNum != -1 && endNum != -1 && endNum >= startNum)
                    {
                        return (endNum - startNum) + 1;
                    }
                }
            }
            return 1;
        }

        private static int ExtractEndNumber(string str)
        {
            if (string.IsNullOrEmpty(str)) return -1;
            string numStr = "";
            for (int i = str.Length - 1; i >= 0; i--)
            {
                if (char.IsDigit(str[i])) numStr = str[i] + numStr;
                else break;
            }
            if (numStr.Length > 0 && int.TryParse(numStr, out int res)) return res;
            return -1;
        }

        private static string GetEffectiveBlockName(BlockReference br, Transaction tr)
        {
            if (br.IsDynamicBlock)
            {
                BlockTableRecord btr = tr.GetObject(br.DynamicBlockTableRecord, OpenMode.ForRead) as BlockTableRecord;
                return btr.Name;
            }
            return br.Name;
        }

        private static Dictionary<string, string> GetAttributes(BlockReference br, Transaction tr)
        {
            var dict = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (ObjectId attId in br.AttributeCollection)
            {
                AttributeReference attRef = tr.GetObject(attId, OpenMode.ForRead) as AttributeReference;
                if (attRef != null) dict[attRef.Tag] = (attRef.TextString ?? "").Trim();
            }
            return dict;
        }

        private static string GetDictValue(Dictionary<string, string> dict, string key)
        {
            return dict.ContainsKey(key) ? dict[key] : "";
        }

        private static string NormalizeCountValue(string value)
        {
            return string.Equals((value ?? "").Trim(), "否", StringComparison.OrdinalIgnoreCase) ? "否" : "是";
        }
    }
}
