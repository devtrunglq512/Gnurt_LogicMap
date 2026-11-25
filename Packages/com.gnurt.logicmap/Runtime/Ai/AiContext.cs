using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace Gnurt.LogicMap
{
    /// <summary>
    /// Mô tả ngắn thứ người dùng đang xem trong LogicMap để gửi kèm câu hỏi: project chia thế nào, trang nào,
    /// ô nào đang chọn. Viết bằng tiếng Anh cho mọi công cụ AI hiểu như nhau; câu trả lời vẫn theo ngôn ngữ người dùng.
    /// </summary>
    internal static class AiContext
    {
        const int MaxLines = 30;

        public static string Project(ProjectAnalysis analysis)
        {
            var scan = analysis.Scan;
            int buildScenes = scan.sections.Count(s => s.kind == SectionKind.Scene && s.inBuild);
            int prefabSections = scan.sections.Count(s => s.kind == SectionKind.Prefab);
            var sb = new StringBuilder();
            sb.AppendLine($"Project: {scan.projectName}. Content is split: {analysis.Structure} ({buildScenes} scenes in Build Settings, {prefabSections} prefabs that are maps/minigames, {scan.prefabs.Count} prefabs in total).");
            if (analysis.Entry != null) sb.AppendLine($"The game starts at scene \"{analysis.Entry.name}\" ({analysis.Entry.path}).");
            return sb.ToString();
        }

        /// <summary>Trang Luồng game: mọi scene trong build và nơi chúng dẫn tới.</summary>
        public static string ForOverview(ProjectAnalysis analysis, LogicNode selected)
        {
            var sb = new StringBuilder(Project(analysis));
            sb.AppendLine("Page: Game flow (how the scenes and prefab sections lead to each other).");
            var lines = ProjectAnalysis.Ordered(analysis.Scan.sections.Where(s => s.inBuild || s.kind == SectionKind.Prefab))
                .Select(s => $"- {Describe(s)}: {Targets(analysis.ExitsOf(s))}")
                .ToList();
            AddList(sb, "Sections and where they lead:", lines);
            AddSelected(sb, selected);
            return sb.ToString();
        }

        /// <summary>Trang một scene hoặc prefab map/minigame.</summary>
        public static string ForSection(ProjectAnalysis analysis, SectionInfo section, LogicNode selected)
        {
            var sb = new StringBuilder(Project(analysis));
            sb.AppendLine($"Page: {Describe(section)}, file {section.path}, role {analysis.RoleOf(section)}.");

            AddList(sb, "Reached from:", analysis.EntriesOf(section)
                .Select(l => $"- {(l.Source != null ? l.Source.name : "global script")} via {l.Script.path}:{l.Call.line}")
                .Concat(analysis.ContainersOf(section).Select(c => $"- contained in {c.name} ({c.path})"))
                .Distinct().ToList());

            AddList(sb, "Scene loads in its scripts:", analysis.ExitsOf(section)
                .Select(l => $"- {l.Script.path}:{l.Call.line} {l.Call.member}(): `{l.Call.code}` -> {TargetNames(l)}" +
                             (string.IsNullOrEmpty(l.Call.condition) ? "" : $" (when {l.Call.condition})"))
                .ToList());

            AddList(sb, "Contains prefabs:", section.uses.Select(p => "- " + p).ToList());
            AddList(sb, $"Scripts used ({section.scripts.Count}):", section.scripts.Select(p => "- " + p).ToList());
            AddSelected(sb, selected);
            return sb.ToString();
        }

        /// <summary>Trang thư mục: thư mục nào, file đang chọn dùng gì và được dùng ở đâu.</summary>
        public static string ForFolder(ProjectAnalysis analysis, string folderPath, int fileCount, string selectedPath)
        {
            var sb = new StringBuilder(Project(analysis));
            sb.AppendLine($"Page: folder {folderPath} ({fileCount} scenes/prefabs).");
            if (string.IsNullOrEmpty(selectedPath)) return sb.ToString();

            sb.AppendLine($"Selected file: {selectedPath}");
            var section = analysis.Find(selectedPath);
            analysis.Prefabs.TryGetValue(selectedPath, out var prefab);
            if (section != null) sb.AppendLine($"It is {Describe(section)}.");
            AddList(sb, "Scripts it uses:", (section?.scripts ?? prefab?.scripts ?? new List<string>()).Select(p => "- " + p).ToList());
            AddList(sb, "Used in:", analysis.UsedBy(selectedPath).Select(p => "- " + p).ToList());
            AddList(sb, "Contains prefabs:", (section?.uses ?? prefab?.uses ?? new List<string>()).Select(p => "- " + p).ToList());
            return sb.ToString();
        }

        static string Describe(SectionInfo section)
        {
            if (section.kind == SectionKind.Prefab) return $"prefab \"{section.name}\" (map/minigame)";
            return section.inBuild ? $"scene \"{section.name}\" (build index {section.buildIndex})" : $"scene \"{section.name}\" (not in Build Settings)";
        }

        static string Targets(IEnumerable<ResolvedLoad> loads)
        {
            var names = loads.SelectMany(l => l.Targets.Count > 0 ? l.Targets.Select(t => t.name) : new[] { "unknown (decided at runtime)" })
                .Distinct().ToList();
            return names.Count == 0 ? "no scene load found" : string.Join(", ", names);
        }

        static string TargetNames(ResolvedLoad load) =>
            load.Targets.Count == 0 ? "unknown (decided at runtime)" : string.Join(", ", load.Targets.Select(t => t.name));

        static void AddList(StringBuilder sb, string title, List<string> lines)
        {
            if (lines.Count == 0) return;
            sb.AppendLine(title);
            foreach (string line in lines.Take(MaxLines)) sb.AppendLine(line);
            if (lines.Count > MaxLines) sb.AppendLine($"- … and {lines.Count - MaxLines} more");
        }

        static void AddSelected(StringBuilder sb, LogicNode node)
        {
            if (node == null) return;
            sb.Append($"Selected box on the chart: {node.Kind} \"{node.Title}\"");
            if (!string.IsNullOrEmpty(node.Subtitle)) sb.Append($" ({node.Subtitle})");
            if (!string.IsNullOrEmpty(node.AssetPath)) sb.Append($", file {node.AssetPath}" + (node.Line > 0 ? $":{node.Line}" : ""));
            sb.AppendLine(".");
            if (!string.IsNullOrEmpty(node.Detail)) sb.AppendLine(node.Detail);
            foreach (var item in node.Items.Take(MaxLines)) sb.AppendLine($"- {item.Title} ({item.AssetPath})");
        }
    }
}
