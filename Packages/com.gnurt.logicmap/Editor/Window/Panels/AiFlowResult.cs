using System;
using System.IO;
using System.Linq;
using Gnurt.Editor;
using UnityEngine;
using UnityEngine.UIElements;

namespace Gnurt.LogicMap
{
    /// <summary>
    /// Kết quả "AI đọc flow" của một scene/prefab, rộng hết trang ngay dưới chart: tóm tắt, các bước đánh số,
    /// rẽ nhánh..., cuối là các file AI nhắc tới (bấm để mở đúng dòng). Ẩn khi chưa đọc lần nào.
    /// </summary>
    internal sealed class AiFlowResult : VisualElement
    {
        const string CodeColor = "#4FC1B4"; // màu script, giống ô script trên chart

        readonly GnurtWindow _window;
        readonly string _path;
        readonly string _name;
        bool _wasBusy;
        string _timeBefore; // giờ của kết quả cũ lúc bắt đầu đọc

        public AiFlowResult(GnurtWindow window, string path, string name)
        {
            _window = window;
            _path = path;
            _name = name;
            AddToClassList("lm-ai-read");
            RegisterCallback<AttachToPanelEvent>(_ =>
            {
                AiFlowReader.Changed += Rebuild;
                Rebuild();
            });
            RegisterCallback<DetachFromPanelEvent>(_ => AiFlowReader.Changed -= Rebuild);
        }

        /// <summary>"Đọc lúc 14:32 30/11/2026 bằng Claude Code, mất 48s · Codex lỗi nên chuyển".</summary>
        public static string Meta(AiFlowReader.Reading reading)
        {
            var time = reading.Time;
            string when = time == DateTime.MinValue ? "?" : time.ToString("HH:mm dd/MM/yyyy");
            int seconds = Mathf.RoundToInt(reading.seconds);
            string text = Loc.T($"Read at {when} by {reading.provider} in {seconds}s", $"Đọc lúc {when} bằng {reading.provider}, mất {seconds}s");
            if (!string.IsNullOrEmpty(reading.fallback))
                text += Loc.T($" · {reading.fallback} failed first", $" · {reading.fallback} lỗi nên chuyển");
            return text;
        }

        /// <summary>Cuộn trang tới kết quả.</summary>
        public void Reveal() => GetFirstAncestorOfType<ScrollView>()?.ScrollTo(this);

        void Rebuild()
        {
            Clear();
            bool busy = AiFlowReader.BusyPath == _path;
            var reading = AiFlowReader.Get(_path);
            // Vừa đọc xong và có kết quả mới (đọc lại mà lỗi thì vẫn là kết quả cũ: không cuộn).
            bool justFinished = _wasBusy && !busy && reading != null && reading.time != _timeBefore;
            if (busy && !_wasBusy) _timeBefore = reading?.time;
            _wasBusy = busy;
            style.display = reading != null || busy ? DisplayStyle.Flex : DisplayStyle.None;
            if (reading == null && !busy) return;

            var card = GnurtUI.Card(Loc.T($"AI read: {_name}", $"AI đọc flow: {_name}"), reading != null ? Meta(reading) : null);
            Add(card);
            if (busy)
                card.Add(GnurtUI.Note(reading == null
                    ? Loc.T("The AI is reading; the result will show here. This can take a few minutes.", "AI đang đọc, kết quả sẽ hiện ở đây. Có thể mất vài phút.")
                    : Loc.T("Reading again; below is the previous result.", "Đang đọc lại; dưới đây là kết quả lần trước."), BadgeKind.Accent));
            if (reading == null) return;

            if (AiFlowReader.IsStale(reading, ProjectScanner.Analysis?.Find(_path)))
                card.Add(GnurtUI.Note(Loc.T("Some files of this section changed after this reading. Press Read again to update it.",
                    "Có file của mục này đã sửa sau lần đọc. Bấm Đọc lại để cập nhật."), BadgeKind.Warning));

            var body = GnurtUI.Element("lm-ai-read__body");
            foreach (var block in AiText.Parse(reading.text)) body.Add(Block(block));
            card.Add(body);

            var files = AiText.References(reading.text).Where(f => File.Exists(f.Path)).ToList();
            if (files.Count > 0)
            {
                card.Add(GnurtUI.Text(Loc.T("Files mentioned", "File được nhắc tới"), "lm-ai-read__h"));
                var chips = GnurtUI.Element("lm-chips");
                foreach (var file in files) chips.Add(FileChip(file));
                card.Add(chips);
            }
            card.Add(GnurtUI.Hint(Loc.T("The AI can be wrong. Click a file to check the code.", "AI có thể nhầm: bấm vào file để xem lại code.")));

            if (justFinished) schedule.Execute(Reveal); // vừa đọc xong: cho người dùng thấy ngay
        }

        static VisualElement Block(AiBlock block)
        {
            string rich = AiText.ToRichText(block.Text, CodeColor);
            switch (block.Kind)
            {
                case AiBlockKind.Heading:
                    return Selectable(GnurtUI.Text(rich, "lm-ai-read__h"));
                case AiBlockKind.Step:
                    return GnurtUI.Element("lm-ai-read__item", GnurtUI.Text(block.Number.ToString(), "lm-ai-read__num"), Selectable(GnurtUI.Text(rich, "lm-ai-read__p")));
                case AiBlockKind.Bullet:
                    return GnurtUI.Element("lm-ai-read__item", GnurtUI.Text("•", "lm-ai-read__dot"), Selectable(GnurtUI.Text(rich, "lm-ai-read__p")));
                case AiBlockKind.Code:
                    var code = GnurtUI.Text(block.Text, "lm-code");
                    code.enableRichText = false;
                    return Selectable(code);
                default:
                    return Selectable(GnurtUI.Text(rich, "lm-ai-read__p"));
            }
        }

        static Label Selectable(Label label)
        {
            label.selection.isSelectable = true; // bôi đen để copy
            return label;
        }

        // Nút một file AI nhắc tới: script mở đúng dòng; scene/prefab mở trang của nó trong LogicMap.
        VisualElement FileChip(FileRef file)
        {
            var kind = file.Path.EndsWith(".unity") ? LogicMapIconKind.Scene : file.Path.EndsWith(".prefab") ? LogicMapIconKind.Prefab : LogicMapIconKind.Code;
            var chip = GnurtUI.Element("lm-chip", new LogicMapIcon(kind), GnurtUI.Text(file.Label, "lm-chip__label"));
            chip.tooltip = file.Path + (file.Line > 0 ? ":" + file.Line : "");
            chip.RegisterCallback<ClickEvent>(_ =>
            {
                var analysis = ProjectScanner.Analysis;
                if (kind == LogicMapIconKind.Code || analysis == null) DetailsPanel.Open(file.Path, file.Line);
                else LogicMapUI.ShowAsset(file.Path, analysis, _window);
            });
            return chip;
        }
    }
}
