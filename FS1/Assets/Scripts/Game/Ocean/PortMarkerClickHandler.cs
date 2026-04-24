using System;
using FS1.Game.Ocean.Data;
using UnityEngine;
using UnityEngine.EventSystems;

namespace FS1.Game.Ocean
{
    /// <summary>
    /// Attached to each instantiated port marker. Forwards UGUI left-click events
    /// to a bound callback along with the marker's PortEntry, so OceanSceneManager
    /// can route movement to the clicked port specifically.
    /// </summary>
    public sealed class PortMarkerClickHandler : MonoBehaviour, IPointerClickHandler
    {
        private PortEntry entry;
        private Action<PortEntry> onClick;

        public void Bind(PortEntry e, Action<PortEntry> callback)
        {
            entry = e;
            onClick = callback;
        }

        public void OnPointerClick(PointerEventData eventData)
        {
            if (eventData.button != PointerEventData.InputButton.Left) return;
            onClick?.Invoke(entry);
        }
    }
}
