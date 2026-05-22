using FS1.Core.Navigation;
using FS1.Models.Application;
using FS1.ViewModels.Port;
using UnityEngine;
using UnityEngine.Localization.Settings;
using UnityEngine.UIElements;
using VContainer;

namespace FS1.Views.Port
{
    // Full-screen Inn HUD opened from PortHudView's 여관 building tile.
    // Layout mirrors reference/claude_design/inn.html (3-card grid) via
    // inn-hud-view.uss. Card content (names, skills, prices) is hardcoded
    // placeholder until companion CMS data + InnService land; the bottom
    // disclaimer text comes from the CommonUI localization table so KR/EN
    // copy stays in sync with the rest of the UI.
    //
    // Navigation: HudManager pushes this on top of PortHudView via
    // InnHudService.Open(); TopBar's X button calls InnHudService.Close()
    // which GoBacks to PortHudView (TopBarView routes the click based on
    // IReadOnlyInnHudState.IsActive).
    [RequireComponent(typeof(UIDocument))]
    public sealed class InnHudView : HudViewBase
    {
        // CommonUI table key for the hire-failure disclaimer shown below the
        // card grid. The full text reads (KR): "친밀도가 낮으면 고용이
        // 실패할 수 있습니다. 고용 실패 시 재화가 소모되지 않습니다."
        private const string LocTableName = "CommonUI";
        private const string LocDisclaimerKey = "Loc_Inn_HireDisclaimer";

        private InnHudViewModel viewModel;
        private IInnHudService innHudService;

        private Label disclaimerLabel;

        [Inject]
        public void Construct(InnHudViewModel viewModel, IInnHudService innHudService)
        {
            this.viewModel = viewModel;
            this.innHudService = innHudService;
        }

        // Hide the root in Awake (before UIDocument's first frame paint) instead
        // of Start. The Resolve→Awake→OnEnable→[first paint]→Start sequence
        // would otherwise flash the UXML at default display:Flex for one frame
        // on the initial gameplay-scene load.
        protected override void Awake()
        {
            base.Awake();
            root.style.display = DisplayStyle.None;
        }

        private void Start()
        {
            disclaimerLabel = root.Q<Label>("inn-hud__disclaimer-bottom");
            RefreshDisclaimer();
        }

        protected override void OnEnterHud(object shortcut)
        {
            // No internal state to restore.
        }

        protected override object OnLeaveHud()
        {
            return null;
        }

        // ESC / system back button routes through HudManager.HandleBackButton,
        // which calls OnBackRequested before falling through to GoBack. Closing
        // through InnHudService keeps innHudState.IsActive in sync with the
        // navigation stack — without this override, GoBack would hide the View
        // but leave IsActive=true, causing TopBar title desync and breaking the
        // X-button routing path (which reads IsActive to decide whether to
        // close Inn or Port).
        public override bool OnBackRequested()
        {
            innHudService.Close();
            return true;
        }

        // HudViewBase auto-subscribes to CmsLocalization.LocaleChanged so this
        // fires whenever the active locale flips, regardless of visibility.
        protected override void OnLocaleChanged()
        {
            RefreshDisclaimer();
        }

        private void RefreshDisclaimer()
        {
            if (disclaimerLabel == null)
            {
                return;
            }
            disclaimerLabel.text = LocalizationSettings.StringDatabase
                .GetLocalizedString(LocTableName, LocDisclaimerKey);
        }
    }
}
