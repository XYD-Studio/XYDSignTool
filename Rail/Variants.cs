using System;
using System.Collections.Generic;
using System.Linq;
using System.IO;

namespace XYDSignTool.Rail
{
    internal sealed partial class Sign
    {
        // Only the compact current template has per-section directions.
        // Older files retain all their state-specific captions and masks.
        static readonly string[][] Variants=Native.Variants();
        internal readonly bool Previous;
        internal readonly SortedDictionary<string,string> Routes=new SortedDictionary<string,string>(StringComparer.Ordinal);
        internal string LayoutVersion=>Previous||OldGuide||Variants[Kind][0]=="-1"&&Routes.Count==0?"":"R3/"+RouteData+"\n";
        internal string RouteData=>Routes.Count==0?"":string.Join(";",Pages.Select((p,i)=>string.Join(" ",ForPage(i).Select(k=>k.Substring(2)+Routes[k]))));
        internal string RouteLines=>string.Concat(Routes.Select(pair=>pair.Key+pair.Value+"\n"));
        internal string[] ForPage(int page)=>Routes.Keys.Where(k=>k.StartsWith((page+1).ToString("00"),StringComparison.Ordinal)).ToArray();
        internal void ReadRoutes(string data)
        {
            if(string.IsNullOrEmpty(data))return;
            int page=0;
            foreach(string row in data.Split(';')){
                string prefix=(++page).ToString("00");
                foreach(string group in row.Split(new[]{' '},StringSplitOptions.RemoveEmptyEntries)){
                    if(group.Length!=5||"MLR".IndexOf(group[0])<0||group.Skip(1).Any(c=>c<'0'||c>'9'))
                        throw new InvalidDataException("标识方向记录损坏");
                    Routes[prefix+group[0]]=group.Substring(1);
                }
            }
        }
        internal static IEnumerable<Sign> Samples(){
            for(int k=0;k<Library.Length;k++){
                foreach(string entry in Variants[k][3].Split(';')){
                    var v=entry.Split(':');
                    var s=new Sign(k){State=int.Parse(v[0])};
                    s.DefaultDimensions();
                    if(v[1].Length>0)s.ReadRoutes(new string(';',s.State)+v[1]);
                    yield return s;
                }
            }
        }
    }
}
