using System;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;

namespace XYDSignTool
{
    internal static class PlotPdfGuard
    {
        // AutoCAD's PDF driver can report success for a page whose only
        // instruction is a coordinate transform. Inspect its single content
        // stream, not the file size. Leave other PDF encodings alone.
        private static readonly Regex Page = new Regex(
            @"/Type\s*/Page\b[^<>]*?/Contents\s*(?:\[\s*(?<id>\d+)\s+0\s+R\s*\]|(?<id>\d+)\s+0\s+R\b)");
        private static readonly Regex NonDrawing = new Regex(
            @"\A(?>\s+|[-+.0-9]+|cm\b|[qQn]\b|%[^\r\n]*)*\z");

        internal static void Validate(string path)
        {
            if (!File.Exists(path)) throw new InvalidDataException("打印设备未写出 PDF 文件。");
            // The native driver writes the content object first, followed
            // by the page dictionary. Bound work even on large drawings.
            byte[] bytes;
            using (var file = new BinaryReader(File.OpenRead(path)))
                bytes = file.ReadBytes(65536);
            string pdf = Encoding.ASCII.GetString(bytes);
            if (!pdf.StartsWith("%PDF-", StringComparison.Ordinal))
                throw new InvalidDataException("打印设备未写出有效的 PDF。");
            var page = Page.Match(pdf);
            if (!page.Success) return;
            var stream = Regex.Match(pdf, @"(?m)^" + page.Groups["id"].Value +
                @"\s+0\s+obj\s*<<\s*/Length\s+(?<length>\d+)\s+(?<filter>/Filter\s*/FlateDecode\s*(?:/DecodeParms\s*<<\s*/Predictor\s+1\s*>>\s*)?)?>>\s*stream\r?\n");
            if (!stream.Success || !int.TryParse(stream.Groups["length"].Value, out int length)) return;
            int offset = stream.Index + stream.Length;
            if (length > bytes.Length - offset) return;
            bool compressed = stream.Groups["filter"].Success;
            if (compressed && length < 6) throw new InvalidDataException("PDF 页面数据不完整。");
            // DeflateStream expects raw DEFLATE without the zlib header and checksum.
            using (var data = new MemoryStream(bytes, offset + (compressed ? 2 : 0), length - (compressed ? 6 : 0)))
            using (Stream content = compressed ? (Stream)new DeflateStream(data, CompressionMode.Decompress) : data)
            using (var reader = new BinaryReader(content))
            {
                byte[] buffer = reader.ReadBytes(4096);
                if (buffer.Length < 4096 && NonDrawing.IsMatch(Encoding.ASCII.GetString(buffer)))
                    throw new InvalidDataException("PDF 为空白页，未检测到绘图内容。请检查图框和打印窗口。");
            }
        }
    }
}
