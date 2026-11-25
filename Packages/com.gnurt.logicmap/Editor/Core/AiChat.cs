using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Gnurt.Editor;
using UnityEditor;
using UnityEngine;

namespace Gnurt.LogicMap
{
    /// <summary>
    /// Hội thoại với trợ lý AI, dùng chung cho mọi trang (chuyển trang vẫn giữ). Lưu trong SessionState nên
    /// Unity compile lại không mất, đóng Unity thì xoá. Mỗi câu hỏi đi theo chuỗi dự phòng của <see cref="AiTools"/>.
    /// </summary>
    internal static class AiChat
    {
        public const string User = "user";
        public const string Assistant = "ai";
        public const string Failure = "error";
        public const string Note = "note";

        [Serializable]
        public sealed class Message
        {
            public string role;
            public string text;
            public string provider; // công cụ đã trả lời
            public float seconds;   // trả lời mất bao lâu
            public string fallback; // công cụ nào hỏng trước đó (nếu có)
        }

        [Serializable]
        sealed class Store
        {
            public List<Message> messages = new List<Message>();
            public string draft;
        }

        const string SessionKey = "Gnurt.LogicMap.Chat";
        const int MaxMessages = 40;

        static Store _store;
        static CancellationTokenSource _cancel;
        static double _startedAt;

        /// <summary>Bắn trên main thread khi có tin mới, bắt đầu hay kết thúc một câu hỏi.</summary>
        public static event Action Changed;

        public static IReadOnlyList<Message> Messages => Load().messages;
        public static bool Busy => _cancel != null;
        public static double Elapsed => Busy ? EditorApplication.timeSinceStartup - _startedAt : 0;
        public static string AskingProvider { get; private set; }

        /// <summary>Câu đang gõ dở, giữ lại khi chuyển trang.</summary>
        public static string Draft
        {
            get => Load().draft ?? "";
            set
            {
                Load().draft = value;
                Save();
            }
        }

        static Store Load()
        {
            if (_store != null) return _store;
            string json = SessionState.GetString(SessionKey, "");
            try
            {
                _store = json.Length > 0 ? JsonUtility.FromJson<Store>(json) : null;
            }
            catch
            {
                _store = null; // dữ liệu hỏng: bắt đầu lại
            }
            return _store ??= new Store();
        }

        static void Save() => SessionState.SetString(SessionKey, JsonUtility.ToJson(Load()));

        /// <summary>Gửi câu hỏi kèm ngữ cảnh trang đang xem. Gọi ở main thread.</summary>
        public static void Send(string question, string context)
        {
            question = question?.Trim();
            if (Busy || string.IsNullOrEmpty(question)) return;
            var store = Load();
            var history = store.messages
                .Where(m => m.role == User || m.role == Assistant)
                .Select(m => new ChatTurn(m.role == User, m.text))
                .ToList();
            Add(new Message { role = User, text = question });
            store.draft = "";
            Save();

            // Unity nạp lại script hay tắt giữa chừng thì tắt luôn công cụ AI, không để chạy mồ côi.
            AssemblyReloadEvents.beforeAssemblyReload -= StopForReload;
            AssemblyReloadEvents.beforeAssemblyReload += StopForReload;
            EditorApplication.quitting -= Stop;
            EditorApplication.quitting += Stop;

            string prompt = AiPrompt.Build(context, history, question, Loc.Current == Language.Vietnamese);
            var cancel = new CancellationTokenSource();
            _cancel = cancel;
            _startedAt = EditorApplication.timeSinceStartup;
            AskingProvider = AiTools.Primary?.Name;
            Changed?.Invoke();

            AiTools.AskAsync(prompt, cancel.Token).ContinueWith(task => MainThread.Run(() => Finish(task, cancel)));
        }

        static void Finish(Task<AiAnswer> task, CancellationTokenSource cancel)
        {
            float seconds = (float)Elapsed;
            if (_cancel == cancel) _cancel = null;
            cancel.Dispose();
            AskingProvider = null;

            if (task.Status != TaskStatus.RanToCompletion)
            {
                Add(new Message { role = Failure, text = task.Exception?.GetBaseException().Message ?? "?" });
            }
            else
            {
                var answer = task.Result;
                var failed = answer.Attempts.Where(a => !a.Success && a.Error != "cancelled").ToList();
                if (answer.Success)
                {
                    Add(new Message
                    {
                        role = Assistant,
                        text = answer.Answer.Output,
                        provider = AiTools.Provider(answer.Answer.ProviderId)?.Name,
                        seconds = seconds,
                        fallback = failed.Count == 0 ? null : string.Join(", ", failed.Select(a => AiTools.Provider(a.ProviderId)?.Name)),
                    });
                }
                else if (answer.Cancelled)
                {
                    Add(new Message { role = Note, text = Loc.T("Stopped.", "Đã dừng.") });
                }
                else if (answer.Attempts.Count == 0)
                {
                    Add(new Message { role = Failure, text = Loc.T("No AI tool is ready. Install one or check Settings.", "Chưa có công cụ AI nào dùng được. Cài một công cụ hoặc xem trang Cài đặt.") });
                }
                else
                {
                    string lines = string.Join("\n", failed.Select(a => $"• {AiTools.Provider(a.ProviderId)?.Name}: {CSharpSource.Shorten(a.Error ?? "", 160)}"));
                    Add(new Message
                    {
                        role = Failure,
                        text = Loc.T("No tool could answer:\n", "Không công cụ nào trả lời được:\n") + lines +
                               Loc.T("\nCheck that each tool is signed in (Settings > Test).", "\nKiểm tra từng công cụ đã đăng nhập chưa (Cài đặt > Thử hỏi)."),
                    });
                }
            }
            Save();
            Changed?.Invoke();
        }

        static void Add(Message message)
        {
            var messages = Load().messages;
            messages.Add(message);
            if (messages.Count > MaxMessages) messages.RemoveRange(0, messages.Count - MaxMessages);
        }

        /// <summary>Dừng câu hỏi đang chạy: tắt tiến trình của công cụ AI.</summary>
        public static void Stop() => _cancel?.Cancel();

        static void StopForReload()
        {
            if (!Busy) return;
            _cancel.Cancel();
            // Sau khi nạp lại, câu trả lời không về được nữa nên ghi chú luôn bây giờ.
            Add(new Message { role = Note, text = Loc.T("Stopped because Unity reloaded scripts. Ask again.", "Đã dừng vì Unity nạp lại script. Hãy hỏi lại.") });
            Save();
        }

        public static void Clear()
        {
            Stop();
            Load().messages.Clear();
            Save();
            Changed?.Invoke();
        }
    }
}
