using System;
using System.Linq;
using Gnurt.Editor;
using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;

namespace Gnurt.LogicMap
{
    /// <summary>Phần giao diện tự vẽ lại khi trạng thái công cụ AI hay trình cài đổi.</summary>
    internal abstract class AiView : VisualElement
    {
        protected AiView()
        {
            RegisterCallback<AttachToPanelEvent>(_ =>
            {
                AiTools.Changed += Rebuild;
                AiInstaller.Changed += Rebuild;
                AiTools.EnsureChecked();
                Rebuild();
            });
            RegisterCallback<DetachFromPanelEvent>(_ =>
            {
                AiTools.Changed -= Rebuild;
                AiInstaller.Changed -= Rebuild;
            });
        }

        protected abstract void Rebuild();

        /// <summary>"AI: Claude Code +2" (kèm số công cụ dự phòng), "Đang cài…", "Chưa có AI".</summary>
        public static Label StatusBadge()
        {
            if (AiInstaller.IsRunning)
                return GnurtUI.Badge(Loc.T($"Installing {AiTools.Provider(AiInstaller.ProviderId)?.Name}…", $"Đang cài {AiTools.Provider(AiInstaller.ProviderId)?.Name}…"), BadgeKind.Accent);
            var chain = AiTools.Chain();
            if (chain.Count > 0)
            {
                string backup = chain.Count > 1 ? $" +{chain.Count - 1}" : "";
                var badge = GnurtUI.Badge("AI: " + AiTools.Provider(chain[0]).Name + backup, BadgeKind.Success);
                badge.tooltip = Loc.T("Order of use: ", "Thứ tự dùng: ") + string.Join(" → ", chain.Select(id => AiTools.Provider(id).Name));
                return badge;
            }
            if (AiTools.IsChecking) return GnurtUI.Badge(Loc.T("Looking for AI…", "Đang tìm AI…"));
            return GnurtUI.Badge(Loc.T("No AI tool", "Chưa có AI"), BadgeKind.Warning);
        }

        protected static void AddInstallerLog(VisualElement parent, int lines)
        {
            if (!AiInstaller.IsRunning && AiInstaller.State != AiInstaller.Status.Failed) return;
            if (AiInstaller.State == AiInstaller.Status.Failed) parent.Add(GnurtUI.Note(AiInstaller.Error, BadgeKind.Danger));
            var tail = AiInstaller.Tail(lines);
            if (tail.Count > 0) parent.Add(GnurtUI.Text(string.Join("\n", tail), "lm-log"));
        }
    }

    /// <summary>
    /// Vùng Trợ lý AI bên phải các trang: hỏi về trang đang xem (gửi kèm ngữ cảnh), xem câu trả lời và công cụ
    /// nào đã trả lời; chưa có công cụ AI thì gợi ý cài. Hội thoại dùng chung giữa các trang (<see cref="AiChat"/>).
    /// Ô nhập dựng một lần và giữ nguyên, để câu đang gõ không mất khi AI trả lời hay trạng thái đổi.
    /// </summary>
    internal sealed class AiPanel : AiView
    {
        const int SuggestedInstalls = 3;
        const float MinLogHeight = 96f;      // khung tin nhắn không thấp hơn, kể cả khi panel chi tiết rất dài
        const float WrappedLogHeight = 360f; // khi cột bên rơi xuống dưới chart
        readonly GnurtWindow _window;
        readonly Func<string> _context;
        readonly VisualElement _status = new VisualElement(); // badge, hướng dẫn, nút cài
        readonly ScrollView _log = new ScrollView(ScrollViewMode.Vertical);
        readonly VisualElement _busy;
        readonly Label _busyText;
        readonly TextField _input;
        readonly Button _send;
        readonly Button _clear;
        IVisualElementScheduledItem _timer;
        VisualElement _intro;           // lời giới thiệu, ẩn khi đã có hội thoại
        float _logMax = float.NaN;      // chiều cao tối đa đang đặt cho khung tin nhắn
        bool _followEnd = true;         // đang xem tin cuối thì giữ ở cuối khi có tin mới hay khung đổi cỡ

