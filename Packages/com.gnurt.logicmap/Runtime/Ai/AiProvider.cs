using System.Collections.Generic;
using System.Linq;

namespace Gnurt.LogicMap
{
    /// <summary>
    /// Một công cụ AI chạy bằng dòng lệnh (Claude Code, Codex, Gemini...): tên lệnh, chỗ cài thường gặp,
    /// lệnh cài chính thức, cách hỏi một câu rồi đọc câu trả lời ở stdout.
    /// </summary>
    internal sealed class AiProvider
    {
        public string Id;
        public string Name;
        public string Vendor;
        public string[] Executables;              // tên lệnh, không có đuôi (.exe/.cmd tự thêm trên Windows)
        public string[] ExtraDirs = new string[0]; // thư mục cài riêng; dùng được "~", "%APPDATA%", "%LOCALAPPDATA%"
        public string VersionArgs = "--version";

        /// <summary>Tham số để hỏi một lần, không tương tác. "{prompt}" là câu hỏi. null = không hỏi được từ Unity.</summary>
        public string AskArgs;
        public bool PromptViaStdin; // gửi câu hỏi qua stdin (an toàn hơn với câu dài, ký tự lạ); khi đó AskArgs không có {prompt}

        public string InstallWindows; // lệnh cài chính thức (PowerShell); null = không có lệnh cài tự động
        public string InstallUnix;    // lệnh cài chính thức (Terminal)
        public string Website;
        public string SignInEn;
        public string SignInVi;
        public bool OffByDefault; // tắt sẵn khi người dùng chưa chọn (vd điều khoản của nhà cung cấp không khuyến khích)

        public bool CanAsk => AskArgs != null;

        public string InstallCommand(bool windows) => windows ? InstallWindows : InstallUnix;

        /// <summary>Tham số dòng lệnh để hỏi <paramref name="prompt"/> (đã bọc ngoặc đúng luật Windows).</summary>
        public string BuildAskArguments(string prompt) =>
            PromptViaStdin ? AskArgs : AskArgs.Replace("{prompt}", CliLocator.Quote(prompt ?? ""));
    }

    /// <summary>Công cụ tự khai: người dùng nhập lệnh và tham số, dùng cho công cụ LogicMap chưa biết.</summary>
    internal static class CustomAiProvider
    {
        public const string Id = "custom";

        public static AiProvider Create(string name, string executable, string askArgs, bool viaStdin) => new AiProvider
        {
            Id = Id,
            Name = string.IsNullOrWhiteSpace(name) ? "Custom" : name.Trim(),
            Vendor = "",
            Executables = new string[0],
            AskArgs = string.IsNullOrWhiteSpace(askArgs) ? null : askArgs.Trim(),
            PromptViaStdin = viaStdin,
            SignInEn = "Make sure the command works in a terminal first.",
            SignInVi = "Chạy thử lệnh trong terminal trước cho chắc.",
        };
    }

    internal static partial class AiProviders
    {
        public static AiProvider Find(string id) => All.FirstOrDefault(p => p.Id == id);

        public static IEnumerable<string> Ids => All.Select(p => p.Id).Concat(new[] { CustomAiProvider.Id });
    }
}
