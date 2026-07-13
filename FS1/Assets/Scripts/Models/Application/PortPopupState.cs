using FS1.Core.Base;

namespace FS1.Models.Application
{
    // App State for the port-popup's OPEN PORT IDENTITY (CLIENT_RULE §13 layering). The
    // PortPopupView already reports its plain open/close through PopupViewBase.ViewKey →
    // PopupVisibilityState (read via UiViewVisibilityState.IsOpen(EUiView.PortPopup)), which is
    // enough for "a port popup is open". But the MQ5 guided-sail tutorial needs to know WHICH
    // port's popup is open so it highlights the 이동 button only when the open popup is the
    // TARGET port (a wrong-port popup must not mis-highlight). That extra fact — the port No —
    // lives here.
    //
    // Mirrors the slim single-value-state convention: read-only interface + writable interface +
    // sealed class in one file. The PortPopupView is the single writer (it knows its CmsPortRow
    // in OpenPopup; it sets the No on open and clears to 0 on close, both through IPortPopupState).
    // A step reads it READ-ONLY (IReadOnlyPortPopupState) — never the View. Boot-time pure App
    // State, independent of the lazy popup instantiation.
    //
    // Deliberately NOT folded into PopupVisibilityState (which is keyed by EUiView with no
    // payload): port identity is a port-specific scalar, not a generic visibility bool. Keeping
    // it separate leaves the visibility seam payload-free and matches how ProductionPopup's
    // identity is derived from a domain source rather than the popup-visibility set.
    public interface IReadOnlyPortPopupState
    {
        // The No of the port whose popup is currently open, or 0 when no port popup is open.
        IReadOnlyReactiveProperty<int> PortNo { get; }
    }

    public interface IPortPopupState : IReadOnlyPortPopupState
    {
        void SetOpenPort(int portNo);
        void Clear();
    }

    public sealed class PortPopupState : IPortPopupState
    {
        private readonly ReactiveProperty<int> portNo = new ReactiveProperty<int>(0);

        public IReadOnlyReactiveProperty<int> PortNo => portNo;

        public void SetOpenPort(int value)
        {
            portNo.Value = value;
        }

        public void Clear()
        {
            portNo.Value = 0;
        }
    }
}