        /// <param name="context">Mô tả trang đang xem, lấy lúc bấm Gửi (để biết ô nào đang chọn).</param>
        public AiPanel(GnurtWindow window, Func<string> context)
        {
            _window = window;
            _context = context;

            var card = GnurtUI.Card(Loc.T("AI assistant", "Trợ lý AI"));
            Add(card);
            card.Add(_status);

            _log.AddToClassList("lm-chat__log");
            // Chỉ người dùng cuộn mới đổi chế độ bám cuối (ScrollView tự đặt lại thanh cuộn khi xếp lại, không tính).
            _log.RegisterCallback<WheelEvent>(_ => _log.schedule.Execute(UpdateFollow), TrickleDown.TrickleDown);
            _log.verticalScroller.RegisterCallback<PointerUpEvent>(_ => UpdateFollow(), TrickleDown.TrickleDown);
            _log.contentViewport.RegisterCallback<GeometryChangedEvent>(_ => KeepAtEnd());
            _log.contentContainer.RegisterCallback<GeometryChangedEvent>(_ => KeepAtEnd());
            card.Add(_log);

            _busyText = GnurtUI.Hint("");
            _busy = GnurtUI.Element("lm-chat__busy", _busyText, GnurtUI.Spacer(), GnurtUI.Button(Loc.T("Stop", "Dừng"), AiChat.Stop));
            card.Add(_busy);

            _input = new TextField { multiline = true, value = AiChat.Draft };
            _input.AddToClassList("lm-chat__input");
            _input.RegisterValueChangedCallback(e => AiChat.Draft = e.newValue);
            _input.RegisterCallback<KeyDownEvent>(OnInputKey, TrickleDown.TrickleDown);
            card.Add(_input);

            _send = GnurtUI.Button(Loc.T("Send", "Gửi"), Send, primary: true);
            _send.tooltip = Loc.T("Enter to send, Shift+Enter for a new line", "Enter để gửi, Shift+Enter để xuống dòng");
            _clear = GnurtUI.Button(Loc.T("Clear", "Xoá"), AiChat.Clear);
            _clear.tooltip = Loc.T("Clear the conversation", "Xoá hội thoại");
            var settings = GnurtUI.Button(Loc.T("AI settings", "Cài đặt AI"), () => _window.SelectPage(SettingsPage.PageId));
            card.Add(GnurtUI.Row(_send, _clear, settings));

            RegisterCallback<AttachToPanelEvent>(_ =>
            {
                AiChat.Changed += RebuildChat;
                _window?.rootVisualElement.RegisterCallback<GeometryChangedEvent>(FitLog);
                RebuildChat();
                _timer = schedule.Execute(UpdateBusy).Every(500);
            });
            RegisterCallback<DetachFromPanelEvent>(_ =>
            {
                AiChat.Changed -= RebuildChat;
                _window?.rootVisualElement.UnregisterCallback<GeometryChangedEvent>(FitLog);
                _timer?.Pause();
            });
            RegisterCallback<GeometryChangedEvent>(FitLog);
        }

        /// <summary>
        /// Cột bên phải nằm cạnh chart thì khung tin nhắn co lại để cả cột (chi tiết, tin nhắn, ô nhập) không cao hơn
        /// vùng nhìn thấy: nhiều tin vẫn thấy ô nhập mà không phải cuộn cả trang. Cột rơi xuống dưới (cửa sổ hẹp) thì giữ cỡ cố định.
        /// </summary>
        void FitLog(GeometryChangedEvent _)
        {
            float max = WrappedLogHeight;
            var side = parent;
            while (side != null && !side.ClassListContains("lm-side")) side = side.parent;
            var main = side?.parent?.Q(className: "lm-split__main");
            if (side != null && (main == null || Mathf.Abs(side.layout.y - main.layout.y) < 1f))
            {
                float others = side.layout.height - _log.layout.height; // chi tiết, tiêu đề, ô nhập, nút
                max = Mathf.Max(MinLogHeight, LogicMapPage.ContentHeight(_window) - others);
            }
            if (float.IsNaN(max) || Mathf.Abs(max - _logMax) < 1f) return;
            _logMax = max;
            _log.style.maxHeight = max;
        }

