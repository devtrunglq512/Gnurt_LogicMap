using System;
using System.Diagnostics;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Gnurt.LogicMap
{
    internal readonly struct ProcessResult
    {
        public readonly int ExitCode;
        public readonly bool TimedOut;
        public readonly bool Cancelled; // người dùng bấm Dừng
        public readonly string Error;   // không chạy được lệnh (không có file...), null nếu chạy được

        public ProcessResult(int exitCode, bool timedOut, string error, bool cancelled = false)
        {
            ExitCode = exitCode;
            TimedOut = timedOut;
            Error = error;
            Cancelled = cancelled;
        }

        public bool Succeeded => Error == null && !TimedOut && !Cancelled && ExitCode == 0;
    }

    /// <summary>
    /// Chạy một lệnh ẩn (không mở cửa sổ console), đọc từng dòng output, không làm đứng Unity.
    /// <c>onLine</c> được gọi ở thread nền: không gọi API của Unity trong đó.
    /// </summary>
    internal static class ProcessRunner
    {
        /// <param name="onLine">Nhận từng dòng stdout (và cả stderr nếu không truyền onError).</param>
        /// <param name="onError">Nhận riêng stderr, để tách câu trả lời khỏi log/lỗi của công cụ.</param>
        /// <param name="stdin">Nội dung gửi vào stdin rồi đóng lại (vd câu hỏi dài cho AI); null = không gửi gì.</param>
        /// <param name="workingDirectory">Thư mục chạy lệnh; null = thư mục hiện tại.</param>
        /// <param name="cancel">Huỷ thì tắt tiến trình ngay (nút Dừng).</param>
        public static Task<ProcessResult> RunAsync(string fileName, string arguments, Action<string> onLine, int timeoutMs,
            Action<string> onError = null, string stdin = null, string workingDirectory = null, CancellationToken cancel = default)
        {
            return Task.Run(() =>
            {
                try
                {
                    var info = new ProcessStartInfo(fileName, arguments ?? "")
                    {
                        UseShellExecute = false,
                        RedirectStandardOutput = true,
                        RedirectStandardError = true,
                        RedirectStandardInput = stdin != null,
                        CreateNoWindow = true,
                        StandardOutputEncoding = Encoding.UTF8,
                        StandardErrorEncoding = Encoding.UTF8,
                    };
                    if (!string.IsNullOrEmpty(workingDirectory)) info.WorkingDirectory = workingDirectory;
                    var errorSink = onError ?? onLine;
                    using (var process = new Process { StartInfo = info })
                    {
                        process.OutputDataReceived += (_, e) => { if (e.Data != null) onLine?.Invoke(e.Data); };
                        process.ErrorDataReceived += (_, e) => { if (e.Data != null) errorSink?.Invoke(e.Data); };
                        process.Start();
                        process.BeginOutputReadLine();
                        process.BeginErrorReadLine();
                        if (stdin != null)
                        {
                            // Ghi UTF-8 không BOM: một số CLI đọc nhầm BOM thành ký tự đầu câu hỏi.
                            var bytes = new UTF8Encoding(false).GetBytes(stdin);
                            process.StandardInput.BaseStream.Write(bytes, 0, bytes.Length);
                            process.StandardInput.Close();
                        }

                        // Huỷ thì tắt ngay trên thread gọi Cancel (kể cả lúc Unity sắp nạp lại script),
                        // không chờ vòng lặp bên dưới.
                        var watch = Stopwatch.StartNew();
                        using (cancel.Register(() => Kill(process)))
                        {
                            while (!process.WaitForExit(100))
                            {
                                bool cancelled = cancel.IsCancellationRequested;
                                if (!cancelled && watch.ElapsedMilliseconds < timeoutMs) continue;
                                Kill(process);
                                process.WaitForExit(2000);
                                return new ProcessResult(-1, !cancelled, null, cancelled);
                            }
                        }
                        if (cancel.IsCancellationRequested) return new ProcessResult(-1, false, null, true);
                        process.WaitForExit(); // chờ đọc hết output còn lại
                        return new ProcessResult(process.ExitCode, false, null);
                    }
                }
                catch (Exception e)
                {
                    return new ProcessResult(-1, false, e.Message);
                }
            });
        }

        /// <summary>
        /// Tắt tiến trình và mọi tiến trình con. Trên Windows bản npm chạy qua cmd.exe rồi mới tới node:
        /// chỉ Kill() thì cmd.exe tắt còn node vẫn chạy tiếp.
        /// </summary>
        static void Kill(Process process)
        {
            try
            {
                if (process.HasExited) return;
                if (System.IO.Path.DirectorySeparatorChar == '\\')
                {
                    var info = new ProcessStartInfo(System.IO.Path.Combine(Environment.SystemDirectory, "taskkill.exe"), $"/PID {process.Id} /T /F")
                    {
                        UseShellExecute = false,
                        CreateNoWindow = true,
                    };
                    using (var killer = Process.Start(info)) killer?.WaitForExit(3000);
                }
                if (!process.HasExited) process.Kill();
            }
            catch
            {
                // đã thoát
            }
        }

        static readonly System.Text.RegularExpressions.Regex AnsiRegex =
            new System.Text.RegularExpressions.Regex(@"\x1B(?:\[[0-?]*[ -/]*[@-~]|\][^\x07]*\x07|[@-Z\\-_])");

        /// <summary>Bỏ mã màu và điều khiển con trỏ (ANSI) mà trình cài in ra cho terminal.</summary>
        public static string StripAnsi(string line) => line == null ? null : AnsiRegex.Replace(line, "").Replace("\r", "");

        /// <summary>
        /// File .cmd/.bat (bản cài qua npm trên Windows) phải chạy qua cmd.exe. Chỉ truyền vào đây tham số
        /// đã qua <see cref="CliLocator.SanitizeForCmd"/> nếu có chữ lấy từ người dùng hay từ project.
        /// </summary>
        public static (string fileName, string arguments) Wrap(string executable, string arguments)
        {
            if (executable.EndsWith(".cmd", StringComparison.OrdinalIgnoreCase) || executable.EndsWith(".bat", StringComparison.OrdinalIgnoreCase))
                return ("cmd.exe", $"/c \"\"{executable}\" {arguments}\"");
            return (executable, arguments);
        }
    }
}
