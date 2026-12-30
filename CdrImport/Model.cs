using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;

namespace XYDSignTool.CdrImport
{
    internal enum FillMode { Edges, Color, Both }
    internal enum BlockMode { None, All, Groups }
    internal enum MaskMode { None, All, Groups, Contour }
    internal enum LabelAlignment { Left, Center, Right, Justify, Distribute }
    internal enum LabelVertical { Top, Middle, Bottom }

    internal sealed class Settings
    {
        internal FillMode Fill = FillMode.Color;
        internal BlockMode Blocks;
        internal MaskMode Mask;
        internal bool Editable = true;
        internal int Anchor = 4;
        internal double Scale = 1;
        internal readonly Dictionary<string,string> Fonts = new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
        internal string FontFor(string family) => Fonts.TryGetValue(family, out string font) ? font : family;
    }

    internal sealed class LabelData
    {
        internal string Value, Font;
        internal double Height, Angle;
        internal bool Bold, Italic, Paragraph;
        internal LabelAlignment Alignment;
        internal LabelVertical Vertical = LabelVertical.Middle;
        internal LabelAlignment[] LineAlignments;
        internal V FrameCenter;
        internal double FrameWidth;
        internal int FrameLines;
        internal bool NeedsParagraphCodes => LineAlignments!=null || Alignment==LabelAlignment.Justify ||
            Alignment==LabelAlignment.Distribute;
    }

    internal sealed class Item
    {
        internal int Group;
        internal Box Bounds;
        internal LabelData Text;
        internal Color Fill, Stroke;
        internal double[] Dashes;
        internal double Width;
        internal List<Contour> Paths = new List<Contour>();

        internal bool Hit(Box window, bool crossing)
        {
            if (window.Contains(Bounds)) return true;
            if (!crossing || !window.Overlaps(Bounds)) return false;
            if (Paths.Count==0) return true;
            bool inside=false;
            foreach (var path in Paths)
            {
                var p=path.Preview;
                for (int i=1;i<p.Count;i++)
                    if (window.Crosses(p[i-1],p[i],Width*.5)) return true;
                if (!Fill.IsEmpty && path.Closed && Contour.Inside(p,window.Min)) inside=!inside;
            }
            return inside;
        }
    }

    internal sealed class Artwork
    {
        internal int Page, Count;
        internal bool Fast;
        internal readonly List<Item> Items = new List<Item>();
        private readonly Dictionary<string,int> warnings = new Dictionary<string,int>();
        internal void Warn(string warning)
        {
            warnings[warning] = warnings.TryGetValue(warning,out int prior) ? prior+1 : 1;
        }
        internal string Report => string.Join("，",warnings.Select(w => w.Key+" × "+w.Value));
        internal static Box Bounds(IEnumerable<Item> items) => items.Select(s=>s.Bounds).Aggregate((a,b)=>a.Union(b));
    }
}
