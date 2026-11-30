using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Gnurt.Editor;
using UnityEditor;
using UnityEngine;

namespace Gnurt.LogicMap
{
    /// <summary>
    /// Nút "AI đọc flow": nhờ công cụ AI đọc script và file của một scene/prefab rồi giải thích toàn bộ luồng.
    /// Mỗi lần chỉ đọc một mục. Kết quả lưu trong Library nên đóng mở Unity vẫn còn; không commit.
    /// </summary>
    internal static class AiFlowReader
    {
        const string StorePath = "Library/Gnurt/LogicMap/AiReads.json";
        const int MaxReadings = 200;
        const int TimeoutMs = 600000; // đọc cả một scene có thể mất vài phút

        [Serializable]
        public sealed class Reading
        {
            public string path;
            public string text;
            public string provider; // công cụ đã trả lời
            public string fallback; // công cụ lỗi trước đó (nếu có)
            public float seconds;
            public string time;     // lúc đọc xong (ISO 8601, giờ máy)

            public DateTime Time => DateTime.TryParse(time, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var t) ? t : DateTime.MinValue;
        }

        [Serializable]
        sealed class Store
        {
            public List<Reading> readings = new List<Reading>();
        }

        /// <summary>Lần đọc gần nhất không ra kết quả: lỗi, hoặc người dùng bấm Dừng. Chỉ giữ trong phiên.</summary>
        public readonly struct Problem
        {
            public readonly string Text;
            public readonly bool IsError;

            public Problem(string text, bool isError)
            {
                Text = text;
                IsError = isError;
            }
        }

        static Store _store;
        static readonly Dictionary<string, Problem> Problems = new Dictionary<string, Problem>();
        static CancellationTokenSource _cancel;
        static double _startedAt;

        /// <summary>Bắn trên main thread khi bắt đầu hay kết thúc một lần đọc.</summary>
        public static event Action Changed;

        public static bool Busy => _cancel != null;
        public static string BusyPath { get; private set; }
        public static string BusyName { get; private set; }
        public static string AskingProvider { get; private set; }
        public static double Elapsed => Busy ? EditorApplication.timeSinceStartup - _startedAt : 0;

        public static Reading Get(string path) => Load().readings.FirstOrDefault(r => r.path == path);

        public static bool TryGetProblem(string path, out Problem problem) => Problems.TryGetValue(path, out problem);

        /// <summary>Có file của mục (scene/prefab, script) sửa sau lần đọc này không: nếu có thì nên đọc lại.</summary>
        public static bool IsStale(Reading reading, SectionInfo section)
        {
            var time = reading?.Time ?? DateTime.MinValue;
            if (time == DateTime.MinValue || section == null) return false;
            foreach (string path in section.scripts.Prepend(section.path))
            {
                try
                {
                    if (File.Exists(path) && File.GetLastWriteTime(path) > time) return true;
                }
                catch (IOException)
                {
                    // không đọc được giờ sửa: bỏ qua file này
                }
            }
            return false;
        }

        /// <summary>Bắt đầu đọc flow của một scene/prefab. Gọi ở main thread.</summary>
        public static void Read(SectionInfo section, ProjectAnalysis analysis)
        {
            if (Busy || section == null || analysis == null || AiTools.Chain().Count == 0) return;

            // Unity nạp lại script hay tắt giữa chừng thì tắt luôn công cụ AI, không để chạy mồ côi.
            AssemblyReloadEvents.beforeAssemblyReload -= Stop;
            AssemblyReloadEvents.beforeAssemblyReload += Stop;
            EditorApplication.quitting -= Stop;
            EditorApplication.quitting += Stop;

            string prompt = AiPrompt.ReadFlow(AiContext.ForSection(analysis, section), section.kind, section.name, section.path,
                Loc.Current == Language.Vietnamese);
            var cancel = new CancellationTokenSource();
            _cancel = cancel;
            _startedAt = EditorApplication.timeSinceStartup;
            BusyPath = section.path;
            BusyName = section.name;
            AskingProvider = AiTools.Primary?.Name;
            Problems.Remove(section.path);
            Changed?.Invoke();

            string path = section.path;
            AiTools.AskAsync(prompt, cancel.Token, TimeoutMs).ContinueWith(task => MainThread.Run(() => Finish(task, cancel, path)));
        }

        /// <summary>Dừng lần đọc đang chạy: tắt tiến trình của công cụ AI.</summary>
        public static void Stop() => _cancel?.Cancel();

        static void Finish(Task<AiAnswer> task, CancellationTokenSource cancel, string path)
        {
            float seconds = (float)Elapsed;
            if (_cancel == cancel)
            {
                _cancel = null;
                BusyPath = null;
                BusyName = null;
                AskingProvider = null;
            }
            cancel.Dispose();

            if (task.Status != TaskStatus.RanToCompletion)
            {
                Problems[path] = new Problem(task.Exception?.GetBaseException().Message ?? "?", true);
            }
            else
            {
                var answer = task.Result;
                var failed = answer.Attempts.Where(a => !a.Success && a.Error != "cancelled").ToList();
                if (answer.Success)
                {
                    Save(new Reading
                    {
                        path = path,
                        text = answer.Answer.Output,
                        provider = AiTools.Provider(answer.Answer.ProviderId)?.Name,
                        fallback = failed.Count == 0 ? null : string.Join(", ", failed.Select(a => AiTools.Provider(a.ProviderId)?.Name)),
                        seconds = seconds,
                        time = DateTime.Now.ToString("o", CultureInfo.InvariantCulture),
                    });
                }
                else if (answer.Cancelled)
                {
                    Problems[path] = new Problem(Loc.T("Stopped.", "Đã dừng."), false);
                }
                else if (answer.Attempts.Count == 0)
                {
                    Problems[path] = new Problem(Loc.T("No AI tool is ready. Install one or check Settings.",
                        "Chưa có công cụ AI nào dùng được. Cài một công cụ hoặc xem trang Cài đặt."), true);
                }
                else
                {
                    string lines = string.Join("\n", failed.Select(a => $"• {AiTools.Provider(a.ProviderId)?.Name}: {CSharpSource.Shorten(a.Error ?? "", 160)}"));
                    Problems[path] = new Problem(
                        Loc.T("No tool could finish reading:\n", "Không công cụ nào đọc xong:\n") + lines +
                        Loc.T("\nCheck that each tool is signed in (Settings > Test).", "\nKiểm tra từng công cụ đã đăng nhập chưa (Cài đặt > Thử hỏi)."), true);
                }
            }
            Changed?.Invoke();
        }

        static Store Load()
        {
            if (_store != null) return _store;
            try
            {
                _store = File.Exists(StorePath) ? JsonUtility.FromJson<Store>(File.ReadAllText(StorePath)) : null;
            }
            catch (Exception)
            {
                _store = null; // file hỏng: bắt đầu lại
            }
            return _store ??= new Store();
        }

        static void Save(Reading reading)
        {
            var readings = Load().readings;
            readings.RemoveAll(r => r.path == reading.path);
            readings.Add(reading);
            if (readings.Count > MaxReadings) readings.RemoveRange(0, readings.Count - MaxReadings);
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(StorePath));
                File.WriteAllText(StorePath, JsonUtility.ToJson(_store, true));
            }
            catch (Exception e)
            {
                Debug.LogWarning("[LogicMap] Không lưu được kết quả AI đọc flow: " + e.Message);
            }
        }
    }
}
