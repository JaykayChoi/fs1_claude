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
