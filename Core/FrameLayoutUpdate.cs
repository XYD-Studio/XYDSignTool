using System;
using System.IO;
using System.Linq;

namespace XYDSignTool
{
    internal static class FrameLayoutUpdate
    {
        // Older compact blocks omitted name positions. Only import the font option and text boxes
        // from an explicitly linked, matching local template. Never import source geometry.
        internal static FrameTemplate Find(FrameTemplate spec)
        {
            if (!spec.CompactProperties || spec.Sheets.Any(s => s.Points.Any(p => p.HasWrapBox)) ||
                !spec.Fields.Any(f => f.IsLongName) || string.IsNullOrEmpty(spec.Id))
                return null;
            foreach (var entry in CustomBlockLibraryStore.Load().Libraries.Where(x => x.BlockNames.Contains(spec.Name)))
            {
                var path = Path.ChangeExtension(entry.FilePath, ".xml");
                if (!File.Exists(path))
                    continue;
                try
                {
                    using (var file = File.OpenRead(path))
                    {
                        var candidate = FrameTemplate.Load(file);
                        if (candidate.WrapForId != spec.Id || candidate.Name != spec.Name ||
                            !candidate.Sheets.Select(s => s.Size).SequenceEqual(spec.Sheets.Select(s => s.Size)))
                            continue;
                        candidate.Validate();
                        return candidate;
                    }
                }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
                catch (InvalidOperationException) { }
                catch (InvalidDataException) { }
            }
            return null;
        }

        internal static void Apply(FrameTemplate spec, FrameTemplate source)
        {
            spec.UseSongFont = source.UseSongFont;
            foreach (var f in spec.Fields.Where(x => x.IsLongName))
            {
                if (source.Tag(f.Purpose) != f.Tag)
                    continue;
                for (int i = 0; i < spec.Sheets.Count; i++)
                {
                    var box = source.Sheets[i].Find(f.Tag);
                    if (box?.HasWrapBox == true && !box.Hidden && spec.Sheets[i].Find(f.Tag) == null)
                        spec.Sheets[i].Points.Add(new FramePosition { Tag = f.Tag, X = box.X, Y = box.Y,
                            WrapWidth = box.WrapWidth, WrapHeight = box.WrapHeight });
                }
            }
        }
    }
}
