using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace XYDSignTool
{
    internal sealed class FrameCandidate
    {
        internal string File, Block, Identity;
        internal string Token => File + "\n" + Block;
    }

    // Only store the chosen employee and library reference. Ink remains in the user's DWG.
    internal sealed partial class FrameSignatures
    {
        static readonly string ChoiceFile = Path.Combine(Path.GetDirectoryName(CustomBlockLibraryStore.ConfigPath), "FrameSignChoices.txt");
        readonly Dictionary<string,string> choices = new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
        internal static string Slot(string tag, int i) => tag + "\n" + i;
        internal void LoadChoices()
        {
            try
            {
                if (!File.Exists(ChoiceFile)) return;
                foreach (var line in File.ReadLines(ChoiceFile))
                {
                    var items = line.Split('\t');
                    if (items.Length == 3) choices[items[0]] = items[1] + "\n" + items[2];
                }
            }
            catch (Exception e) { Warnings.Add("读取手签选择失败 · " + e.Message); }
        }
        internal void Remember(FrameCandidate item)
        {
            choices[item.Identity] = item.Token;
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(ChoiceFile));
                File.WriteAllLines(ChoiceFile, choices.Select(x => x.Key + "\t" + x.Value.Replace('\n','\t')), Encoding.UTF8);
            }
            catch (Exception e) { Warnings.Add("记住手签失败 · " + e.Message); }
        }
        internal List<FrameCandidate> Candidates(FrameTemplate spec, string input)
        {
            var key = FramePeople.Key(input);
            var result = new List<FrameCandidate>();
            if (key.Length == 0) return result;
            var pattern = spec.SignaturePattern ?? "";
            var parts = pattern.Split(new[] { "{姓名}" }, StringSplitOptions.None);
            foreach (var pair in index)
            {
                string name = pair.Key, person = null;
                if (name.EndsWith("-手签", StringComparison.OrdinalIgnoreCase))
                {
                    var stem = name.Substring(0, name.Length - 3).TrimEnd('-');
                    int sep = stem.LastIndexOf('-');
                    person = stem.Substring(sep + 1);
                }
                if (parts.Length == 2 && name.Length > parts[0].Length + parts[1].Length &&
                    name.StartsWith(parts[0], StringComparison.OrdinalIgnoreCase) && name.EndsWith(parts[1], StringComparison.OrdinalIgnoreCase))
                {
                    string exact = name.Substring(parts[0].Length, name.Length - parts[0].Length - parts[1].Length).Trim('-');
                    if (person == null || !exact.Contains("-")) person = exact;
                }
                if (person == null) continue;
                var candidate = FramePeople.Key(person);
                if (candidate != key && FramePeople.Name(candidate) != key) continue;
                foreach (var path in pair.Value)
                    result.Add(new FrameCandidate { File = path, Block = name, Identity = candidate });
            }
            return result.OrderBy(x => x.Identity).ThenBy(x => x.Block).ThenBy(x => x.File).ToList();
        }

        internal FrameCandidate Selection(List<FrameCandidate> items, string person, string selected)
        {
            if (!string.IsNullOrEmpty(selected))
            {
                var match = items.Where(c => c.Token == selected || c.File == selected).ToList();
                return match.Count == 1 ? match[0] : null;
            }
            string key = FramePeople.Key(person);
            // Never use another employee's preference to resolve a missing employee number.
            if (items.Any(c => c.Identity != key)) return null;
            if (choices.TryGetValue(key, out var token)) return items.FirstOrDefault(c => c.Token == token);
            return items.Count == 1 ? items[0] : null;
        }

        internal PreparedSignature Prepare(FrameCandidate item)
        {
            if (!cache.TryGetValue(item.Token, out var prepared))
            {
                var p = new AttributeMappingProfile { SignatureLibraryPath = item.File };
                prepared = ElectronicSignatureService.PrepareOne(p,
                    new SignaturePerson { Name = item.Identity, BlockName = item.Block }, new SignaturePosition());
                cache.Add(item.Token, prepared);
            }
            return prepared;
        }
    }
}
