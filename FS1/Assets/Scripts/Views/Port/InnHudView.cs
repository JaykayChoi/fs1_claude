using Cysharp.Threading.Tasks;
using FS1.Core.Assets;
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
    // On each entry, three random crew portraits are loaded from the
    // Art_Characters Addressable group and assigned to the portrait-figure
    // elements. This is temporary placeholder art until the companion
    // system provides real per-character portraits.
    //
    // Navigation: HudManager pushes this on top of PortHudView via
    // InnHudService.Open(); TopBar's X button calls InnHudService.Close()
    // which GoBacks to PortHudView (TopBarView routes the click based on
    // IReadOnlyInnHudState.IsActive).
    [RequireComponent(typeof(UIDocument))]
    public sealed class InnHudView : HudViewBase
    {
        private const string LocTableName = "CommonUI";
        private const string LocDisclaimerKey = "Loc_Inn_HireDisclaimer";

        // Addressable addresses for the crew portrait textures under
        // Content/Homestead/Art/Characters/Crew/Portrait/. Each address
        // matches the PNG filename (without extension) as set by the
        // Addressables group entry.
        private static readonly string[] PortraitAddresses =
        {
            "ahmad_ibn_ibrahim_al_ghazi",
            "antonie_van_leeuwenhoek",
            "artemisia_gentileschi",
            "cuauhtemoc",
            "leonardo_da_vinci",
            "malintzin",
            "maria_sibylla_merian",
            "sofonisba_anguissola",
            "woman1",
            "xicohtencatl",
        };

        private InnHudViewModel viewModel;
        private IInnHudService innHudService;
        private IAssetLoader assetLoader;

        private Label disclaimerLabel;
        private VisualElement[] portraitFigures;

        [Inject]
        public void Construct(
            InnHudViewModel viewModel,
            IInnHudService innHudService,
            IAssetLoader assetLoader)
        {
            this.viewModel = viewModel;
            this.innHudService = innHudService;
            this.assetLoader = assetLoader;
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

            portraitFigures = new[]
            {
                root.Q<VisualElement>("inn-hud__portrait-figure--elena"),
                root.Q<VisualElement>("inn-hud__portrait-figure--leo"),
                root.Q<VisualElement>("inn-hud__portrait-figure--isa"),
            };

            RefreshDisclaimer();
        }

        protected override void OnEnterHud(object shortcut)
        {
            AssignRandomPortraitsAsync().Forget();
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

        // Pick 3 unique portraits from the pool via Fisher–Yates partial
        // shuffle, then load each as a cached Addressable and assign to the
        // portrait-figure background. Tries Texture2D first; falls back to
        // Sprite.texture because the import type is Sprite (same fallback
        // pattern as BottomTraySection).
        private async UniTaskVoid AssignRandomPortraitsAsync()
        {
            var indices = new int[PortraitAddresses.Length];
            for (int i = 0; i < indices.Length; i++)
            {
                indices[i] = i;
            }

            for (int i = indices.Length - 1; i > indices.Length - 1 - portraitFigures.Length; i--)
            {
                int j = Random.Range(0, i + 1);
                (indices[i], indices[j]) = (indices[j], indices[i]);
            }

            for (int c = 0; c < portraitFigures.Length; c++)
            {
                string address = PortraitAddresses[indices[indices.Length - 1 - c]];
                Texture2D tex = await assetLoader.TryLoadCachedAsync<Texture2D>(address);
                if (tex == null)
                {
                    Sprite sprite = await assetLoader.TryLoadCachedAsync<Sprite>(address);
                    if (sprite != null)
                    {
                        tex = sprite.texture;
                    }
                }

                if (tex != null && portraitFigures[c] != null)
                {
                    portraitFigures[c].style.backgroundImage = new StyleBackground(tex);
                }
            }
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
