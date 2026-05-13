using System;
using FS1.Cms;
using UnityEngine;
using UnityEngine.EventSystems;

namespace FS1.Game.Ocean
{
    /// <summary>
    /// Attached to each instantiated port marker. Forwards UGUI left-click events
    /// to a bound callback along with the marker's CmsPortRow, so OceanSceneManager
    /// can route movement to the clicked port specifically.
    /// </summary>
    public sealed class PortMarkerClickHandler : MonoBehaviour, IPointerClickHandler
    {
        private CmsPortRow entry;
        private Action<CmsPortRow> onClick;

        public void Bind(CmsPortRow e, Action<CmsPortRow> callback)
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
