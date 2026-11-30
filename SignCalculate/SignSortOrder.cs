using System;
using System.Collections.Generic;
using System.Linq;

namespace XYDSignTool
{
    internal sealed class SignSortOrder
    {
        internal static readonly StringComparer InstallTypeComparer = StringComparer.OrdinalIgnoreCase;

        private static readonly Dictionary<string, int> DefaultInstallRanks = CreateRanks(new[]
        {
            "吊挂", "吊挂式", "悬挂",
            "动静结合", "动静结合式", "双面动静结合", "单面动静结合",
            "嵌入", "嵌入式", "镶嵌", "镶嵌式",
            "落地式", "落地",
            "贴附式", "贴附", "粘贴", "粘贴式", "贴膜", "丝印式"
        }, InstallTypeComparer);

        private readonly Dictionary<string, int> _areas;
        private readonly Dictionary<string, int> _installTypes;
        private readonly Dictionary<string, Dictionary<string, int>> _regionalInstallTypes;
        private readonly Dictionary<SignItem, int> _extractionOrder;

        internal SignSortOrder(IEnumerable<string> areas, IEnumerable<string> installTypes,
            IReadOnlyDictionary<string, IEnumerable<string>> regionalInstallTypes = null,
            IEnumerable<SignItem> extractedSigns = null)
        {
            _areas = CreateRanks(areas.Select(AreaKey), StringComparer.Ordinal);
            _installTypes = CreateRanks(installTypes.Select(InstallTypeKey), InstallTypeComparer);
            _regionalInstallTypes = new Dictionary<string, Dictionary<string, int>>(StringComparer.Ordinal);
            if (regionalInstallTypes != null)
                foreach (var region in regionalInstallTypes)
                    _regionalInstallTypes.Add(region.Key, CreateRanks(region.Value.Select(InstallTypeKey), InstallTypeComparer));

            _extractionOrder = new Dictionary<SignItem, int>();
            if (extractedSigns != null)
                foreach (var sign in extractedSigns.Distinct())
                    _extractionOrder.Add(sign, _extractionOrder.Count);
        }

        internal static string AreaKey(string area) => area ?? "";
        internal static string InstallTypeKey(string installType) => (installType ?? "").Trim();

        internal static IEnumerable<string> DefaultInstallTypes(IEnumerable<string> values)
        {
            return values.Select(InstallTypeKey).Distinct(InstallTypeComparer)
                .OrderBy(value => Rank(DefaultInstallRanks, value))
                .ThenBy(value => value.Length == 0);
        }

        internal List<SignItem> SortSigns(IEnumerable<SignItem> signs)
        {
            return Sort(signs, sign => sign.Area, sign => sign.InstallType, sign => sign.No,
                sign => sign, (sign, category) => sign.CategoryId = category);
        }

        internal List<AttributeRecord> SortRows(IEnumerable<AttributeRecord> rows,
            IReadOnlyDictionary<string, List<AttributeRecord>> manualOrders = null)
        {
            var sorted = Sort(rows, row => row.Area, row => row.Value("InstallType"), row => row.Value("No"), row => row.Sign,
                (row, category) =>
                {
                    row.Category = category;
                    if (row.Sign != null) row.Sign.CategoryId = category;
                });
            if (manualOrders == null || manualOrders.Count == 0) return sorted;

            var result = new List<AttributeRecord>(sorted.Count);
            foreach (var region in sorted.GroupBy(row => AreaKey(row.Area)))
            {
                if (!manualOrders.TryGetValue(region.Key, out var manualOrder))
                {
                    result.AddRange(region);
                    continue;
                }

                var remaining = new HashSet<AttributeRecord>(region);
                result.AddRange(manualOrder.Where(remaining.Remove));
                result.AddRange(region.Where(remaining.Contains));
            }
            return result;
        }

        private List<T> Sort<T>(IEnumerable<T> source, Func<T, string> area, Func<T, string> installType,
            Func<T, string> number, Func<T, SignItem> sign, Action<T, int> setCategory)
        {
            var result = new List<T>();
            int category = 0;
            foreach (var region in source.GroupBy(item => AreaKey(area(item))).OrderBy(group => Rank(_areas, group.Key)))
            {
                _regionalInstallTypes.TryGetValue(region.Key, out var regionalRanks);
                var groups = region.GroupBy(item => InstallTypeKey(installType(item)), InstallTypeComparer)
                    .OrderBy(group => Rank(regionalRanks, group.Key))
                    .ThenBy(group => Rank(_installTypes, group.Key))
                    .ThenBy(group => group.Key.Length == 0)
                    .ThenBy(group => group.Key, InstallTypeComparer);

                foreach (var group in groups)
                    foreach (var item in group.OrderBy(number, StringComparer.OrdinalIgnoreCase)
                        .ThenBy(item => ExtractionRank(sign(item))))
                    {
                        setCategory(item, category);
                        result.Add(item);
                    }

                category++;
            }
            return result;
        }

        private int ExtractionRank(SignItem sign)
        {
            return sign != null && _extractionOrder.TryGetValue(sign, out int rank) ? rank : int.MaxValue;
        }

        private static int Rank(Dictionary<string, int> ranks, string key)
        {
            return ranks != null && ranks.TryGetValue(key, out int rank) ? rank : int.MaxValue;
        }

        private static Dictionary<string, int> CreateRanks(IEnumerable<string> values, StringComparer comparer)
        {
            return values.Distinct(comparer).Select((value, rank) => new { value, rank })
                .ToDictionary(entry => entry.value, entry => entry.rank, comparer);
        }
    }
}
