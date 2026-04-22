using System.Collections.Generic;
using UnityEngine;

namespace FS1.Core.Popup
{
    public sealed class PopupManager : MonoBehaviour
    {
        private readonly Stack<PopupViewBase> openPopups = new();
        private const int BaseZOrder = 100;

        public bool HasOpenPopups => openPopups.Count > 0;

        public void RegisterPopup(PopupViewBase popup)
        {
            popup.UIDocument.sortingOrder = BaseZOrder + openPopups.Count;
            openPopups.Push(popup);
        }

        public void UnregisterPopup(PopupViewBase popup)
        {
            List<PopupViewBase> list = new List<PopupViewBase>(openPopups);
            list.Remove(popup);
            openPopups.Clear();
            for (int i = list.Count - 1; i >= 0; i--)
            {
                list[i].UIDocument.sortingOrder = BaseZOrder + i;
                openPopups.Push(list[i]);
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
