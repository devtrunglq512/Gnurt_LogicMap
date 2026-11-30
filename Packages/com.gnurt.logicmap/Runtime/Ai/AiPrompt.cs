using System.Text;

namespace Gnurt.LogicMap
{
    /// <summary>
    /// Câu gửi cho công cụ AI khi bấm "AI đọc flow": luật chỉ đọc, việc cần làm, khung trả lời cố định
    /// (để LogicMap hiện gọn) và những gì LogicMap đã quét được về mục đó.
    /// </summary>
    internal static class AiPrompt
    {
        /// <summary>Tên các phần trong câu trả lời, theo thứ tự.</summary>
        public static string[] Headings(bool vietnamese) => vietnamese
            ? new[] { "Tóm tắt", "Vào từ đâu", "Luồng chính", "Rẽ nhánh và chuyển scene", "Thành phần chính", "Lưu ý" }
            : new[] { "Summary", "Entry points", "Main flow", "Branches and scene changes", "Key parts", "Watch out" };

        public static string ReadFlow(string context, SectionKind kind, string name, string path, bool vietnamese)
        {
            string what = kind == SectionKind.Scene ? "scene" : "prefab (a map/minigame)";
            string file = kind == SectionKind.Scene ? "scene file" : "prefab file";
            var h = Headings(vietnamese);

            var sb = new StringBuilder();
            sb.AppendLine("You are inside LogicMap, a read-only Unity Editor tool that shows a game's structure as flow charts.");
            sb.AppendLine("The current directory is the Unity project. Read whatever files you need, but never create, edit or delete anything, and do not run commands that change the project.");
            sb.AppendLine();
            sb.AppendLine($"Task: read the whole flow of the {what} \"{name}\" ({path}) and explain it so a developer new to the project understands how it works.");
            sb.AppendLine("Start from what LogicMap already found (below), then read the scripts it uses.");
            sb.AppendLine($"Buttons and UnityEvents are wired in the {file} (YAML): search it for m_OnClick / m_PersistentCalls and m_MethodName to see which method each one calls.");
            sb.AppendLine();
            sb.AppendLine("Answer in Markdown with these sections, in this order, each as a \"## \" heading (leave out a section only if there is nothing to say):");
            sb.AppendLine($"## {h[0]}: two or three sentences on what this {(kind == SectionKind.Scene ? "scene" : "prefab")} is for.");
            sb.AppendLine($"## {h[1]}: how the game gets here (which scene or script, under which condition).");
            sb.AppendLine($"## {h[2]}: a numbered list, in order, from loading (Awake/Start) through what the player does until it leaves. One short line per step.");
            sb.AppendLine($"## {h[3]}: bullets, \"condition -> where it goes\".");
            sb.AppendLine($"## {h[4]}: bullets, each script or prefab that matters and its job.");
            sb.AppendLine($"## {h[5]}: bullets, things that are easy to get wrong, side effects, or values only known at runtime.");
            sb.AppendLine("Keep lines short. Cite code as path:line with the path relative to the project (like Assets/Scripts/Menu.cs:42). No code blocks, no tables.");
            sb.AppendLine(vietnamese ? "Write in Vietnamese." : "Write in English.");

            if (!string.IsNullOrWhiteSpace(context))
            {
                sb.AppendLine();
                sb.AppendLine("## What LogicMap found");
                sb.Append(context.Trim());
            }
            return sb.ToString();
        }
    }
}
