using UnityEngine;
using UnityEngine.UIElements;

namespace Gnurt.LogicMap
{
    internal enum LogicMapIconKind
    {
        Folder,
        FolderOpen,
        Scene,
        Prefab,
        Section, // prefab là map/minigame
        Flow,
        Code,
    }

    /// <summary>
    /// Icon riêng của LogicMap, cùng kiểu với GnurtIcon của core: nét mảnh vẽ bằng Painter2D trên lưới 24×24,
    /// màu lấy từ thuộc tính color trong USS nên hover, đang chọn hay mục tắt tự đổi màu.
    /// </summary>
    internal sealed class LogicMapIcon : VisualElement
    {
        const float Grid = 24f;
        const float Stroke = 1.8f;

        readonly LogicMapIconKind _kind;

        public LogicMapIcon(LogicMapIconKind kind)
        {
            _kind = kind;
            AddToClassList("gnurt-icon"); // dùng chung cỡ và màu với icon của core
            AddToClassList("lm-icon--" + kind.ToString().ToLowerInvariant());
            pickingMode = PickingMode.Ignore;
            generateVisualContent += Draw;
            RegisterCallback<CustomStyleResolvedEvent>(_ => MarkDirtyRepaint());
        }

        void Draw(MeshGenerationContext context)
        {
            float scale = Mathf.Min(contentRect.width, contentRect.height) / Grid;
            if (scale <= 0) return;

            var p = context.painter2D;
            p.strokeColor = resolvedStyle.color;
            p.fillColor = resolvedStyle.color;
            p.lineWidth = Stroke * scale;
            p.lineCap = LineCap.Round;
            p.lineJoin = LineJoin.Round;

            Vector2 V(float x, float y) => new Vector2(x * scale, y * scale);
            void Lines(params float[] xy)
            {
                p.BeginPath();
                p.MoveTo(V(xy[0], xy[1]));
                for (int i = 2; i < xy.Length; i += 2) p.LineTo(V(xy[i], xy[i + 1]));
                p.Stroke();
            }
            void Box(float x, float y, float w, float h) => Lines(x, y, x + w, y, x + w, y + h, x, y + h, x, y);
            void Dot(float x, float y, float r)
            {
                p.BeginPath();
                p.Arc(V(x, y), r * scale, Angle.Degrees(0), Angle.Degrees(360));
                p.ClosePath();
                p.Fill();
            }

            switch (_kind)
            {
                case LogicMapIconKind.Folder:
                    Lines(3, 7, 3, 19, 21, 19, 21, 9, 11.5f, 9, 9.5f, 6, 3, 6, 3, 7);
                    break;

                case LogicMapIconKind.FolderOpen: // phần sau của thư mục, nắp mở ngả ra trước
                    Lines(3, 18, 3, 6, 9.5f, 6, 11.5f, 9, 19, 9, 19, 11.5f);
                    Lines(3, 19, 6.5f, 11.5f, 21.5f, 11.5f, 18, 19, 3, 19);
                    break;

                case LogicMapIconKind.Scene: // khung tranh phong cảnh: núi và mặt trời
                    Lines(3.5f, 4.5f, 20.5f, 4.5f, 20.5f, 19.5f, 3.5f, 19.5f, 3.5f, 4.5f);
                    Lines(3.5f, 17, 9, 11.5f, 12.5f, 15, 15.5f, 12, 20.5f, 17);
                    Dot(15.5f, 8.5f, 1.6f);
                    break;

                case LogicMapIconKind.Prefab: // khối hộp
                    Lines(12, 2.8f, 20.5f, 7.4f, 20.5f, 16.6f, 12, 21.2f, 3.5f, 16.6f, 3.5f, 7.4f, 12, 2.8f);
                    Lines(3.5f, 7.4f, 12, 12, 20.5f, 7.4f);
                    Lines(12, 12, 12, 21.2f);
                    break;

                case LogicMapIconKind.Section: // lá cờ: một màn chơi
                    Lines(6, 21, 6, 3.5f);
                    Lines(6, 4.5f, 18.5f, 4.5f, 15.5f, 8.5f, 18.5f, 12.5f, 6, 12.5f);
                    break;

                case LogicMapIconKind.Flow: // ba ô nối nhau như flow chart
                    Box(9, 3, 6, 5);
                    Box(3, 16, 6, 5);
                    Box(15, 16, 6, 5);
                    Lines(12, 8, 12, 12, 6, 12, 6, 16);
                    Lines(12, 12, 18, 12, 18, 16);
                    break;

                case LogicMapIconKind.Code: // </>
                    Lines(8, 7, 3, 12, 8, 17);
                    Lines(16, 7, 21, 12, 16, 17);
                    Lines(14, 5, 10, 19);
                    break;
            }
        }
    }
}