        void UpdateFollow() => _followEnd = _log.verticalScroller.value >= _log.verticalScroller.highValue - 4f;

        // Gọi trong GeometryChangedEvent của vùng nhìn/nội dung: ScrollView đăng ký trước nên đã tính lại vùng cuộn,
        // và cuộn ngay trong lượt xếp này thì khung vẽ ra đã ở cuối.
        void KeepAtEnd()
        {
            if (_followEnd) _log.verticalScroller.value = _log.verticalScroller.highValue;
        }

        // Trạng thái công cụ AI hoặc trình cài đổi: chỉ vẽ lại phần trên cùng.
        protected override void Rebuild()
        {
            _status.Clear();
            _intro = null;
            _status.Add(GnurtUI.Inline(StatusBadge()));

            var chain = AiTools.Chain();
            if (AiInstaller.IsRunning)
            {
                _status.Add(GnurtUI.Hint(Loc.T("Installing with the vendor's official installer. This can take a few minutes…",
                    "Đang cài bằng lệnh cài chính thức của nhà cung cấp, có thể mất vài phút…")));
            }
            else if (chain.Count > 0)
            {
                // Lời giới thiệu chỉ hiện khi chưa có hội thoại, để dành chỗ cho tin nhắn.
                _intro = new VisualElement();
                _intro.Add(GnurtUI.Hint(Loc.T(
                    "Ask about the page you are looking at. The AI may read the project's code but never changes it.",
                    "Hỏi về trang đang xem. AI được đọc code của project nhưng không sửa gì.")));
                if (chain.Count > 1)
                    _intro.Add(GnurtUI.Hint(Loc.T("Fallback: ", "Dự phòng: ") + string.Join(" → ", chain.Skip(1).Select(id => AiTools.Provider(id).Name))));
                _status.Add(_intro);
            }
            else if (AiTools.IsChecking)
            {
                _status.Add(GnurtUI.Hint(Loc.T("Looking for AI tools on this machine…", "Đang tìm công cụ AI trên máy…")));
            }
            else
            {
                _status.Add(GnurtUI.Hint(Loc.T(
                    "No AI tool is ready, so chat is off. Install one (several are better: they back each other up), sign in once, then press Check again.",
                    "Chưa có công cụ AI nào dùng được nên vùng chat đang tắt. Cài một công cụ (cài vài cái càng tốt, chúng dự phòng cho nhau), đăng nhập một lần, rồi bấm Kiểm tra lại.")));
                var installs = GnurtUI.Row();
                foreach (string id in AiTools.Order.Where(AiTools.IsEnabled)
                             .Where(id => AiInstaller.CommandFor(AiTools.Provider(id)) != null && AiTools.StateOf(id).Status == AiTools.Status.Missing)
                             .Take(SuggestedInstalls))
                {
                    string target = id;
                    installs.Add(GnurtUI.Button(Loc.T("Install ", "Cài ") + AiTools.Provider(id).Name, () => AiInstaller.Install(target)));
                }
                var check = GnurtUI.Button(Loc.T("Check again", "Kiểm tra lại"), AiTools.CheckAll);
                check.SetEnabled(!AiTools.IsChecking && !AiInstaller.IsRunning);
                installs.Add(check);
                _status.Add(installs);
            }
            AddInstallerLog(_status, 6);
            UpdateEnabled();
        }

