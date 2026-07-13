namespace FS1.Core.Popup
{
    // Read-only presence facade over PopupManager. Gameplay/service code must not inject the
    // concrete PopupManager (CLIENT_RULE), so this narrow interface exposes only whether ANY
    // popup is currently open. It covers EVERY registered PopupViewBase regardless of ViewKey
    // (PopupManager tracks all of them in its openPopups stack — unlike PopupVisibilityState,
    // which only records ViewKey-bearing popups and would miss Fleet/reward popups). The
    // MainQuest idle auto-trigger reads this to stay quiet while a popup covers the quest section.
    public interface IReadOnlyPopupPresence
    {
        bool HasOpenPopups { get; }
    }
}
