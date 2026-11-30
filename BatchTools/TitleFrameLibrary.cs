using System;
using System.Collections.Generic;
using Autodesk.AutoCAD.DatabaseServices;

namespace XYDSignTool
{
    internal static class TitleFrameLibrary
    {
        private const string Prefix = "XYD-TITLEBLOCK_";
        internal const string SizeProperty = "图幅";
        private const string DynamicSuffix = "_V16_R2";
        private const string PreviousDynamicSuffix = "_V16";

        private static readonly Dictionary<string, string[]> Formats = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase)
        {
            ["A0"] = new[] { "A0", "A0+0.25", "A0+0.5" },
            ["A1"] = new[] { "A1", "A1+0.25", "A1+0.5", "A1+0.75", "A1+1" },
            ["A2"] = new[] { "A2", "A2+0.25", "A2+0.5", "A2+0.75", "A2+1", "A2+1.25", "A2+1.5", "A2+1.75", "A2+2" },
            ["A3"] = new[] { "A3", "A3+0.25", "A3+0.5" },
            ["A4"] = new[] { "A4" },
            ["A2_COVER"] = new[] { "A2" }
        };

        internal static bool TryGetInsertion(string request, out string definition, out string paper)
        {
            definition = request;
            paper = null;
            if (request == null || !request.StartsWith(Prefix, StringComparison.OrdinalIgnoreCase)) return false;
            var key = request.Substring(Prefix.Length).ToUpperInvariant();
            string family = key == "A2封面" ? "A2_COVER" : key.Length >= 2 ? key.Substring(0, 2) : key;
            if (!Formats.TryGetValue(family, out var supported)) return false;
            string size = family == "A2_COVER" ? "A2" : key;
            if (Array.IndexOf(supported, size) < 0) return false;

            definition = Prefix + family + DynamicSuffix;
            paper = size;
            return true;
        }

        internal static bool IsNativeFrame(string name) => TryGetFormats(name, out _);

        private static bool TryGetFormats(string name, out string[] formats)
        {
            formats = null;
            if (name == null || !name.StartsWith(Prefix, StringComparison.OrdinalIgnoreCase)) return false;
            string suffix = name.EndsWith(DynamicSuffix, StringComparison.OrdinalIgnoreCase) ? DynamicSuffix : PreviousDynamicSuffix;
            return name.Length > Prefix.Length + suffix.Length && name.EndsWith(suffix, StringComparison.OrdinalIgnoreCase)
                && Formats.TryGetValue(name.Substring(Prefix.Length, name.Length - Prefix.Length - suffix.Length), out formats);
        }

        internal static string ReadPaper(BlockReference block, string name)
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
            if (ReadPaper(block, name) == size) return;
            foreach (DynamicBlockReferenceProperty property in block.DynamicBlockReferencePropertyCollection)
            {
                if (property.PropertyName != SizeProperty || property.ReadOnly) continue;
                property.Value = size;
                if (ReadPaper(block, name) == size) return;
                break;
            }
            throw new InvalidOperationException("图框图库中的图幅状态不可用：" + size);
        }
    }
}