        void RebuildChat()
        {
            _log.Clear();
            var messages = AiChat.Messages;
            if (messages.Count == 0)
                _log.Add(GnurtUI.Hint(Loc.T("For example: \"Where does the player go after winning this map?\"",
                    "Ví dụ: \"Thắng map này thì người chơi đi đâu?\"")));
            foreach (var message in messages) _log.Add(Bubble(message));
            _followEnd = true; // có tin mới thì luôn cuộn xuống tin cuối
            KeepAtEnd();
            UpdateBusy();
            UpdateEnabled();
        }

        static VisualElement Bubble(AiChat.Message message)
        {
            var bubble = GnurtUI.Element("lm-chat__msg");
            bubble.AddToClassList("lm-chat__msg--" + message.role);
            var text = GnurtUI.Text(message.text, "lm-chat__text");
            text.selection.isSelectable = true; // bôi đen để copy
            bubble.Add(text);
            if (message.role == AiChat.Assistant)
            {
                string meta = $"{message.provider} · {Mathf.RoundToInt(message.seconds)}s";
                if (!string.IsNullOrEmpty(message.fallback))
                    meta += Loc.T($" · {message.fallback} failed first", $" · {message.fallback} lỗi nên chuyển");
                bubble.Add(GnurtUI.Text(meta, "lm-chat__meta"));
            }
            return bubble;
        }

        void UpdateBusy()
        {
            bool busy = AiChat.Busy;
            _busy.style.display = busy ? DisplayStyle.Flex : DisplayStyle.None;
            if (busy)
                _busyText.text = Loc.T($"Asking {AiChat.AskingProvider}… {(int)AiChat.Elapsed}s", $"Đang hỏi {AiChat.AskingProvider}… {(int)AiChat.Elapsed}s");
        }

        void UpdateEnabled()
        {
            bool ready = AiTools.Chain().Count > 0;
            _input.SetEnabled(ready);
            _send.SetEnabled(ready && !AiChat.Busy);
            _clear.SetEnabled(AiChat.Messages.Count > 0);
            if (_intro != null) _intro.style.display = AiChat.Messages.Count == 0 ? DisplayStyle.Flex : DisplayStyle.None;
        }

        void Send()
        {
            if (AiChat.Busy || AiTools.Chain().Count == 0 || string.IsNullOrWhiteSpace(_input.value)) return;
            string question = _input.value;
            _input.value = "";
            AiChat.Send(question, _context?.Invoke());
        }

        // Enter để gửi, Shift+Enter để xuống dòng.
        void OnInputKey(KeyDownEvent e)
        {
            bool enter = e.keyCode == KeyCode.Return || e.keyCode == KeyCode.KeypadEnter || e.character == '\n' || e.character == '\r';
            if (!enter || e.shiftKey) return;
            if (e.keyCode == KeyCode.Return || e.keyCode == KeyCode.KeypadEnter) Send();
            e.StopImmediatePropagation();
#if UNITY_2023_2_OR_NEWER
            _input.focusController?.IgnoreEvent(e);
#else
            e.PreventDefault();
#endif
        }
    }

    /// <summary>Badge trên header: công cụ AI đang dùng, tự cập nhật mà không phải vẽ lại cả window.</summary>
    internal sealed class AiBadge : AiView
    {
        protected override void Rebuild()
        {
            Clear();
            var badge = StatusBadge();
            badge.style.marginLeft = 0;
            Add(badge);
        }
    }

    /// <summary>
    /// Danh sách công cụ AI ở trang Cài đặt: thứ tự dùng (lên/xuống), bật/tắt, cài, thử hỏi,
    /// chọn đường dẫn, và công cụ tự khai cho những gì LogicMap chưa biết.
    /// </summary>
    internal sealed class AiSettingsView : AiView
    {
        protected override void Rebuild()
        {
            Clear();
            Add(GnurtUI.Hint(Loc.T(
                "LogicMap asks the first ready tool in this order. If it fails (not signed in, out of quota, timeout…), it moves on to the next one. Saved per user, not committed.",
                "LogicMap hỏi công cụ dùng được đầu tiên theo thứ tự dưới. Công cụ đó lỗi (chưa đăng nhập, hết lượt, quá giờ…) thì tự chuyển sang công cụ kế. Lưu riêng cho từng người, không commit.")));

            var order = AiTools.Order;
            string primary = AiTools.Chain().FirstOrDefault();
            for (int i = 0; i < order.Count; i++) Add(Row(order[i], i, order.Count, order[i] == primary));

            AddInstallerLog(this, 6);
            Add(GnurtUI.Row(GnurtUI.Button(Loc.T("Check all again", "Tìm lại tất cả"), AiTools.CheckAll)));
            Add(CustomTool());
        }

