using Cysharp.Threading.Tasks;
using UnityEngine.Localization.Settings;
using UnityEngine.UIElements;
using FS1.Core.Navigation;
using FS1.Core.UI;
using FS1.ViewModels.Main;

namespace FS1.Views.Main.Sections
{
    // Friend-visit bottom-right button (medal): a SINGLE 돌아가기 (go-home) medal, shown only while
    // visiting a friend's homestead. Hosted by HudChromeView inside the single consolidated
    // main-hud__nav-btns row; the whole group's visibility is HudChromeView's (the
    // HudChromeSet.VisitorBottomButtons flag on its container), so this section owns only the click
    // and the label. Modeled on OceanBottomButtonsSection but with no bottom-tray hide (the visitor
    // chrome set omits the build/port tray) and no unlock gate (go-home is always available while
    // visiting). Built as a MainViewSection so it shares the section lifecycle
    // (Setup / Teardown / OnLocaleChanged).
    public sealed class VisitorBottomButtonsSection : MainViewSection
    {
        private const string LocTable = "CommonUI";

        // The 돌아가기 label CMS key. It is user/CMS-managed and may not exist yet, so the label is
        // resolved through the missing-key-safe ResolveLoc helper below with a Korean fallback —
        // never the bare GetLocalizedString (which would render a "No translation found"
        // placeholder until the CMS row is authored).
        private const string LocGoHome = "Loc_Nav_GoHome";
        private const string GoHomeFallback = "돌아가기";

        private readonly IGameSceneService gameScene;

        private Button gohomeButton;
        private StrokeFillLabel gohomeLabel;

        public VisitorBottomButtonsSection(VisualElement root, MainViewModel viewModel,
            IGameSceneService gameScene)
            : base(root, viewModel)
        {
            this.gameScene = gameScene;
        }

        public override void Setup()
        {
            QueryElements();
            BindEvents();
            RefreshLabels();
        }

        public override void Teardown()
        {
            UnbindEvents();
        }

        public override void OnLocaleChanged()
        {
            RefreshLabels();
        }

        private void QueryElements()
        {
            gohomeButton = root.Q<Button>("main-hud__gohome-button");
            gohomeLabel = root.Q<StrokeFillLabel>("main-hud__gohome-label");
        }

        private void BindEvents()
        {
            if (gohomeButton != null)
            {
                gohomeButton.clicked += OnGoHomeButtonClicked;
            }
        }

        private void UnbindEvents()
        {
            if (gohomeButton != null)
            {
                gohomeButton.clicked -= OnGoHomeButtonClicked;
            }
        }

        // Leave the friend's homestead and return to the player's own. ReturnFromFriendVisitAsync is
        // the go-home action: it clears IFriendVisitState then gated-full-reloads HomesteadScene so
        // the fresh scope rebuilds from the untouched singleton Stores (own facilities, own-player
        // systems active again). Fire-and-forget: the reload is awaited internally and no immediate
        // return value is needed here.
        private void OnGoHomeButtonClicked()
        {
            gameScene.ReturnFromFriendVisitAsync().Forget();
        }

        private void RefreshLabels()
        {
            if (gohomeLabel != null)
            {
                gohomeLabel.text = ResolveLoc(LocGoHome, GoHomeFallback);
            }
        }

        // Resolve a CommonUI key, returning the fallback when the entry is unauthored (Unity returns
        // an empty / "No translation found" placeholder for a missing key). Mirrors
        // HudHeaderSection.ResolveLoc so the go-home label reads "돌아가기" even before the CMS row
        // exists (see the Loc_Nav_GoHome CMS handoff in the plan).
        private static string ResolveLoc(string key, string fallback)
        {
            string label = LocalizationSettings.StringDatabase.GetLocalizedString(LocTable, key);
            if (string.IsNullOrEmpty(label) || label.Contains("No translation"))
            {
                return fallback;
            }
            return label;
        }
    }
}
