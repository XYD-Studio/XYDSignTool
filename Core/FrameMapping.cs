using System.Collections.Generic;
using System.Linq;
namespace XYDSignTool
{
    public partial class FrameTemplate
    {
        internal string CheckSigners(Dictionary<string, string> attributes)
        {
            string Get(string tag)
            {
                if (!attributes.TryGetValue(tag, out var value)) return "";
                var saved = Identities.FirstOrDefault(i => i.Tag == tag);
                return saved == null ? value : FramePeople.Restore(value, saved.Value);
            }
            return string.Join("、", FramePeople.ReviewItems(this, Get).Where(x => !string.IsNullOrEmpty(x.Status) ||
                FramePeople.Different(this, x.Tag, Get) || FramePeople.ChangedTrade(this, x, Get)).Select(x => x.Tag).Distinct());
        }
        internal TitleBlockRecognitionRule Rule(string name) => new TitleBlockRecognitionRule
        {
            BlockNamePrefix = name,
            ExactBlockName = true,
            DrawTitleTags = Tag("图纸名称") ?? "",
            DrawNumTags = Tag("图纸编号") ?? "",
            DrawScaleTags = Tag("图纸比例") ?? "",
            DateTags = Tag("出图日期") ?? "",
            VersionTags = Tag("当前版本") ?? "",
            PageSizeTags = "",
            RemarksTags = Tag("目录备注") ?? ""
        };
    }
}
