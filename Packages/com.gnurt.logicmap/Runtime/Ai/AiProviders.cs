namespace Gnurt.LogicMap
{
    /// <summary>
    /// Các công cụ AI LogicMap biết cách gọi (tra từ tài liệu chính thức, 11/2026). Mọi lệnh hỏi đều chạy
    /// chế độ không sửa file: LogicMap chỉ cần câu trả lời, không cho AI đụng vào project.
    /// </summary>
    internal static partial class AiProviders
    {
        public const string Claude = "claude";
        public const string Codex = "codex";
        public const string Copilot = "copilot";
        public const string Cursor = "cursor";
        public const string Antigravity = "antigravity";
        public const string Gemini = "gemini";

        /// <summary>Thứ tự mặc định. Antigravity và Gemini tắt sẵn (xem ghi chú của từng cái).</summary>
        public static readonly AiProvider[] All =
        {
            // https://code.claude.com/docs/en/setup — trình cài native đặt claude vào ~/.local/bin.
            // -p: hỏi một lần, in câu trả lời ra stdout; công cụ cần xin phép (sửa file, chạy lệnh) bị từ chối.
            new AiProvider
            {
                Id = Claude,
                Name = "Claude Code",
                Vendor = "Anthropic",
                Executables = new[] { "claude" },
                ExtraDirs = new[] { "~/.local/bin", "~/.claude/local" },
                AskArgs = "-p {prompt}",
                InstallWindows = "irm https://claude.ai/install.ps1 | iex",
                InstallUnix = "curl -fsSL https://claude.ai/install.sh | bash",
                Website = "https://code.claude.com/docs/en/setup",
                SignInEn = "Needs a paid Claude plan or a Console account. Run claude once in a terminal to sign in.",
                SignInVi = "Cần tài khoản Claude trả phí hoặc Console. Chạy lệnh claude một lần trong terminal để đăng nhập.",
            },

            // https://github.com/openai/codex — exec đọc câu hỏi từ stdin ("-"), chỉ in câu trả lời cuối ra stdout.
            // Mặc định đã là sandbox chỉ đọc; ghi rõ để chắc chắn.
            new AiProvider
            {
                Id = Codex,
                Name = "Codex",
                Vendor = "OpenAI",
                Executables = new[] { "codex" },
                ExtraDirs = new[] { "%LOCALAPPDATA%/Programs/OpenAI/Codex/bin", "~/.local/bin" },
                AskArgs = "exec --sandbox read-only --skip-git-repo-check --ephemeral -",
                PromptViaStdin = true,
                InstallWindows = "irm https://chatgpt.com/codex/install.ps1 | iex",
                InstallUnix = "curl -fsSL https://chatgpt.com/codex/install.sh | sh",
                Website = "https://developers.openai.com/codex/cli",
                SignInEn = "Run codex login once (ChatGPT account), or sign in with an OpenAI API key.",
                SignInVi = "Chạy codex login một lần (tài khoản ChatGPT), hoặc đăng nhập bằng API key OpenAI.",
            },

            // https://docs.github.com/en/copilot/how-tos/copilot-cli — -s: chỉ in câu trả lời; không truyền cờ cấp quyền
            // nên mọi thao tác cần duyệt đều bị từ chối. Trên Windows cần PowerShell 7 trở lên.
            new AiProvider
            {
                Id = Copilot,
                Name = "GitHub Copilot CLI",
                Vendor = "GitHub",
                Executables = new[] { "copilot" },
                ExtraDirs = new[] { "%LOCALAPPDATA%/Microsoft/WinGet/Links", "~/.local/bin" },
                AskArgs = "-p {prompt} -s --no-ask-user",
                InstallWindows = "winget install GitHub.Copilot",
                InstallUnix = "curl -fsSL https://gh.io/copilot-install | bash",
                Website = "https://docs.github.com/en/copilot/how-tos/copilot-cli",
                SignInEn = "Needs a Copilot subscription. Run copilot login once. On Windows it needs PowerShell 7+.",
                SignInVi = "Cần gói Copilot. Chạy copilot login một lần. Trên Windows cần PowerShell 7 trở lên.",
            },

            // https://cursor.com/docs/cli — ở chế độ -p, Cursor vẫn sửa file trong project nếu không chặn,
            // nên luôn chạy --mode ask (chỉ đọc). Bản cũ tên cursor-agent.
            new AiProvider
            {
                Id = Cursor,
                Name = "Cursor CLI",
                Vendor = "Cursor",
                Executables = new[] { "cursor-agent", "agent" },
                ExtraDirs = new[] { "%LOCALAPPDATA%/cursor-agent", "~/.local/bin" },
                AskArgs = "-p {prompt} --mode ask --output-format text",
                InstallWindows = "irm 'https://cursor.com/install?win32=true' | iex",
                InstallUnix = "curl https://cursor.com/install -fsS | bash",
                Website = "https://cursor.com/docs/cli",
                SignInEn = "Run agent login once. Open the project with agent in a terminal once so the folder is trusted.",
                SignInVi = "Chạy agent login một lần. Mở project bằng agent trong terminal một lần để tin cậy thư mục.",
            },

            // https://antigravity.google/docs/cli/headless — agy -p in câu trả lời ra stdout.
            // Tắt sẵn: tài liệu nói gọi agy từ ứng dụng bên thứ ba bằng tài khoản Google cá nhân là không được hỗ trợ
            // và có thể bị khoá tài khoản; nên dùng với API key Gemini.
            new AiProvider
            {
                Id = Antigravity,
                Name = "Antigravity CLI",
                Vendor = "Google",
                Executables = new[] { "agy" },
                ExtraDirs = new[] { "%LOCALAPPDATA%/agy/bin", "~/.local/bin" },
                AskArgs = "-p {prompt}",
                InstallWindows = "irm https://antigravity.google/cli/install.ps1 | iex",
                InstallUnix = "curl -fsSL https://antigravity.google/cli/install.sh | bash",
                Website = "https://antigravity.google/docs/cli/headless",
                SignInEn = "Google says using agy from other apps with a personal Google sign-in is not supported and may get the account suspended. Use a Gemini API key (GEMINI_API_KEY with modelProvider \"gemini\").",
                SignInVi = "Google ghi rõ: gọi agy từ ứng dụng khác bằng tài khoản Google cá nhân là không được hỗ trợ, có thể bị khoá tài khoản. Hãy dùng API key Gemini (GEMINI_API_KEY và modelProvider \"gemini\").",
                OffByDefault = true,
            },

            // https://github.com/google-gemini/gemini-cli — từ 18/06/2026 Google ngừng cho tài khoản thường,
            // chỉ còn chạy với API key Gemini trả phí hoặc gói doanh nghiệp. Cần Node.js 20+.
            new AiProvider
            {
                Id = Gemini,
                Name = "Gemini CLI",
                Vendor = "Google",
                Executables = new[] { "gemini" },
                // Bản cài qua npm là file .cmd: gửi câu hỏi qua stdin (Gemini nối stdin vào sau câu -p) để không đi qua cmd.exe.
                AskArgs = "-p \"Answer the request given on standard input.\"",
                PromptViaStdin = true,
                InstallWindows = "npm install -g @google/gemini-cli",
                InstallUnix = "npm install -g @google/gemini-cli",
                Website = "https://github.com/google-gemini/gemini-cli",
                SignInEn = "Since June 2026 it only works with a paid Gemini API key (GEMINI_API_KEY) or an enterprise plan. Needs Node.js 20+.",
                SignInVi = "Từ 06/2026 chỉ chạy với API key Gemini trả phí (GEMINI_API_KEY) hoặc gói doanh nghiệp. Cần Node.js 20+.",
                OffByDefault = true,
            },
        };
    }
}