        static VisualElement Row(string id, int index, int count, bool primary)
        {
            var provider = AiTools.Provider(id);
            var state = AiTools.StateOf(id);
            bool enabled = AiTools.IsEnabled(id);
            bool installing = AiInstaller.IsRunning;

            var row = GnurtUI.Element("lm-ai-row");
            row.EnableInClassList("lm-ai-row--off", !enabled);

            var head = GnurtUI.Element("lm-ai-row__head");
            head.Add(Arrow("▲", Loc.T("Use earlier", "Dùng trước"), index > 0, () => AiTools.Move(id, -1)));
            head.Add(Arrow("▼", Loc.T("Use later", "Dùng sau"), index < count - 1, () => AiTools.Move(id, +1)));
            var toggle = new Toggle { value = enabled, tooltip = Loc.T("Use this tool", "Dùng công cụ này") };
            toggle.AddToClassList("lm-ai-row__toggle");
            toggle.RegisterValueChangedCallback(e => AiTools.SetEnabled(id, e.newValue));
            head.Add(toggle);
            head.Add(GnurtUI.Text(provider.Name, "lm-ai-row__name"));
            if (!string.IsNullOrEmpty(provider.Vendor)) head.Add(GnurtUI.Text(provider.Vendor, "lm-ai-row__vendor"));
            head.Add(GnurtUI.Spacer());
            head.Add(StateBadge(provider, state));
            if (primary) head.Add(GnurtUI.Badge(Loc.T("used first", "dùng đầu tiên"), BadgeKind.Accent));
            row.Add(head);

            // Đường dẫn tìm thấy, hoặc hướng dẫn đăng nhập / lưu ý điều khoản.
            if (state.Path != null) row.Add(LogicMapUI.PathLine(state.Path));
            string note = Loc.T(provider.SignInEn, provider.SignInVi);
            if (!string.IsNullOrEmpty(note)) row.Add(provider.OffByDefault ? GnurtUI.Note(note, BadgeKind.Warning) : GnurtUI.Hint(note));
            if (state.TestOk.HasValue)
                row.Add(state.TestOk.Value
                    ? GnurtUI.Text(Loc.T("Test answer: ", "Thử hỏi, trả lời: ") + state.TestMessage, "lm-ai-row__ok")
                    : GnurtUI.Error(Loc.T("Test failed: ", "Thử hỏi bị lỗi: ") + state.TestMessage));

            var actions = GnurtUI.Row();
            if (state.Status == AiTools.Status.Missing && AiInstaller.CommandFor(provider) != null)
            {
                var install = GnurtUI.Button(Loc.T("Install", "Cài"), () => AiInstaller.Install(id), primary: true);
                install.SetEnabled(!installing);
                install.tooltip = AiInstaller.CommandFor(provider).Display;
                actions.Add(install);
            }
            if (state.Status == AiTools.Status.Ready && provider.CanAsk)
            {
                var test = GnurtUI.Button(state.Testing ? Loc.T("Asking…", "Đang hỏi…") : Loc.T("Test", "Thử hỏi"), () => AiTools.Test(id));
                test.SetEnabled(!state.Testing);
                test.tooltip = Loc.T("Sends a tiny question to check it is signed in: ", "Gửi một câu hỏi rất ngắn để biết đã đăng nhập chưa: ") + AiTools.TestPrompt;
                actions.Add(test);
            }
            actions.Add(GnurtUI.Button(Loc.T("Pick file…", "Chọn file…"), () =>
            {
                string file = EditorUtility.OpenFilePanel(Loc.T($"Find {provider.Name}", $"Tìm {provider.Name}"), "", "");
                if (!string.IsNullOrEmpty(file)) AiTools.SetPathOverride(id, file);
            }));
            if (AiTools.PathOverride(id) != null)
                actions.Add(GnurtUI.Button(Loc.T("Auto-detect", "Tự tìm"), () => AiTools.SetPathOverride(id, null)));
            if (!string.IsNullOrEmpty(provider.Website))
                actions.Add(GnurtUI.Button(Loc.T("Docs", "Tài liệu"), () => UnityEngine.Application.OpenURL(provider.Website)));
            row.Add(actions);
            return row;
        }

