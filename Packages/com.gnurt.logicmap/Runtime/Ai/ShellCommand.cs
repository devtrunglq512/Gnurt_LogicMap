namespace Gnurt.LogicMap
{
    /// <summary>Một lệnh gõ trong terminal, chạy ẩn từ Unity: Windows qua PowerShell, macOS/Linux qua bash.</summary>
    internal sealed class ShellCommand
    {
        public string FileName;
        public string Arguments;
        public string Display; // lệnh để người dùng tự gõ nếu muốn
        public string Shell;   // gõ lệnh trên ở đâu

        public static ShellCommand For(string command, bool windows)
        {
            if (windows)
            {
                // ExecutionPolicy Bypass chỉ áp dụng cho tiến trình này (như hướng dẫn cài của Codex),
                // để chạy được script cài và lệnh npm dạng .ps1; không đổi cài đặt của máy.
                return new ShellCommand
                {
                    FileName = "powershell.exe",
                    Arguments = $"-NoProfile -NonInteractive -ExecutionPolicy Bypass -Command \"{command.Replace("\"", "\\\"")}\"",
                    Display = command,
                    Shell = "PowerShell",
                };
            }
            // bash -l: nạp profile đăng nhập để có PATH như terminal (Unity mở từ Unity Hub thường thiếu npm, brew).
            return new ShellCommand
            {
                FileName = "/bin/bash",
                Arguments = $"-lc \"{command.Replace("\\", "\\\\").Replace("\"", "\\\"")}\"",
                Display = command,
                Shell = "Terminal",
            };
        }
    }
}
