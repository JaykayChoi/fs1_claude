using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace FS1.Core.Popup
{
    public sealed class PopupManager : MonoBehaviour
    {
        private const int BaseZOrder = 100;

        private readonly Stack<PopupViewBase> openPopups = new();

        public bool HasOpenPopups => openPopups.Count > 0;

        public void RegisterPopup(PopupViewBase popup)
        {
            if (popup == null)
            {
                return;
            }
            if (openPopups.Contains(popup))
            {
                return;
            }
            popup.UIDocument.sortingOrder = BaseZOrder + openPopups.Count;
            openPopups.Push(popup);
        }

        public void UnregisterPopup(PopupViewBase popup)
        {
            if (popup == null)
            {
                return;
            }

            // Stack enumeration is top→bottom. Reverse for bottom→top, drop the
            // popup, then re-push so the highest stack position keeps the largest
            // sortingOrder (top of stack == frontmost popup).
            List<PopupViewBase> ordered = openPopups
                .Reverse()
                .Where(p => p != null && p != popup)
                .ToList();

            openPopups.Clear();

            for (int i = 0; i < ordered.Count; i++)
            {
                ordered[i].UIDocument.sortingOrder = BaseZOrder + i;
                openPopups.Push(ordered[i]);
            }
        }

        public bool HandleBackButton()
        {
            if (openPopups.Count == 0)
            {
                return false;
            }

            openPopups.Peek().RequestClose();
            return true;
        }

        // 현재 호출처 없음(미사용 API). 가시성 추적 관점에서는 이미 안전하다: 각 popup.ForceClose()
        // 가 PopupViewBase 에서 ViewKey 가 있는 팝업의 PopupVisibilityState 를 false 로 보고하므로,
        // UiViewVisibilityState(퀘스트 자동완료 게이팅)와 desync 되지 않는다. 새 가시성 sink 를
        // 추가할 때도 이 ForceClose 경로가 보고하도록 유지할 것. (HUD 측 HudManager.ForceCloseAll 은
        // 아직 *HudState 를 안 내리는 미해결 항목 — 그쪽 주석 참조.)
        public void ForceCloseAll()
        {
            List<PopupViewBase> list = new List<PopupViewBase>(openPopups);
            openPopups.Clear();
            foreach (PopupViewBase popup in list)
            {
                popup.ForceClose();
            }
        }
    }
}
