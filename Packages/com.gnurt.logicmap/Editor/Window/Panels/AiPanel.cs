using System;
using System.Linq;
using Gnurt.Editor;
using UnityEditor;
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
    /// Vùng Trợ lý AI bên phải các trang chart. Bản 0.1.0 cho biết công cụ nào sẽ trả lời (và công cụ dự phòng),
    /// cài giúp nếu chưa có; hỏi đáp thật làm ở bản sau, nên ô nhập luôn bị khoá.
    /// </summary>
    internal sealed class AiPanel : AiView
    {
        const int SuggestedInstalls = 3;
        readonly GnurtWindow _window;

        public AiPanel(GnurtWindow window) => _window = window;

        protected override void Rebuild()
        {
            Clear();
            var card = GnurtUI.Card(Loc.T("AI assistant", "Trợ lý AI"));
            Add(card);
            card.Add(GnurtUI.Inline(StatusBadge()));

            var chain = AiTools.Chain();
            if (AiInstaller.IsRunning)
            {
                card.Add(GnurtUI.Hint(Loc.T("Installing with the vendor's official installer. This can take a few minutes…",
                    "Đang cài bằng lệnh cài chính thức của nhà cung cấp, có thể mất vài phút…")));
            }
            else if (chain.Count > 0)
            {
                card.Add(GnurtUI.Hint(Loc.T($"Answers come from {AiTools.Provider(chain[0]).Name}.", $"Câu trả lời do {AiTools.Provider(chain[0]).Name} đưa ra.")));
                if (chain.Count > 1)
                    card.Add(GnurtUI.Hint(Loc.T("If it fails (not signed in, out of quota, timeout…), LogicMap falls back to: ", "Nếu lỗi (chưa đăng nhập, hết lượt, quá giờ…), LogicMap tự chuyển sang: ") +
                        string.Join(" → ", chain.Skip(1).Select(id => AiTools.Provider(id).Name))));
                card.Add(GnurtUI.Hint(Loc.T("Asking questions here comes in LogicMap 0.2.0.", "Hỏi đáp ngay trong window có ở LogicMap 0.2.0.")));
            }
            else if (AiTools.IsChecking)
            {
                card.Add(GnurtUI.Hint(Loc.T("Looking for AI tools on this machine…", "Đang tìm công cụ AI trên máy…")));
            }
            else
            {
                card.Add(GnurtUI.Hint(Loc.T(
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
                if (installs.childCount > 0) card.Add(installs);
            }
            AddInstallerLog(card, 6);

            var input = new TextField { multiline = true };
            input.AddToClassList("lm-chat__input");
            input.SetEnabled(false);
            card.Add(input);

            var send = GnurtUI.Button(Loc.T("Send", "Gửi"), null, primary: true);
            send.SetEnabled(false);
            var check = GnurtUI.Button(Loc.T("Check again", "Kiểm tra lại"), AiTools.CheckAll);
            check.SetEnabled(!AiTools.IsChecking && !AiInstaller.IsRunning);
            var settings = GnurtUI.Button(Loc.T("AI settings", "Cài đặt AI"), () => _window.SelectPage(SettingsPage.PageId));
            card.Add(GnurtUI.Row(send, check, settings));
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
