using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace Gnurt.LogicMap
{
    internal enum AiBlockKind { Heading, Paragraph, Bullet, Step, Code }

    /// <summary>Một khối trong câu trả lời của AI: tiêu đề, đoạn, gạch đầu dòng, bước có số, hay code.</summary>
    internal readonly struct AiBlock
    {
        public readonly AiBlockKind Kind;
        public readonly string Text;  // chữ gốc, chưa đổi sang rich text
        public readonly int Number;   // số của bước

        public AiBlock(AiBlockKind kind, string text, int number = 0)
        {
            Kind = kind;
            Text = text;
            Number = number;
        }
    }

    /// <summary>Một file AI nhắc tới, kèm dòng nếu có (vd Assets/Scripts/Menu.cs:42).</summary>
    internal readonly struct FileRef
    {
        public readonly string Path;
        public readonly int Line;

        public FileRef(string path, int line)
        {
            Path = path;
            Line = line;
        }

        public string Label => Path.Substring(Path.LastIndexOf('/') + 1) + (Line > 0 ? ":" + Line : "");
    }

    /// <summary>
    /// Đọc câu trả lời dạng Markdown của AI thành các khối để LogicMap tự vẽ (Unity không hiển thị Markdown),
    /// và tìm các file được nhắc tới để làm nút mở đúng file, đúng dòng.
    /// </summary>
    internal static class AiText
    {
        public const int MaxReferences = 24;

        static readonly Regex RuleRegex = new Regex(@"^(-{3,}|\*{3,}|_{3,})$");
        static readonly Regex HeadingRegex = new Regex(@"^#{1,6}\s+(.+?)\s*#*$");
        static readonly Regex BoldLineRegex = new Regex(@"^\*\*([^*]+?)\*\*:?$");
        static readonly Regex StepRegex = new Regex(@"^(\d{1,3})[.)]\s+(.+)$");
        static readonly Regex BulletRegex = new Regex(@"^[-*•+]\s+(.+)$");
        static readonly Regex BoldRegex = new Regex(@"\*\*(.+?)\*\*");
        static readonly Regex CodeRegex = new Regex(@"`([^`]+)`");
        static readonly Regex TagLikeRegex = new Regex(@"<(/?[A-Za-z#=][^<>]*)>");
        static readonly Regex PathRegex = new Regex(@"(?<![\w/.])((?:Assets|Packages)/[^\s:*?""<>|()\[\]`,;']+?\.(?:cs|unity|prefab|asset))(?::(\d+))?(?!\w)");
        static readonly Regex WholePathRegex = new Regex(@"^((?:Assets|Packages)/.+?\.(?:cs|unity|prefab|asset))(?::(\d+))?$");

        public static List<AiBlock> Parse(string markdown)
        {
            var blocks = new List<AiBlock>();
            if (string.IsNullOrEmpty(markdown)) return blocks;
            bool inCode = false;
            foreach (string raw in markdown.Replace("\r", "").Split('\n'))
            {
                string line = raw.Trim();
                if (line.StartsWith("```"))
                {
                    inCode = !inCode;
                    continue;
                }
                if (inCode)
                {
                    // Các dòng code liền nhau gộp thành một khối.
                    int last = blocks.Count - 1;
                    if (last >= 0 && blocks[last].Kind == AiBlockKind.Code) blocks[last] = new AiBlock(AiBlockKind.Code, blocks[last].Text + "\n" + raw.TrimEnd());
                    else blocks.Add(new AiBlock(AiBlockKind.Code, raw.TrimEnd()));
                    continue;
                }
                if (line.Length == 0 || RuleRegex.IsMatch(line)) continue;

                Match m;
                if ((m = HeadingRegex.Match(line)).Success) blocks.Add(new AiBlock(AiBlockKind.Heading, StripBold(m.Groups[1].Value).TrimEnd(':')));
                else if ((m = BoldLineRegex.Match(line)).Success) blocks.Add(new AiBlock(AiBlockKind.Heading, m.Groups[1].Value.TrimEnd(':')));
                else if ((m = StepRegex.Match(line)).Success) blocks.Add(new AiBlock(AiBlockKind.Step, m.Groups[2].Value, int.Parse(m.Groups[1].Value)));
                else if ((m = BulletRegex.Match(line)).Success) blocks.Add(new AiBlock(AiBlockKind.Bullet, m.Groups[1].Value));
                else blocks.Add(new AiBlock(AiBlockKind.Paragraph, line));
            }
            return blocks;
        }

        /// <summary>
        /// Đổi chữ của một khối sang rich text của Unity: **đậm**, `code` tô màu. Chỗ trông như thẻ định dạng
        /// (vd List&lt;int&gt;, &lt;b&gt;) được đổi sang ký tự trông giống để Unity không hiểu nhầm; "a &gt; 3" giữ nguyên.
        /// </summary>
        public static string ToRichText(string text, string codeColor)
        {
            if (string.IsNullOrEmpty(text)) return "";
            text = text.Replace("->", "→").Replace("<=", "≤").Replace(">=", "≥");
            text = TagLikeRegex.Replace(text, "‹$1›");
            text = CodeRegex.Replace(text, m => $"<color={codeColor}>{m.Groups[1].Value}</color>");
            return BoldRegex.Replace(text, "<b>$1</b>");
        }

        /// <summary>File AI nhắc tới, theo thứ tự xuất hiện, không trùng; file đã có bản kèm dòng thì bỏ bản không dòng.</summary>
        public static List<FileRef> References(string text)
        {
            if (string.IsNullOrEmpty(text)) return new List<FileRef>();
            var found = new List<(int index, FileRef file)>();
            // Trong `...` đường dẫn có thể có khoảng trắng (vd Assets/Scenes/Map 1.unity).
            foreach (Match code in CodeRegex.Matches(text))
            {
                var m = WholePathRegex.Match(code.Groups[1].Value.Trim());
                if (m.Success) found.Add((code.Index, new FileRef(m.Groups[1].Value, LineOf(m.Groups[2].Value))));
            }
            foreach (Match m in PathRegex.Matches(text))
                found.Add((m.Index, new FileRef(m.Groups[1].Value, LineOf(m.Groups[2].Value))));

            var withLine = new HashSet<string>(found.Where(f => f.file.Line > 0).Select(f => f.file.Path));
            var seen = new HashSet<string>();
            return found.OrderBy(f => f.index)
                .Select(f => f.file)
                .Where(f => f.Line > 0 || !withLine.Contains(f.Path))
                .Where(f => seen.Add(f.Path + ":" + f.Line))
                .Take(MaxReferences)
                .ToList();
        }

        static int LineOf(string value) => int.TryParse(value, out int line) ? line : 0;

        static string StripBold(string text) => BoldRegex.Replace(text, "$1");
    }
}
