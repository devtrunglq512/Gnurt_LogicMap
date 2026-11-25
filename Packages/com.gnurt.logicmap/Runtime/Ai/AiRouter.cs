using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace Gnurt.LogicMap
{
    /// <summary>Kết quả một lần hỏi một công cụ AI.</summary>
    internal sealed class AiAttempt
    {
        public string ProviderId;
        public bool Success;
        public string Output; // câu trả lời (khi thành công)
        public string Error;  // lý do lỗi: chưa đăng nhập, hết lượt, quá giờ...
    }

    /// <summary>Kết quả cuối: câu trả lời của công cụ đầu tiên làm được, kèm các lần thử đã hỏng.</summary>
    internal sealed class AiAnswer
    {
        public AiAttempt Answer; // null nếu mọi công cụ đều hỏng
        public readonly List<AiAttempt> Attempts = new List<AiAttempt>();
        public bool Cancelled;   // người dùng bấm Dừng: không thử công cụ kế tiếp nữa
        public bool Success => Answer != null;
    }

    /// <summary>
    /// Chọn công cụ AI theo thứ tự người dùng xếp, có dự phòng: công cụ đầu lỗi (chưa đăng nhập, hết lượt,
    /// quá giờ...) thì tự chuyển sang công cụ kế tiếp, để LogicMap không phụ thuộc một nhà cung cấp nào.
    /// </summary>
    internal static class AiRouter
    {
        /// <summary>
        /// Thứ tự dùng: giữ thứ tự đã lưu, bỏ id không còn hỗ trợ; công cụ mới (chưa có trong bản lưu)
        /// thêm vào cuối theo thứ tự mặc định.
        /// </summary>
        public static List<string> NormalizeOrder(IEnumerable<string> saved, IEnumerable<string> known)
        {
            var knownList = known.ToList();
            var result = new List<string>();
            foreach (string id in saved ?? Enumerable.Empty<string>())
            {
                string trimmed = id?.Trim();
                if (!string.IsNullOrEmpty(trimmed) && knownList.Contains(trimmed) && !result.Contains(trimmed)) result.Add(trimmed);
            }
            foreach (string id in knownList)
                if (!result.Contains(id)) result.Add(id);
            return result;
        }

        /// <summary>Các công cụ sẽ thử, theo thứ tự: đang bật và đã sẵn sàng trên máy.</summary>
        public static List<string> Chain(IEnumerable<string> order, ICollection<string> disabled, Func<string, bool> isReady) =>
            order.Where(id => !disabled.Contains(id) && isReady(id)).ToList();

        /// <summary>Hỏi lần lượt từng công cụ trong chuỗi cho tới khi có câu trả lời, hoặc tới khi bị huỷ.</summary>
        public static async Task<AiAnswer> AskAsync(IEnumerable<string> chain, string prompt, Func<string, string, Task<AiAttempt>> run,
            System.Threading.CancellationToken cancel = default)
        {
            var answer = new AiAnswer();
            foreach (string id in chain)
            {
                if (cancel.IsCancellationRequested)
                {
                    answer.Cancelled = true;
                    break;
                }
                AiAttempt attempt;
                try
                {
                    attempt = await run(id, prompt);
                }
                catch (Exception e)
                {
                    attempt = new AiAttempt { ProviderId = id, Error = e.Message };
                }
                attempt.ProviderId = id;
                if (attempt.Success && string.IsNullOrWhiteSpace(attempt.Output))
                {
                    attempt.Success = false;
                    attempt.Error = "empty answer";
                }
                answer.Attempts.Add(attempt);
                if (attempt.Success)
                {
                    answer.Answer = attempt;
                    break;
                }
            }
            if (!answer.Success && cancel.IsCancellationRequested) answer.Cancelled = true;
            return answer;
        }
    }
}
