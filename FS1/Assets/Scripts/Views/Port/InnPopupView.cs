using System.Collections.Generic;
using Cysharp.Threading.Tasks;
using FS1.Core.Assets;
using FS1.Core.Popup;
using FS1.Models.Application;
using FS1.ViewModels.Port;
using UnityEngine;
using UnityEngine.Localization.Settings;
using UnityEngine.UIElements;
using VContainer;

namespace FS1.Views.Port
{
    // 여관 (Inn) hire popup, opened over the Port HUD from PortHudView's 여관
    // building tile via the parameterless PopupFactory<InnPopupView>. Replaces the
    // old full-screen Inn HUD (InnHudView) with a PopupViewBase popup: the visual
    // is the centered gold-bordered 3-card panel from
    // reference/claude_design/fs1-inn-2/Inn Popup.dc.html (inn-popup-view.uss).
    //
    // No TopBar overlay is pushed — the Port HUD beneath keeps its Gold/Gem/Storage
    // pills visible behind the popup, so the popup carries only its own corner ✕.
    // Backdrop click + ✕ close it (PopupViewBase wiring + the close button below);
    // ESC closes it through PopupManager.HandleBackButton (priority over the HUD).
    //
    // Card content (names, skills, intimacy, prices) is hardcoded placeholder until
    // a real hire/gift economy lands — the design's gift/hire JS is demo-only, so
    // those buttons stay inert here (no click handlers). The bottom disclaimer text
    // comes from the CommonUI localization table so KR/EN copy stays in sync.
    //
    // On each open, three random crew portraits are loaded from the Addressables
    // pool and assigned to the card portrait slots (placeholder art until the
    // companion system provides real per-character portraits).
    //
    // ViewKey => EUiView.Inn reports open/close to PopupVisibilityState, so
    // UiViewVisibilityState.IsOpen(EUiView.Inn) is the quest-tracking visibility
    // seam for "여관 입장" (the actual EnterInn quest COMPLETION is out of scope —
    // see the Inn UI backlog entry).
    [RequireComponent(typeof(UIDocument))]
    public sealed class InnPopupView : PopupViewBase
    {
        private const string LocTableName = "CommonUI";
        private const string LocDisclaimerKey = "Loc_Inn_HireDisclaimer";

        // Addressable address for the game's gold currency icon — the same entry
        // the TopBar gold pill loads ("Item_Gold"). Assigned to every price-icon
        // slot, replacing the design's placeholder "◎" glyph.
        private const string GoldIconAddress = "Item_Gold";

        // Addressable addresses for the crew portrait textures under
        // Content/Homestead/Art/Characters/Crew/Portrait/. Each address matches the
        // PNG filename (without extension) as set by the Addressables group entry.
        // Ported verbatim from the old InnHudView.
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

        // Kept for View -> ViewModel layering consistency (CLIENT_RULE §3); the VM is
        // an empty placeholder today. Injected so a future hire/gift flow has the
        // layer in place without re-wiring.
        private InnPopupViewModel viewModel;
        private IAssetLoader assetLoader;

        private Button closeButton;
        private Label disclaimerLabel;
        private VisualElement[] portraitFigures;
        private List<VisualElement> priceIcons;
        private bool elementsQueried;

        // Quest-tracking visibility key. UiViewVisibilityState maps non-HUD keys
        // straight to PopupVisibilityState, so no facade change is needed — opening
        // this popup makes IsOpen(EUiView.Inn) true while it is shown.
        protected override EUiView? ViewKey => EUiView.Inn;

        [Inject]
        public void Construct(InnPopupViewModel viewModel, IAssetLoader assetLoader)
        {
            this.viewModel = viewModel;
            this.assetLoader = assetLoader;
        }

        protected override void OnPopupOpened()
        {
            // Query the cached popup's elements once (the prefab instance is reused
            // across opens). Wire the close button to RequestClose here so it stays
            // bound for the popup's lifetime.
            if (!elementsQueried)
            {
                closeButton = root.Q<Button>("inn-popup__close");
                disclaimerLabel = root.Q<Label>("inn-popup__disclaimer");
                portraitFigures = new[]
                {
                    root.Q<VisualElement>("inn-popup__portrait-figure--elena"),
                    root.Q<VisualElement>("inn-popup__portrait-figure--leo"),
                    root.Q<VisualElement>("inn-popup__portrait-figure--isa"),
                };
                // All six price-icon slots (gift + hire on each of the 3 cards). The
                // gold icon is static, so it is loaded once here, not per open.
                priceIcons = root.Query<VisualElement>(className: "inn-popup__price-ico").ToList();
                if (closeButton != null)
                {
                    closeButton.clicked += RequestClose;
                }
                AssignGoldIconsAsync().Forget();
                elementsQueried = true;
            }

            // Fresh random portraits + disclaimer text on every open (mirrors the old
            // Inn HUD's OnEnterHud behavior).
            RefreshDisclaimer();
            AssignRandomPortraitsAsync().Forget();
        }

        // Fires only while the popup is open (PopupViewBase contract). Re-resolve the
        // disclaimer so a KR<->EN swap mid-open stays in sync.
        protected override void OnLocaleChanged()
        {
            RefreshDisclaimer();
        }

        // Pick 3 unique portraits from the pool via a Fisher–Yates partial shuffle,
        // then load each as a cached Addressable and assign to the portrait-figure
        // background. Tries Texture2D first; falls back to Sprite.texture because the
        // import type is Sprite (same fallback pattern as BottomTraySection). Ported
        // verbatim from the old InnHudView.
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

        // Load the gold currency icon once and assign it to every price-icon slot.
        // Tries Texture2D first, then falls back to Sprite.texture (item icons import
        // as Sprite), mirroring AssignRandomPortraitsAsync's loader.
        private async UniTaskVoid AssignGoldIconsAsync()
        {
            if (priceIcons == null || priceIcons.Count == 0)
            {
                return;
            }

            Texture2D tex = await assetLoader.TryLoadCachedAsync<Texture2D>(GoldIconAddress);
            if (tex == null)
            {
                Sprite sprite = await assetLoader.TryLoadCachedAsync<Sprite>(GoldIconAddress);
                if (sprite != null)
                {
                    tex = sprite.texture;
                }
            }

            if (tex == null)
            {
                return;
            }

            foreach (VisualElement ico in priceIcons)
            {
                if (ico != null)
                {
                    ico.style.backgroundImage = new StyleBackground(tex);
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
