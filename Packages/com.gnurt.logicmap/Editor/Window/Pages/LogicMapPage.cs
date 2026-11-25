using Gnurt.Editor;
using UnityEditor;
using UnityEngine;

namespace Gnurt.LogicMap
{
    /// <summary>Trang của LogicMap: báo window khi được mở để sidebar dạng cây tô đúng mục.</summary>
    internal abstract class LogicMapPage : GnurtPage
    {
        // Phần header, footer, tên trang và khoảng đệm chiếm chỗ; nội dung chính lấy phần chiều cao còn lại.
        const float ReservedHeight = 230f;
        const float MinContentHeight = 340f;

        public override void OnShow() => (Window as LogicMapWindow)?.OnPageShown(Id);

        /// <summary>Chiều cao vùng nội dung nhìn thấy dưới tên trang: chart cao đúng bằng này, cột bên phải không vượt quá.</summary>
        internal static float ContentHeight(EditorWindow window) =>
            window == null ? MinContentHeight : Mathf.Max(MinContentHeight, window.position.height - ReservedHeight);
    }
}
