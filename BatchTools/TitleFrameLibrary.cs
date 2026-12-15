using System;
using System.Collections.Generic;
using Autodesk.AutoCAD.DatabaseServices;

namespace XYDSignTool
{
    internal static class TitleFrameLibrary
    {
        private const string Prefix = "XYD-TITLEBLOCK_";
        internal const string SizeProperty = "图幅";
        private const string DynamicSuffix = "_V16_R4";
        private const string CoverFamily = "COVER";
        private const string PreviousCoverFamily = "A2_COVER";
        private static readonly string[] DynamicSuffixes = { DynamicSuffix, "_V16_R3", "_V16_R2", "_V16" };

        private static readonly Dictionary<string, string[]> Formats = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase)
        {
            ["A0"] = new[] { "A0", "A0+0.25", "A0+0.5" },
            ["A1"] = new[] { "A1", "A1+0.25", "A1+0.5", "A1+0.75", "A1+1" },
            ["A2"] = new[] { "A2", "A2+0.25", "A2+0.5", "A2+0.75", "A2+1", "A2+1.25", "A2+1.5", "A2+1.75", "A2+2" },
            ["A3"] = new[] { "A3", "A3+0.25", "A3+0.5" },
            ["A4"] = new[] { "A4" },
            [CoverFamily] = new[] { "A2横向", "A4竖向", "A4横向", "A3横向", "A1横向", "A0横向" },
            [PreviousCoverFamily] = new[] { "A2" }
        };

        internal static bool TryGetInsertion(string request, out string definition, out string paper)
        {
            definition = request;
            paper = null;
            if (request == null || !request.StartsWith(Prefix, StringComparison.OrdinalIgnoreCase)) return false;
            var key = request.Substring(Prefix.Length).ToUpperInvariant();
            bool isCover = key == CoverFamily || key == "封面" || key.EndsWith("封面", StringComparison.Ordinal);
            string family = isCover ? CoverFamily : key.Length >= 2 ? key.Substring(0, 2) : key;
            if (!Formats.TryGetValue(family, out var supported)) return false;
            string size = key;
            if (isCover)
                size = key == CoverFamily || key == "封面" || key == "A2封面"
                    ? supported[0] : key.Substring(0, key.Length - "封面".Length);
            if (Array.IndexOf(supported, size) < 0) return false;

            definition = Prefix + family + DynamicSuffix;
            paper = size;
            return true;
        }

        internal static bool IsNativeFrame(string name) => TryGetFormats(name, out _);

        internal static bool IsCover(string name) => IsNativeFrame(name) &&
            (name.StartsWith(Prefix + CoverFamily + "_", StringComparison.OrdinalIgnoreCase) ||
             name.StartsWith(Prefix + PreviousCoverFamily + "_", StringComparison.OrdinalIgnoreCase));

        internal static string OriginalLibrarySample(string name, string size)
        {
            if (IsCover(name)) return "MyTitleBlock_A2封面";
            if (size == "A4") return Prefix + size;
            if (size == "A1+0.75") return size;
            return "MyTitleBlock_" + size;
        }

        private static bool TryGetFormats(string name, out string[] formats)
        {
            formats = null;
            if (name == null || !name.StartsWith(Prefix, StringComparison.OrdinalIgnoreCase)) return false;
            foreach (string suffix in DynamicSuffixes)
                if (name.Length > Prefix.Length + suffix.Length && name.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
                    return Formats.TryGetValue(name.Substring(Prefix.Length, name.Length - Prefix.Length - suffix.Length), out formats);
            return false;
        }

        internal static string ReadPaper(BlockReference block, string name)
        {
            string state = ReadState(block, name);
            return IsCover(name) && state.Length > 2 ? state.Substring(0, 2) : state;
        }

        private static string ReadState(BlockReference block, string name)
        {
            if (!block.IsDynamicBlock || !TryGetFormats(name, out var supported)) return "";
            if (supported.Length == 1) return supported[0];
            foreach (DynamicBlockReferenceProperty property in block.DynamicBlockReferencePropertyCollection)
                if (property.PropertyName == SizeProperty && property.Value is string size && Array.IndexOf(supported, size) >= 0)
                    return size;
            return "";
        }

        internal static void SetPaper(BlockReference block, string name, string size)
        {
            if (ReadState(block, name) == size) return;
            foreach (DynamicBlockReferenceProperty property in block.DynamicBlockReferencePropertyCollection)
            {
                if (property.PropertyName != SizeProperty || property.ReadOnly) continue;
                property.Value = size;
                if (ReadState(block, name) == size) return;
                break;
            }
            throw new InvalidOperationException("图框图库中的图幅状态不可用：" + size);
        }
    }
}
