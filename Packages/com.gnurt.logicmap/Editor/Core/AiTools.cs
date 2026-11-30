using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using UnityEditor;
using UnityEngine;

namespace Gnurt.LogicMap
{
    /// <summary>
    /// Các công cụ AI trên máy: tìm xem có cái nào, theo thứ tự người dùng xếp, hỏi theo chuỗi dự phòng
    /// (công cụ đầu lỗi thì sang công cụ kế). Cài đặt lưu riêng cho từng người (không commit) vì mỗi máy cài khác nhau.
    /// </summary>
    internal static class AiTools
    {
        public enum Status
        {
            Unknown,
            Checking,
            Ready,
            Missing,
        }

        public sealed class ToolState
        {
            public Status Status;
            public string Version;
            public string Path;
            public bool Testing;
            public bool? TestOk;
            public string TestMessage;
        }

        const string Prefix = "Gnurt.LogicMap.Ai.";
        const int VersionTimeoutMs = 15000;
        const int AskTimeoutMs = 300000; // AI có thể phải đọc code trước khi trả lời
        public const string TestPrompt = "Reply with exactly one word: OK";

        static readonly Dictionary<string, ToolState> States = new Dictionary<string, ToolState>();
        static bool _restored;

        /// <summary>Bắn trên main thread khi trạng thái, thứ tự hay kết quả thử đổi.</summary>
        public static event Action Changed;

        static bool Windows => Application.platform == RuntimePlatform.WindowsEditor;

        // ---------- Cài đặt riêng từng người ----------

        public static List<string> Order
        {
            get => AiRouter.NormalizeOrder(Get("Order")?.Split(','), AiProviders.Ids);
            set => Set("Order", string.Join(",", value));
        }

        public static bool IsEnabled(string id)
        {
            string value = Get("Enabled." + id);
            if (value != null) return value == "1";
            if (id == CustomAiProvider.Id) return !string.IsNullOrEmpty(CustomExecutable);
            return !(AiProviders.Find(id)?.OffByDefault ?? true);
        }

        public static void SetEnabled(string id, bool enabled)
        {
            Set("Enabled." + id, enabled ? "1" : "0");
            Changed?.Invoke();
        }

        /// <summary>Đưa công cụ lên (delta = -1) hoặc xuống (+1) trong thứ tự dùng.</summary>
        public static void Move(string id, int delta)
        {
            var order = Order;
            int from = order.IndexOf(id);
            int to = Mathf.Clamp(from + delta, 0, order.Count - 1);
            if (from < 0 || from == to) return;
            order.RemoveAt(from);
            order.Insert(to, id);
            Order = order;
            Changed?.Invoke();
        }

        public static string PathOverride(string id) => Get("Path." + id);

        public static void SetPathOverride(string id, string path)
        {
            Set("Path." + id, path);
            Check(id);
        }

        public static string CustomName { get => Get("Custom.Name"); set => Set("Custom.Name", value); }
        public static string CustomExecutable { get => Get("Custom.Exe"); set => Set("Custom.Exe", value); }
        public static string CustomArgs { get => Get("Custom.Args"); set => Set("Custom.Args", value); }
        public static bool CustomViaStdin { get => Get("Custom.Stdin") == "1"; set => Set("Custom.Stdin", value ? "1" : "0"); }

        static string Get(string key)
        {
            string value = EditorUserSettings.GetConfigValue(Prefix + key);
            return string.IsNullOrWhiteSpace(value) ? null : value;
        }

        static void Set(string key, string value) => EditorUserSettings.SetConfigValue(Prefix + key, value?.Trim() ?? "");

        // ---------- Trạng thái ----------

        public static AiProvider Provider(string id) =>
            id == CustomAiProvider.Id ? CustomAiProvider.Create(CustomName, CustomExecutable, CustomArgs, CustomViaStdin) : AiProviders.Find(id);

        public static ToolState StateOf(string id)
        {
            if (!States.TryGetValue(id, out var state)) States[id] = state = new ToolState();
            return state;
        }

