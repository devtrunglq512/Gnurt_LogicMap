using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace Gnurt.LogicMap
{
    /// <summary>Một lượt trong hội thoại: người dùng hỏi hoặc AI trả lời.</summary>
    internal readonly struct ChatTurn
    {
        public readonly bool FromUser;
        public readonly string Text;

        public ChatTurn(bool fromUser, string text)
        {
            FromUser = fromUser;
            Text = text ?? "";
        }
    }

    /// <summary>
    /// Ghép câu gửi cho công cụ AI: luật (chỉ đọc, trả lời ngắn), ngữ cảnh trang đang xem, vài lượt hỏi đáp
    /// gần nhất (để hỏi nối tiếp được) và câu hỏi. Mỗi lần hỏi là một lệnh riêng, nên lịch sử phải gửi kèm.
    /// </summary>
    internal static class AiPrompt
    {
        public const int MaxHistoryTurns = 6;
        public const int MaxHistoryChars = 6000;
        public const int MaxTurnChars = 1500;

        public static string Build(string context, IEnumerable<ChatTurn> history, string question, bool vietnamese)
        {
            var sb = new StringBuilder();
            sb.AppendLine("You are the assistant inside LogicMap, a read-only Unity Editor tool that shows a game's structure as flow charts.");
            sb.AppendLine("The current directory is the Unity project. You may read files to answer, but never create, edit or delete anything, and do not run commands that change the project.");
            sb.AppendLine("Keep answers short and concrete. When you mention code, cite it as path:line.");
            sb.AppendLine(vietnamese ? "Answer in Vietnamese." : "Answer in English.");

            if (!string.IsNullOrWhiteSpace(context))
            {
                sb.AppendLine();
                sb.AppendLine("## What the user is looking at in LogicMap");
                sb.AppendLine(context.Trim());
            }

            var turns = TrimHistory(history);
            if (turns.Count > 0)
            {
                sb.AppendLine();
                sb.AppendLine("## Conversation so far");
                foreach (var turn in turns)
                    sb.AppendLine((turn.FromUser ? "User: " : "Assistant: ") + turn.Text);
            }

            sb.AppendLine();
            sb.AppendLine("## Question");
            sb.Append((question ?? "").Trim());
            return sb.ToString();
        }

        /// <summary>Giữ các lượt gần nhất trong giới hạn số lượt và số ký tự; câu quá dài thì cắt bớt.</summary>
        public static List<ChatTurn> TrimHistory(IEnumerable<ChatTurn> history)
        {
            var all = (history ?? Enumerable.Empty<ChatTurn>())
                .Where(t => !string.IsNullOrWhiteSpace(t.Text))
                .Select(t => new ChatTurn(t.FromUser, t.Text.Length > MaxTurnChars ? t.Text.Substring(0, MaxTurnChars) + " …" : t.Text.Trim()))
                .ToList();

            var kept = new List<ChatTurn>();
            int chars = 0;
            for (int i = all.Count - 1; i >= 0 && kept.Count < MaxHistoryTurns; i--)
            {
                chars += all[i].Text.Length;
                if (chars > MaxHistoryChars) break;
                kept.Insert(0, all[i]);
            }
            return kept;
        }
    }
}
