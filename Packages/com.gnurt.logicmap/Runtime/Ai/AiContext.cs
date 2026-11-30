using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace Gnurt.LogicMap
{
    /// <summary>
    /// Những gì LogicMap đã quét được về một scene/prefab, gửi kèm khi nhờ AI đọc flow để AI bắt đầu từ đó.
    /// Viết bằng tiếng Anh cho mọi công cụ AI hiểu như nhau; câu trả lời vẫn theo ngôn ngữ người dùng.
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

        /// <summary>Một scene hoặc prefab map/minigame: từ đâu tới, chuyển đi đâu, chứa gì, dùng script nào.</summary>
        public static string ForSection(ProjectAnalysis analysis, SectionInfo section)
        {
            var sb = new StringBuilder(Project(analysis));
            sb.AppendLine($"Target: {Describe(section)}, file {section.path}, role {analysis.RoleOf(section)}.");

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
            return sb.ToString();
        }

        static string Describe(SectionInfo section)
        {
            if (section.kind == SectionKind.Prefab) return $"prefab \"{section.name}\" (map/minigame)";
            return section.inBuild ? $"scene \"{section.name}\" (build index {section.buildIndex})" : $"scene \"{section.name}\" (not in Build Settings)";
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
    }
}