        /// <summary>Các công cụ sẽ được hỏi, theo thứ tự: đang bật, đã có trên máy và hỏi được từ Unity.</summary>
        public static List<string> Chain()
        {
            var order = Order;
            return AiRouter.Chain(order, order.Where(id => !IsEnabled(id)).ToList(),
                id => StateOf(id).Status == Status.Ready && (Provider(id)?.CanAsk ?? false));
        }

        /// <summary>Công cụ dùng đầu tiên. null nếu chưa có công cụ nào dùng được.</summary>
        public static AiProvider Primary => Chain().Select(Provider).FirstOrDefault();

        public static bool IsChecking => States.Values.Any(s => s.Status == Status.Checking);

        /// <summary>Lần đầu trong phiên thì tìm mọi công cụ; các lần sau dùng kết quả đã có.</summary>
        public static void EnsureChecked()
        {
            if (_restored) return;
            _restored = true;
            foreach (string id in Order)
            {
                // Unity trả về "" (không phải null) khi chưa có giá trị, nên phải kiểm tra rỗng.
                string cached = SessionState.GetString(Prefix + "State." + id, "");
                if (cached.Length > 0) Apply(id, cached, notify: false);
                else Check(id);
            }
            Changed?.Invoke();
        }

        public static void CheckAll()
        {
            foreach (string id in Order) Check(id);
        }

        /// <summary>Tìm lại một công cụ: chạy lệnh xem version ở thread nền.</summary>
        public static void Check(string id)
        {
            var provider = Provider(id);
            var state = StateOf(id);
            if (provider == null || state.Status == Status.Checking) return;

            var candidates = new List<string>();
            if (PathOverride(id) != null) candidates.Add(PathOverride(id));
            string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            string pathEnv = Environment.GetEnvironmentVariable("PATH");
            if (id == CustomAiProvider.Id)
            {
                string exe = CustomExecutable;
                if (exe != null && (exe.Contains("/") || exe.Contains("\\"))) candidates.Add(exe);
                else if (exe != null) candidates.AddRange(CliLocator.Candidates(new[] { exe }, pathEnv, home, appData, localAppData, Windows));
            }
            else
            {
                candidates.AddRange(CliLocator.Candidates(provider.Executables, pathEnv, home, appData, localAppData, Windows, provider.ExtraDirs));
            }

            state.Status = Status.Checking;
            Changed?.Invoke();
            string versionArgs = provider.VersionArgs;
            Task.Run(() => Probe(candidates, versionArgs)).ContinueWith(task =>
            {
                string result = task.Status == TaskStatus.RanToCompletion ? task.Result : "-";
                MainThread.Run(() =>
                {
                    SessionState.SetString(Prefix + "State." + id, result);
                    Apply(id, result, notify: true);
                });
            });
        }

        static void Apply(string id, string value, bool notify)
        {
            var state = StateOf(id);
            int bar = value.IndexOf('|');
            state.Status = bar > 0 ? Status.Ready : Status.Missing;
            state.Path = bar > 0 ? value.Substring(0, bar) : null;
            state.Version = bar > 0 ? value.Substring(bar + 1) : null;
            if (notify) Changed?.Invoke();
        }

        // Chạy ở thread nền: không gọi API của Unity ở đây.
        static string Probe(List<string> candidates, string versionArgs)
        {
            foreach (string path in candidates.Distinct())
            {
                if (!File.Exists(path)) continue;
                var output = new StringBuilder();
                var (fileName, args) = ProcessRunner.Wrap(path, versionArgs);
                var result = ProcessRunner.RunAsync(fileName, args, line =>
                {
                    lock (output) output.AppendLine(line);
                }, VersionTimeoutMs).Result;
                if (result.Error != null || result.TimedOut) continue;
                string text;
                lock (output) text = output.ToString();
                // Công cụ tự khai có thể in version kiểu khác: chạy được (mã 0) là đủ.
                string version = CliLocator.ParseVersion(text) ?? (result.ExitCode == 0 ? "ok" : null);
                if (version != null) return path + "|" + version;
            }
            return "-";
        }

        // ---------- Hỏi ----------

