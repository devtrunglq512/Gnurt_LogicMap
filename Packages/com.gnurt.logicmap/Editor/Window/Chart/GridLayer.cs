using UnityEngine;
using UnityEngine.UIElements;

namespace Gnurt.LogicMap
{
    /// <summary>
    /// Lưới chấm trên nền chart. Ghi thẳng các ô vuông nhỏ vào mesh (không qua Painter2D) nên vẽ lại mỗi khung
    /// hình khi kéo/zoom vẫn rất nhẹ; chỉ lớp này vẽ lại, các ô và đường nối thì không.
    /// </summary>
    internal sealed class GridLayer : VisualElement
    {
        const int MaxDots = 16000; // 4 đỉnh mỗi chấm, dưới giới hạn 65535 đỉnh của một mesh

        Vector2 _offset;
        float _spacing = 24f;
        float _dot = 1.2f;

        public GridLayer()
        {
            pickingMode = PickingMode.Ignore;
            AddToClassList("lm-chart__grid");
            generateVisualContent += Draw;
        }

        /// <summary>Đặt lại lưới theo vị trí và độ phóng của chart.</summary>
        public void Set(Vector2 pan, float zoom)
        {
            float spacing = 24f * zoom;
            while (spacing < 14f) spacing *= 2; // thu nhỏ nhiều thì thưa chấm ra cho đỡ rối
            var offset = new Vector2(Mod(pan.x, spacing), Mod(pan.y, spacing));
            float dot = Mathf.Clamp(1.2f * zoom, 0.6f, 1.4f);
            if (offset == _offset && Mathf.Approximately(spacing, _spacing) && Mathf.Approximately(dot, _dot)) return;
            _offset = offset;
            _spacing = spacing;
            _dot = dot;
            MarkDirtyRepaint();
        }

        static float Mod(float value, float m) => ((value % m) + m) % m;

        void Draw(MeshGenerationContext context)
        {
            var rect = contentRect;
            if (rect.width <= 0 || rect.height <= 0) return;

            float spacing = _spacing;
            int columns = Mathf.CeilToInt((rect.width - _offset.x) / spacing) + 1;
            int rows = Mathf.CeilToInt((rect.height - _offset.y) / spacing) + 1;
            while (columns * rows > MaxDots)
            {
                spacing *= 2;
                columns = Mathf.CeilToInt((rect.width - _offset.x) / spacing) + 1;
                rows = Mathf.CeilToInt((rect.height - _offset.y) / spacing) + 1;
            }
            int count = columns * rows;
            if (count <= 0) return;

            var mesh = context.Allocate(count * 4, count * 6);
            Color32 color = ChartColors.Grid;
            float d = _dot;
            for (int c = 0; c < columns; c++)
            {
                float x = _offset.x + c * spacing;
                for (int r = 0; r < rows; r++)
                {
                    float y = _offset.y + r * spacing;
                    mesh.SetNextVertex(new Vertex { position = new Vector3(x - d, y - d, Vertex.nearZ), tint = color });
                    mesh.SetNextVertex(new Vertex { position = new Vector3(x + d, y - d, Vertex.nearZ), tint = color });
                    mesh.SetNextVertex(new Vertex { position = new Vector3(x + d, y + d, Vertex.nearZ), tint = color });
                    mesh.SetNextVertex(new Vertex { position = new Vector3(x - d, y + d, Vertex.nearZ), tint = color });
                }
            }
            for (int i = 0; i < count; i++)
            {
                ushort v = (ushort)(i * 4);
                mesh.SetNextIndex(v);
                mesh.SetNextIndex((ushort)(v + 1));
                mesh.SetNextIndex((ushort)(v + 2));
                mesh.SetNextIndex(v);
                mesh.SetNextIndex((ushort)(v + 2));
                mesh.SetNextIndex((ushort)(v + 3));
            }
        }
    }
}