        static Label StateBadge(AiProvider provider, AiTools.ToolState state)
        {
            switch (state.Status)
            {
                case AiTools.Status.Ready:
                    return provider.CanAsk
                        ? GnurtUI.Badge(state.Version == "ok" ? Loc.T("ready", "sẵn sàng") : state.Version, BadgeKind.Success)
                        : GnurtUI.Badge(Loc.T("needs arguments", "thiếu tham số hỏi"), BadgeKind.Warning);
                case AiTools.Status.Missing:
                    return GnurtUI.Badge(Loc.T("not installed", "chưa cài"));
                default:
                    return GnurtUI.Badge(Loc.T("checking…", "đang tìm…"));
            }
        }

        static Label Arrow(string text, string tip, bool enabled, Action onClick)
        {
            var arrow = GnurtUI.Text(text, "lm-ai-row__arrow");
            arrow.tooltip = tip;
            arrow.SetEnabled(enabled);
            if (enabled) arrow.RegisterCallback<ClickEvent>(_ => onClick());
            return arrow;
        }

        // Công cụ chưa có sẵn trong danh sách (Aider, opencode, công cụ nội bộ...): tự khai lệnh và tham số.
        static VisualElement CustomTool()
        {
            var foldout = new Foldout { text = Loc.T("Other tool (your own command)", "Công cụ khác (tự khai lệnh)"), value = AiTools.CustomExecutable != null };
            foldout.AddToClassList("gnurt-foldout");
            foldout.Add(GnurtUI.Hint(Loc.T(
                "Any command that takes a question and prints the answer. Write {prompt} where the question goes, or tick \"via stdin\".",
                "Lệnh bất kỳ nhận câu hỏi và in câu trả lời ra. Viết {prompt} ở chỗ đặt câu hỏi, hoặc tick \"qua stdin\".")));
            var name = new TextField(Loc.T("Name", "Tên")) { value = AiTools.CustomName ?? "" };
            var exe = new TextField(Loc.T("Command", "Lệnh")) { value = AiTools.CustomExecutable ?? "", tooltip = "aider, opencode, C:/Tools/my-ai.exe…" };
            var args = new TextField(Loc.T("Arguments", "Tham số")) { value = AiTools.CustomArgs ?? "", tooltip = "run --print {prompt}" };
            var stdin = new Toggle(Loc.T("Send question via stdin", "Gửi câu hỏi qua stdin")) { value = AiTools.CustomViaStdin };
            foreach (var field in new VisualElement[] { name, exe, args, stdin })
            {
                field.AddToClassList("gnurt-field");
                foldout.Add(field);
            }
            foldout.Add(GnurtUI.Row(GnurtUI.Button(Loc.T("Save and check", "Lưu và kiểm tra"), () =>
            {
                AiTools.CustomName = name.value;
                AiTools.CustomExecutable = exe.value;
                AiTools.CustomArgs = args.value;
                AiTools.CustomViaStdin = stdin.value;
                if (!string.IsNullOrWhiteSpace(exe.value)) AiTools.SetEnabled(CustomAiProvider.Id, true);
                AiTools.Check(CustomAiProvider.Id);
            }, primary: true)));
            return foldout;
        }
    }
}
