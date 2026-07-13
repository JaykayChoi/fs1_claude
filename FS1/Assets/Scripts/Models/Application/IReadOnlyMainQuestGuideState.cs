using FS1.Cms;
using FS1.Core.Base;

namespace FS1.Models.Application
{
    // Read-only face of MainQuestGuideState (CLIENT_RULE §3 Application State read/write
    // interface rule). Consumed by the overlay's guide-mode branch (TutorialGuideOverlayView)
    // and any other reader that only observes the guide, never mutates it.
    public interface IReadOnlyMainQuestGuideState
    {
        IReadOnlyReactiveProperty<MainQuestGuideStage> Stage { get; }

        // The CMS facility No the FacilityCard stage highlights (PlaceFacility's
        // ConditionValue1). A CMS No, NOT a UI element name: the overlay maps it to the
        // dynamic bottom-tray-card-{No} element name, keeping this App State UI-agnostic.
        // 0 when idle.
        IReadOnlyReactiveProperty<int> TargetFacilityNo { get; }

        // Which BottomTray category tab the CategoryTab stage highlights. None has two
        // meanings depending on context (mirrors TutorialGuideState.TargetBuildCategory):
        //   • Guide not running (Stage == None): no tab targeted.
        //   • Reconnect path (Stage == CategoryTab, already-bought target): the Storage
        //     sentinel tab (보관), which the overlay maps to "bottom-tray-tab-storage".
        IReadOnlyReactiveProperty<EConstructCategory> TargetBuildCategory { get; }

        // The CMS production No the ProduceButton stage highlights (the Production GuideType's
        // ConditionValue1 — the recipe the player must start). A CMS No, NOT a UI element name:
        // the overlay maps it to the dynamic produce-btn-{No} element name. 0 when idle / not a
        // Production guide.
        IReadOnlyReactiveProperty<int> TargetProductionNo { get; }

        // True while an Ocean/Port→Homestead cross-scene resume is armed: the player
        // tapped the HomesteadButton stage and the guide must continue the PlaceFacility
        // chain at ConstructButton once Homestead's scene-ready seam fires
        // (HomesteadQuestEntryPoint → NotifyHomesteadReady). Survives the scene-away
        // teardown that clears Stage/targets — only Dismiss() (user off-target tap) or a
        // genuinely invalid quest may clear this flag.
        IReadOnlyReactiveProperty<bool> IsResumePending { get; }
    }
}