        /// <summary>Hỏi theo chuỗi dự phòng. Chạy trong thư mục project để công cụ đọc được code nếu cần.</summary>
        /// <param name="timeoutMs">Mỗi công cụ được chờ tối đa chừng này rồi chuyển sang công cụ kế.</param>
        public static Task<AiAnswer> AskAsync(string prompt, CancellationToken cancel = default, int timeoutMs = AskTimeoutMs) =>
            AskAsync(Chain(), prompt, cancel, timeoutMs);

        static Task<AiAnswer> AskAsync(List<string> chain, string prompt, CancellationToken cancel = default, int timeoutMs = AskTimeoutMs)
        {
            // Lấy sẵn mọi thứ cần ở main thread; phần chạy lệnh đi ở thread nền.
            string projectRoot = Directory.GetParent(Application.dataPath)?.FullName;
            var jobs = chain.ToDictionary(id => id, id => (provider: Provider(id), path: StateOf(id).Path));
            return AiRouter.AskAsync(chain, prompt, (id, text) => RunOne(jobs[id].provider, jobs[id].path, text, projectRoot, timeoutMs, cancel), cancel);
        }

        static async Task<AiAttempt> RunOne(AiProvider provider, string path, string prompt, string workingDirectory, int timeoutMs, CancellationToken cancel)
        {
            if (provider == null || !provider.CanAsk || path == null)
                return new AiAttempt { Error = "not available" };

            // Câu hỏi đi qua dòng lệnh mà công cụ lại là file .cmd (cài qua npm) thì phải lọc ký tự cmd.exe hiểu thành lệnh.
            bool viaCmd = path.EndsWith(".cmd", StringComparison.OrdinalIgnoreCase) || path.EndsWith(".bat", StringComparison.OrdinalIgnoreCase);
            string argumentPrompt = viaCmd && !provider.PromptViaStdin ? CliLocator.SanitizeForCmd(prompt) : prompt;

            var output = new StringBuilder();
            var errors = new List<string>();
            var (fileName, args) = ProcessRunner.Wrap(path, provider.BuildAskArguments(argumentPrompt));
            var result = await ProcessRunner.RunAsync(fileName, args,
                line => { lock (output) output.AppendLine(ProcessRunner.StripAnsi(line)); },
                timeoutMs,
                line => { lock (errors) errors.Add(ProcessRunner.StripAnsi(line)); },
                provider.PromptViaStdin ? prompt : null,
                workingDirectory,
                cancel);

            string text;
            lock (output) text = output.ToString().Trim();
            if (result.Succeeded && text.Length > 0) return new AiAttempt { Success = true, Output = text };
            if (result.Cancelled) return new AiAttempt { Error = "cancelled" };

            string reason = result.Error ?? (result.TimedOut ? "timed out" : $"exit code {result.ExitCode}");
            string detail;
            lock (errors) detail = string.Join(" ", errors.Where(e => !string.IsNullOrWhiteSpace(e)).Reverse().Take(2).Reverse());
            return new AiAttempt { Error = string.IsNullOrEmpty(detail) ? reason : $"{reason}: {detail}" };
        }

        /// <summary>Hỏi thử một câu ngắn để biết công cụ đã đăng nhập và trả lời được chưa.</summary>
        public static void Test(string id)
        {
            var state = StateOf(id);
            if (state.Testing || state.Status != Status.Ready) return;
            state.Testing = true;
            state.TestOk = null;
            Changed?.Invoke();
            AskAsync(new List<string> { id }, TestPrompt).ContinueWith(task => MainThread.Run(() =>
            {
                state.Testing = false;
                var attempt = task.Status == TaskStatus.RanToCompletion ? task.Result.Attempts.FirstOrDefault() : null;
                state.TestOk = attempt?.Success ?? false;
                string message = attempt == null ? task.Exception?.GetBaseException().Message : attempt.Success ? attempt.Output : attempt.Error;
                state.TestMessage = CSharpSource.Shorten(message ?? "", 160);
                Changed?.Invoke();
            }));
        }
    }
}
