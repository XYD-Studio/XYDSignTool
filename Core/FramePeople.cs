using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace XYDSignTool
{
    internal static class FramePeople
    {
        static readonly Regex Separators = new Regex("([,，;；、])");
        static readonly Regex Id = new Regex(@"[0-9０-９]+$");
        internal static string Key(string v) => Regex.Replace(v ?? "", @"\s+", "").Normalize(System.Text.NormalizationForm.FormKC);
        internal static string Name(string v) => Id.Replace(Key(v), "");
        internal static string[] Split(string v) => Separators.Split(v ?? "").Where(x => !Separators.IsMatch(x))
            .Select(x => x.Trim()).Where(x => x.Length != 0).ToArray();
        internal static string[] Keys(string v) => Split(v).Select(Key).ToArray();
        internal static string Display(string v) => Regex.Replace(v ?? "", @"[0-9０-９]+(?=\s*(?:[,，;；、]|$))", "");
        internal static string Replace(string v, int index, string identity)
        {
            int n = 0;
            return Regex.Replace(v, @"[^,，;；、]+", m =>
            {
                if (string.IsNullOrWhiteSpace(m.Value) || n++ != index) return m.Value;
                string body = m.Value.TrimEnd();
                return Display(body) + Key(identity).Substring(Name(identity).Length) + m.Value.Substring(body.Length);
            });
        }
        internal static string Restore(string input, string saved)
        {
            var names = Split(input);
            var original = Split(saved);
            for (int i = 0; i < Math.Min(names.Length, original.Length); i++)
                if (Key(names[i]) == Name(original[i]) && Key(original[i]) != Name(original[i]))
                    input = Replace(input, i, original[i]);
            return input;
        }
        internal static string Specialty(FrameTemplate spec, string tag, Func<string,string> get)
        {
            int slot = spec.Fields.FirstOrDefault(x => x.Tag == tag && x.Kind == "会签")?.TradeSlot ?? 0;
            if (slot == 0) return null;
            return string.Join(" / ", spec.Fields.Where(f => f.TradeSlot == slot && f.Kind.StartsWith("专业"))
                .OrderBy(f => f.Kind, StringComparer.Ordinal).Select(f => get(f.Tag)?.Trim()));
        }
        // A dated or assigned specialty can be changed in native CAD even before an
        // electronic signature exists. Keep its previous label for the same review.
        internal static IEnumerable<FrameStamp> ReviewItems(FrameTemplate spec, Func<string,string> get)
        {
            foreach (var mark in spec.Stamps) yield return mark;
            foreach (var previous in spec.TradeLabels.Where(x => !spec.Stamps.Any(s => s.Tag == x.Tag)))
            {
                if (previous.Value == Specialty(spec, previous.Tag, get)) continue;
                var sign = spec.Fields.FirstOrDefault(x => x.Tag == previous.Tag);
                if (sign != null && spec.Fields.Any(f => f.TradeSlot == sign.TradeSlot && f.Kind.StartsWith("会签") &&
                    !string.IsNullOrWhiteSpace(get(f.Tag))))
                    yield return new FrameStamp { Tag = previous.Tag, Specialty = previous.Value, Status = "专业有变更" };
            }
        }
        internal static bool Different(FrameTemplate spec, string tag, Func<string,string> get)
        {
            var signed = spec.Stamps.Where(x => x.Tag == tag).OrderBy(x => x.Index).ToList();
            return signed.Count > 0 && !signed.Select(x => Key(x.Person)).SequenceEqual(Keys(get(tag)));
        }
        internal static bool ChangedTrade(FrameTemplate spec, FrameStamp stamp, Func<string,string> get) =>
            stamp.Specialty != null && stamp.Specialty != Specialty(spec, stamp.Tag, get);
    }
}
