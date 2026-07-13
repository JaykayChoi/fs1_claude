using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Cysharp.Threading.Tasks;
using UnityEngine;
using UnityEngine.Localization;
using UnityEngine.Localization.Settings;
using UnityEngine.UIElements;
using FS1.Cms;
using FS1.Core.Assets;
using FS1.Core.Toast;
using FS1.Core.UI;
using FS1.Core.Utility;
using FS1.Game.World;
using FS1.Game.World.Homestead;
using FS1.Models;
using FS1.Models.Application;
using FS1.ViewModels.Main;

namespace FS1.Views.Main.Sections
{
    public sealed class BottomTraySection : MainViewSection
    {
        public struct Shortcut
        {
            public bool IsBottomTrayOpen;
            public BottomTrayMode Mode;
            public int SelectedCategoryIndex;
        }

        // Full pre-edit tray snapshot for the facility-edit hide/restore. Unlike the scene-swap
        // Shortcut (open/mode/category only, intentionally drops scroll/tier), this also carries the
        // scroll offset and expand tier so the tray reopens EXACTLY as the player left it when
        // facility edit mode ends. Kept SEPARATE from Shortcut so scene-swap behavior is untouched.
        private struct EditTraySnapshot
        {
            public bool IsOpen;
            public BottomTrayMode Mode;
            public int SelectedCategoryIndex;
            public Vector2 ScrollOffset;
            public int ExpandTier;
        }

        private struct CatalogItem
        {
            public string Name;
            public int CostAmount;
            public int Quantity;
            public Texture2D FacilityTexture;
            public Texture2D PriceIconTexture;
            // Build mode only: true when the combined homestead pool (warehouse + docked 선창) can't
            // cover this facility's cost. Drives the red cost text. Always false for storage cards.
            public bool CostInsufficient;
        }

        // Build-mode item shelf grows through this many card rows before cycling back to 1.
        private const int MaxExpandTier = 3;

        private readonly IInteractionState interaction;
        private readonly IAssetLoader assetLoader;
        private readonly LocalizedString storageLabel;
        private readonly ICmsProvider cms;
        private readonly IPortNavigationService portNavigationService;
        // Read-only tutorial guide state, watched only to pin the item scroll while a BLOCKING
        // guided-build stage highlights a card that lives inside it (see scrollLocked).
        private readonly IReadOnlyTutorialGuideState tutorialGuideState;

        private readonly Dictionary<string, Texture2D> facilityTextureCache =
            new Dictionary<string, Texture2D>();
        private readonly Dictionary<string, Texture2D> itemTextureCache =
            new Dictionary<string, Texture2D>();
        private CancellationTokenSource teardownCts;

        private VisualElement bottomTrayPanel;
        private Button bottomTrayBackButton;
        private VisualElement bottomTrayCatList;
        private VisualElement bottomTrayList;
        private ScrollView bottomTrayItemScroll;
        private Button bottomTrayExpandButton;
        // Visible card rows in the Build shelf: 1, 2, or 3. The expand chevron cycles 1→2→3→1.
        private int expandTier = 1;
        private int selectedCategoryIndex;
        private List<EConstructCategory> bottomTrayCategories;
        private string currentStorageDisplay = "Storage";
        private bool wasBottomTrayOpen;
        private BottomTrayMode? lastPopulatedMode;

        // Pending facility-edit snapshot: captured + the tray hidden on BeginEditHide (placed-facility
        // edit only), restored on EndEditRestore. hasEditSnapshot guards a duplicate IsEditing edge.
        private EditTraySnapshot editSnapshot;
        private bool hasEditSnapshot;

        // True while a BLOCKING guided-build tutorial stage highlights a card inside the item
        // ScrollView (FacilityCard = MQ1 밭 build, PortCard = MQ5 port select). The item scroll's
        // drag-scroll (ScrollViewDragScroll) reads this via a predicate and freezes while set, so
        // the player cannot drag the one highlighted card out of the overlay's mask hole and lose
        // the only tappable target. Off for the non-blocking MainQuestGuide hint (that flow lets
        // the player browse freely). Driven by OnTutorialStageChanged.
        private bool scrollLocked;

        public BottomTraySection(VisualElement root, MainViewModel viewModel,
            IInteractionState interaction, IAssetLoader assetLoader, LocalizedString storageLabel,
            ICmsProvider cmsProvider, IPortNavigationService portNavigationService,
            IReadOnlyTutorialGuideState tutorialGuideState)
            : base(root, viewModel)
        {
            this.interaction = interaction;
            this.assetLoader = assetLoader;
            this.storageLabel = storageLabel;
            this.cms = cmsProvider;
            this.portNavigationService = portNavigationService;
            this.tutorialGuideState = tutorialGuideState;
        }

        public override void Setup()
        {
            QueryElements();
            BindEvents();

            if (storageLabel != null)
            {
                storageLabel.StringChanged += OnStorageLabelChanged;
                storageLabel.RefreshString();
            }
            else
            {
                Debug.LogWarning("[BottomTrayView] storageLabel LocalizedString not assigned in Inspector.");
            }

            teardownCts = new CancellationTokenSource();
            PreloadAndPopulateAsync(teardownCts.Token).Forget();
            if (bottomTrayItemScroll != null)
            {
                // 두 축 모두 드래그 스크롤을 켠다: 1단은 가로, 2·3단은 세로로 모드가 바뀌고
                // (ApplyExpandTier), 비활성 축은 MaxScroll=0 이라 그 축 드래그는 무효가 된다.
                // scrollLocked 프레디케이트로 두 축 모두 튜토리얼 중 스크롤을 고정한다.
                ScrollViewDragScroll.Enable(
                    bottomTrayItemScroll, ScrollAxis.Horizontal, () => scrollLocked);
                ScrollViewDragScroll.Enable(
                    bottomTrayItemScroll, ScrollAxis.Vertical, () => scrollLocked);
                RegisterBottomTrayInteractionTracking(bottomTrayItemScroll);
                // Wheel is NATIVE to ScrollView (the drag helper only owns the drag path), so lock
                // it here too: a TrickleDown WheelEvent runs before ScrollView's own bubble-phase
                // wheel handler, so StopPropagation while locked prevents the native scroll. Without
                // this the highlighted tutorial card could still be wheeled out of the mask hole.
                bottomTrayItemScroll.RegisterCallback<WheelEvent>(e =>
                {
                    if (scrollLocked)
                    {
                        e.StopPropagation();
                    }
                }, TrickleDown.TrickleDown);
            }

            // Pin the item scroll while a blocking guided-build stage highlights a card inside it.
            if (tutorialGuideState != null)
            {
                tutorialGuideState.Stage.ValueChanged += OnTutorialStageChanged;
                OnTutorialStageChanged(tutorialGuideState.Stage.Value);
            }

            OnBottomTrayOpenChanged(viewModel.IsBottomTrayOpen.Value);
        }

        public override void Teardown()
        {
            UnbindEvents();
            if (tutorialGuideState != null)
            {
                tutorialGuideState.Stage.ValueChanged -= OnTutorialStageChanged;
            }
            if (storageLabel != null)
            {
                storageLabel.StringChanged -= OnStorageLabelChanged;
            }
            if (teardownCts != null)
            {
                teardownCts.Cancel();
                teardownCts.Dispose();
                teardownCts = null;
            }
        }

        private async UniTaskVoid PreloadAndPopulateAsync(CancellationToken ct)
        {
            var facilityAddresses = new HashSet<string>();
            var itemAddresses = new HashSet<string>();
            foreach (CmsFacilityRow facility in cms.GetAllFacilityRows())
            {
                if (!string.IsNullOrEmpty(facility.Sprite))
                {
                    facilityAddresses.Add(facility.Sprite);
                }

                // Facility UI icon from the linked CMS Item.Image (e.g. "Icon_Facility_Cropland").
                if (facility.ItemNoRow != null && !string.IsNullOrEmpty(facility.ItemNoRow.Image))
                {
                    itemAddresses.Add(facility.ItemNoRow.Image);
                }

                if (facility.MaterialItemNosRows != null && facility.MaterialItemNosRows.Count > 0
                    && !string.IsNullOrEmpty(facility.MaterialItemNosRows[0].Image))
                {
                    itemAddresses.Add(facility.MaterialItemNosRows[0].Image);
                }
            }

            var tasks = new List<UniTask>();
            foreach (string addr in facilityAddresses)
            {
                tasks.Add(LoadFacilityTextureAsync(addr, ct));
            }
            foreach (string addr in itemAddresses)
            {
                tasks.Add(LoadItemTextureAsync(addr, ct));
            }

            try
            {
                await UniTask.WhenAll(tasks);
            }
            catch (OperationCanceledException)
            {
                return;
            }

            PopulateBottomTray();
        }

        private async UniTask LoadFacilityTextureAsync(string address, CancellationToken ct)
        {
            // 애니메이션 facility 는 base 주소가 controller 라 첫 프레임(_1) 으로 폴백한다.
            // 정적 facility 는 Sprite-type PNG 이므로 Texture2D 로드가 실패해 Sprite 폴백을 사용한다.
            Texture2D tex = await TryLoadTexture(address, ct);
            if (tex == null)
                tex = await TryLoadTexture(address + "_1", ct);
            if (tex == null)
            {
                Sprite sprite = await assetLoader.TryLoadCachedAsync<Sprite>(address, ct);
                if (sprite != null)
                    tex = sprite.texture;
            }
            facilityTextureCache[address] = tex;
        }

        private async UniTask LoadItemTextureAsync(string address, CancellationToken ct)
        {
            itemTextureCache[address] = await TryLoadTexture(address, ct);
        }

        private UniTask<Texture2D> TryLoadTexture(string address, CancellationToken ct)
        {
            return assetLoader.TryLoadCachedAsync<Texture2D>(address, ct);
        }

        public override void OnLocaleChanged()
        {
            if (bottomTrayCatList == null)
            {
                return;
            }
            PopulateBottomTray();
        }

        public Shortcut GetShortcut()
        {
            return new Shortcut
            {
                IsBottomTrayOpen = viewModel.IsBottomTrayOpen.Value,
                Mode = viewModel.Mode.Value,
                SelectedCategoryIndex = selectedCategoryIndex,
            };
        }

        public void RestoreShortcut(object shortcut)
        {
            if (shortcut is Shortcut s)
            {
                viewModel.RestoreBottomTrayOpen(s.IsBottomTrayOpen, s.Mode, s.SelectedCategoryIndex);
                selectedCategoryIndex = s.SelectedCategoryIndex;
                OnBottomTrayOpenChanged(s.IsBottomTrayOpen);
            }
        }

        public bool OnBackRequested()
        {
            if (viewModel.IsBottomTrayOpen.Value)
            {
                viewModel.OnBottomTrayBackClicked();
                return true;
            }
            return false;
        }

        // Facility-edit hide: called by HomesteadHud on the IsEditing false→true edge for EVERY
        // facility edit — long-pressing a placed facility OR placing a bought/from-storage one (incl.
        // MQ1 guided build). Snapshots the current tray and hides it. The snapshot is read BEFORE the
        // hide so it captures the true pre-edit state; if the tray was already closed there is nothing
        // to hide but we still record the snapshot so EndEditRestore is a clean no-op. MQ1 stays safe:
        // the tray reopens on Exit (EndEditRestore), so the guide's post-placement CloseTray stage —
        // which needs the tray open — still fires; the EditConfirm stage highlights the action-bar OK
        // (facility-edit-actionbar__ok), not a tray element, so hiding during the drag is invisible to it.
        public void BeginEditHide()
        {
            if (hasEditSnapshot || viewModel == null)
            {
                return;
            }

            editSnapshot = new EditTraySnapshot
            {
                IsOpen = viewModel.IsBottomTrayOpen.Value,
                Mode = viewModel.Mode.Value,
                SelectedCategoryIndex = selectedCategoryIndex,
                ScrollOffset = bottomTrayItemScroll != null
                    ? bottomTrayItemScroll.scrollOffset
                    : Vector2.zero,
                ExpandTier = expandTier,
            };
            hasEditSnapshot = true;

            if (editSnapshot.IsOpen)
            {
                viewModel.HideBottomTrayPreservingState();
            }
        }

        // Facility-edit restore: called by HomesteadHud on the IsEditing true→false edge. Restores the
        // tray to the pre-edit snapshot — reopen at the same mode/category/tier/scroll if it was open,
        // or leave it closed if it was closed. No-op when no snapshot is pending (inventory placement
        // or a non-placed edit). ORDER IS LOAD-BEARING: reopening fires OnBottomTrayOpenChanged, which
        // repopulates and ApplyDefaultSelection-s a DEFAULT category, and ApplyExpandTier/ResetItemScroll
        // both zero the scroll. So re-apply category, THEN tier, THEN scroll — scroll LAST, after the
        // whole reopen cascade, or it gets wiped.
        public void EndEditRestore()
        {
            if (!hasEditSnapshot)
            {
                return;
            }
            hasEditSnapshot = false;

            if (!editSnapshot.IsOpen)
            {
                return;
            }

            viewModel.RestoreBottomTrayOpen(
                true, editSnapshot.Mode, editSnapshot.SelectedCategoryIndex);

            // Scroll + expand tier are Build-shelf concepts (PortList has neither). Edit mode is
            // Homestead/Build only, but guard anyway so a stray PortList snapshot can't mis-call.
            if (editSnapshot.Mode == BottomTrayMode.Build)
            {
                SelectCategory(editSnapshot.SelectedCategoryIndex);
                expandTier = editSnapshot.ExpandTier;
                ApplyExpandTier();
            }

            if (bottomTrayItemScroll != null)
            {
                bottomTrayItemScroll.scrollOffset = editSnapshot.ScrollOffset;
            }
        }

        private void QueryElements()
        {
            bottomTrayPanel = root.Q<VisualElement>("main-hud__bottom-tray");
            bottomTrayBackButton = root.Q<Button>("main-hud__bottom-tray-back");
            bottomTrayCatList = root.Q<VisualElement>("main-hud__bottom-tray-cat-list");
            bottomTrayList = root.Q<VisualElement>("main-hud__bottom-tray-list");
            bottomTrayItemScroll = root.Q<ScrollView>("main-hud__bottom-tray-item-scroll");
            bottomTrayExpandButton = root.Q<Button>("main-hud__bottom-tray-expand");
        }

        private void BindEvents()
        {
            if (bottomTrayBackButton != null) bottomTrayBackButton.clicked += viewModel.OnBottomTrayBackClicked;
            if (bottomTrayExpandButton != null) bottomTrayExpandButton.clicked += OnExpandButtonClicked;
            viewModel.IsBottomTrayOpen.ValueChanged += OnBottomTrayOpenChanged;
            viewModel.StorageVersion.ValueChanged += OnStorageVersionChanged;
            viewModel.Mode.ValueChanged += OnModeChanged;
        }

        private void UnbindEvents()
        {
            if (bottomTrayBackButton != null) bottomTrayBackButton.clicked -= viewModel.OnBottomTrayBackClicked;
            if (bottomTrayExpandButton != null) bottomTrayExpandButton.clicked -= OnExpandButtonClicked;
            viewModel.IsBottomTrayOpen.ValueChanged -= OnBottomTrayOpenChanged;
            viewModel.StorageVersion.ValueChanged -= OnStorageVersionChanged;
            viewModel.Mode.ValueChanged -= OnModeChanged;
        }

        private void PopulateBottomTray()
        {
            if (bottomTrayCatList == null || bottomTrayList == null)
            {
                return;
            }

            switch (viewModel.Mode.Value)
            {
                case BottomTrayMode.Build:
                    PopulateBuildMode();
                    break;
                case BottomTrayMode.PortList:
                    PopulatePortListMode();
                    break;
            }
            lastPopulatedMode = viewModel.Mode.Value;

            // The multi-row expand control is Build-mode only (PortList has no shelf to grow).
            // Every (re)populate — fresh open, mode switch, locale rebuild — returns it to 1 row.
            bool isBuildMode = viewModel.Mode.Value == BottomTrayMode.Build;
            if (bottomTrayExpandButton != null)
            {
                bottomTrayExpandButton.EnableInClassList("hidden", !isBuildMode);
            }
            ResetExpandTier();
        }

        private void OnExpandButtonClicked()
        {
            expandTier = expandTier >= MaxExpandTier ? 1 : expandTier + 1;
            ApplyExpandTier();
        }

        // Applies the current tier's modifier classes to the tray (height), the card list
        // (single row vs column-wrap grid), and the chevron (rotate at the max tier). Tier 1
        // is the bare base rule, so only tiers 2-3 carry modifiers.
        private void ApplyExpandTier()
        {
            if (bottomTrayPanel != null)
            {
                bottomTrayPanel.EnableInClassList("main-hud__bottom-tray--tier-2", expandTier == 2);
                bottomTrayPanel.EnableInClassList("main-hud__bottom-tray--tier-3", expandTier == 3);
            }
            if (bottomTrayList != null)
            {
                bottomTrayList.EnableInClassList("main-hud__bottom-tray-list--tier-2", expandTier == 2);
                bottomTrayList.EnableInClassList("main-hud__bottom-tray-list--tier-3", expandTier == 3);
            }
            if (bottomTrayExpandButton != null)
            {
                bottomTrayExpandButton.EnableInClassList(
                    "main-hud__bottom-tray-expand--collapse", expandTier >= MaxExpandTier);
            }
            if (bottomTrayItemScroll != null)
            {
                // 1단은 단일 행을 좌우로, 2·3단은 row-wrap 그리드를 상하로 스크롤한다.
                // (좌우/상하 드래그는 Setup에서 두 축 모두 Enable해 두었고, 비활성 축은
                //  콘텐츠가 뷰포트에 맞아 MaxScroll=0 이 되어 자동으로 무효가 된다.)
                bottomTrayItemScroll.mode = expandTier == 1
                    ? ScrollViewMode.Horizontal
                    : ScrollViewMode.Vertical;
                // 축이 바뀌면 이전 축의 오프셋이 남아 내용이 잘려 보일 수 있어 리셋한다.
                bottomTrayItemScroll.scrollOffset = Vector2.zero;
            }
        }

        private void ResetExpandTier()
        {
            expandTier = 1;
            ApplyExpandTier();
        }

        private void PopulateBuildMode()
        {
            int previousIndex = selectedCategoryIndex;

            bottomTrayCatList.Clear();
            bottomTrayCategories = new List<EConstructCategory>();

            // Storage tab (always leftmost, sentinel index 0).
            Button storageTab = CreateCategoryTab(currentStorageDisplay, false);
            // Stable element name so external UI (the tutorial overlay's panel-wide Q) can
            // target tabs without index math; categories use the enum int below.
            storageTab.name = "bottom-tray-tab-storage";
            storageTab.clicked += () => SelectCategory(0);
            bottomTrayCatList.Add(storageTab);

            // EConstructCategory tabs at indices 1..N.
            int catalogIndex = 1;
            foreach (EConstructCategory cat in Enum.GetValues(typeof(EConstructCategory)))
            {
                if (cat == EConstructCategory.None || cat == EConstructCategory.Max)
                {
                    continue;
                }

                string displayName = CmsEx.GetLocalizedEnumText(nameof(EConstructCategory), (int)cat);
                if (string.IsNullOrEmpty(displayName))
                {
                    displayName = cat.ToString();
                }

                int captured = catalogIndex;
                Button tab = CreateCategoryTab(displayName, false);
                // e.g. "bottom-tray-tab-2" = PrimarySite(기초자원) — the MQ1 guide's stage ②.
                tab.name = "bottom-tray-tab-" + (int)cat;
                tab.clicked += () => SelectCategory(captured);
                bottomTrayCatList.Add(tab);
                bottomTrayCategories.Add(cat);
                catalogIndex++;
            }

            // Preserve current selection across rebuild (locale change must NOT reset selection).
            int restored = Mathf.Clamp(previousIndex, 0, bottomTrayCatList.childCount - 1);
            selectedCategoryIndex = -1;
            SelectCategory(restored);
        }

        private void PopulatePortListMode()
        {
            bottomTrayCatList.Clear();
            bottomTrayCategories = null;

            var regions = cms.GetAllRegionRows()
                .Where(r => !r.IsInvalid())
                .OrderBy(r => r.No)
                .ToList();

            int idx = 0;
            foreach (CmsRegionRow region in regions)
            {
                int captured = idx;
                CmsRegionRow capturedRegion = region;
                Button tab = CreateCategoryTab(region.Name, false);
                tab.clicked += () => SelectPortListCategory(captured, capturedRegion);
                bottomTrayCatList.Add(tab);
                idx++;
            }

            selectedCategoryIndex = -1;
            if (regions.Count > 0)
            {
                SelectPortListCategory(0, regions[0]);
            }
            else
            {
                bottomTrayList.Clear();
            }
        }

        private void SelectPortListCategory(int index, CmsRegionRow region)
        {
            if (index == selectedCategoryIndex && index >= 0)
            {
                ResetItemScroll();
                return;
            }

            if (selectedCategoryIndex >= 0 && selectedCategoryIndex < bottomTrayCatList.childCount)
            {
                bottomTrayCatList.ElementAt(selectedCategoryIndex).RemoveFromClassList("bottom-tray-tab--selected");
            }

            selectedCategoryIndex = index;

            if (selectedCategoryIndex >= 0 && selectedCategoryIndex < bottomTrayCatList.childCount)
            {
                bottomTrayCatList.ElementAt(selectedCategoryIndex).AddToClassList("bottom-tray-tab--selected");
            }

            RebuildPortItems(region);
            ResetItemScroll();
        }

        private void RebuildPortItems(CmsRegionRow region)
        {
            bottomTrayList.Clear();
            if (region == null || region.PortNoRows == null)
            {
                return;
            }

            foreach (CmsPortRow port in region.PortNoRows)
            {
                if (port == null || port.IsInvalid())
                {
                    continue;
                }

                CmsPortRow capturedPort = port;
                VisualElement card = CreatePortCard(port);
                card.RegisterCallback<ClickEvent>(_ => OnPortCardClicked(capturedPort));
                bottomTrayList.Add(card);
            }
        }

        private void OnPortCardClicked(CmsPortRow port)
        {
            viewModel.OnBottomTrayBackClicked();
            portNavigationService.RequestNavigateToPort(port);
        }

        private void OnModeChanged(BottomTrayMode mode)
        {
            if (!viewModel.IsBottomTrayOpen.Value) return;
            if (lastPopulatedMode == mode) return;
            PopulateBottomTray();
        }

        private static VisualElement CreatePortCard(CmsPortRow port)
        {
            bool locked = port.No != 0 && port.No % 7 == 0;

            var card = new VisualElement();
            card.AddToClassList("bottom-tray-port-card");
            // Stable per-port element name so the MQ5 guide overlay's panel-wide Q can target the
            // target port's card (mirrors FacilityCardName for the build cards). The overlay maps
            // PortCard → "bottom-tray-port-card-" + TargetPortNo.
            card.name = PortCardName(port.No);
            if (locked) card.AddToClassList("bottom-tray-port-card--locked");

            var meta = new VisualElement();
            meta.AddToClassList("bottom-tray-port-card__meta");

            var nameLabel = new Label(port.Name);
            nameLabel.AddToClassList("bottom-tray-port-card__name");
            meta.Add(nameLabel);

            // TODO: replace placeholder specs and lock reason with real CMS data + LocalizedString
            // when port stats land. Currently deterministic from port.No so reloads stay stable.
            // Layout: row 2 = travel time alone, row 3 = combat-power + rank requirements.
            var specsTop = new VisualElement();
            specsTop.AddToClassList("bottom-tray-port-card__specs");
            // Placeholder duration (still deterministic from port.No) rendered through the
            // shared clock icon + {h}h{m}m{s}s formatter so it matches the production popup.
            specsTop.Add(BuildSpec(DurationHms.ClockIcon, DurationHms.Format((port.No % 24) * 3600)));
            meta.Add(specsTop);

            var specsBottom = new VisualElement();
            specsBottom.AddToClassList("bottom-tray-port-card__specs");
            specsBottom.AddToClassList("bottom-tray-port-card__specs--requirements");
            string cpValue = locked ? "999999" : (port.No % 100).ToString();
            specsBottom.Add(BuildSpec("⚔", cpValue, alert: locked));
            specsBottom.Add(BuildSpec("★", ((char)('A' + (port.No % 5))).ToString() + "급", alert: locked));
            meta.Add(specsBottom);

            card.Add(meta);

            if (locked)
            {
                var overlay = new VisualElement();
                overlay.AddToClassList("bottom-tray-port-card__lock-overlay");
                var icon = new Label("🔒");
                icon.AddToClassList("bottom-tray-port-card__lock-icon");
                overlay.Add(icon);
                card.Add(overlay);
            }

            return card;
        }

        private static VisualElement BuildSpec(string icon, string value, bool alert = false)
        {
            var spec = new VisualElement();
            spec.AddToClassList("bottom-tray-port-card__spec");
            var iconLabel = new Label(icon);
            iconLabel.AddToClassList("bottom-tray-port-card__spec-icon");
            var valueLabel = new Label(value);
            valueLabel.AddToClassList("bottom-tray-port-card__spec-value");
            if (alert)
            {
                // Icon (⚔/★) glyphs are emoji presentation in Noto and don't tint
                // with USS `color`. Only the value text is alert-colored.
                valueLabel.AddToClassList("bottom-tray-port-card__spec-value--alert");
            }
            spec.Add(iconLabel);
            spec.Add(valueLabel);
            return spec;
        }

        private void UpdateStorageTabLabelOnly()
        {
            if (bottomTrayCatList == null || bottomTrayCatList.childCount == 0)
            {
                return;
            }
            VisualElement storageTab = bottomTrayCatList.ElementAt(0);
            Label label = storageTab.Q<Label>(className: "bottom-tray-tab__label");
            if (label != null)
            {
                label.text = currentStorageDisplay;
            }
        }

        private void OnStorageLabelChanged(string value)
        {
            currentStorageDisplay = value;
            UpdateStorageTabLabelOnly();
        }

        private void ApplyDefaultSelection()
        {
            bool hasInventory = viewModel != null
                && viewModel.Facilities.Any(f => f.State == EFacilityState.Inventory);
            int target = hasInventory ? 0 : 1;
            if (bottomTrayCatList == null || bottomTrayCatList.childCount <= target)
            {
                target = 0;
            }

            if (target == selectedCategoryIndex)
            {
                RebuildItems(selectedCategoryIndex);
                ResetItemScroll();
                return;
            }

            SelectCategory(target);
        }

        private void SelectCategory(int index)
        {
            if (index == selectedCategoryIndex)
            {
                ResetItemScroll();
                return;
            }

            if (selectedCategoryIndex >= 0 && selectedCategoryIndex < bottomTrayCatList.childCount)
            {
                VisualElement prevTab = bottomTrayCatList.ElementAt(selectedCategoryIndex);
                prevTab.RemoveFromClassList("bottom-tray-tab--selected");
            }

            selectedCategoryIndex = index;

            if (selectedCategoryIndex >= 0 && selectedCategoryIndex < bottomTrayCatList.childCount)
            {
                VisualElement nextTab = bottomTrayCatList.ElementAt(selectedCategoryIndex);
                nextTab.AddToClassList("bottom-tray-tab--selected");
            }

            // Mirror the committed selection into BottomTrayState (View→VM→Service chain) so
            // the MQ1 guide can await it reactively. Funnels through here on user clicks,
            // PopulateBuildMode's restore, and shortcut restore alike; the ReactiveProperty
            // dedupes repeats. Index 0 = storage sentinel and the PortList path (where
            // bottomTrayCategories is null) both report None.
            viewModel.NotifyBuildCategorySelected(
                selectedCategoryIndex <= 0 || bottomTrayCategories == null
                    || selectedCategoryIndex - 1 >= bottomTrayCategories.Count
                    ? EConstructCategory.None
                    : bottomTrayCategories[selectedCategoryIndex - 1]);

            RebuildItems(selectedCategoryIndex);
            ResetItemScroll();
        }

        private void ResetItemScroll()
        {
            if (bottomTrayItemScroll != null)
            {
                bottomTrayItemScroll.scrollOffset = Vector2.zero;
            }
        }

        private void RebuildItems(int categoryIndex)
        {
            bottomTrayList.Clear();

            if (categoryIndex == 0)
            {
                RebuildStorageItems();
                return;
            }

            int catIdx = categoryIndex - 1;
            if (bottomTrayCategories == null || catIdx < 0 || catIdx >= bottomTrayCategories.Count)
            {
                return;
            }

            EConstructCategory cat = bottomTrayCategories[catIdx];
            if (!CmsEx.FacilitiesByCategory.TryGetValue(cat, out List<CmsFacilityRow> facilities))
            {
                return;
            }

            foreach (CmsFacilityRow facility in facilities)
            {
                VisualElement card = CreateItemCard(MakeCatalogItem(facility), false);
                // e.g. FacilityCardName(101) = "bottom-tray-card-101" = the 밭 — MQ1 guide stage ③.
                card.name = FacilityCardName(facility.No);
                CmsFacilityRow capturedFacility = facility;
                card.RegisterCallback<ClickEvent>(_ => OnFacilityCardClicked(capturedFacility));
                bottomTrayList.Add(card);
            }
        }

        private void RebuildStorageItems()
        {
            var grouped = viewModel.Facilities
                .Where(f => f.State == EFacilityState.Inventory)
                .GroupBy(f => f.No);

            foreach (var group in grouped)
            {
                if (!CmsEx.FacilityByNo.TryGetValue((int)group.Key.Value, out CmsFacilityRow row))
                {
                    continue;
                }
                CatalogItem item = MakeCatalogItem(row);
                item.Quantity = group.Count();
                VisualElement card = CreateItemCard(item, true);
                card.name = FacilityCardName(row.No);
                FacilityId firstId = group.First().Id;
                card.RegisterCallback<ClickEvent>(_ =>
                    FacilityClickHandler.NotifyInventoryPlacementRequested(firstId));
                bottomTrayList.Add(card);
            }
        }

        private CatalogItem MakeCatalogItem(CmsFacilityRow facility)
        {
            string name = facility.ItemNoRow?.Name ?? string.Empty;

            // TEMP: MaterialItemAmounts 배열의 첫 번째 원소를 가격으로 사용. 추후 다수 재료 지원 예정.
            bool hasMaterial = facility.MaterialItemNosRows != null && facility.MaterialItemNosRows.Count > 0;
            int costAmount = hasMaterial ? facility.MaterialItemAmounts[0] : 0;

            // Prefer the dedicated UI icon (CMS Item.Image) over the world sprite.
            Texture2D facilityTexture = null;
            string itemIcon = facility.ItemNoRow?.Image;
            if (!string.IsNullOrEmpty(itemIcon))
            {
                itemTextureCache.TryGetValue(itemIcon, out facilityTexture);
            }
            if (facilityTexture == null && !string.IsNullOrEmpty(facility.Sprite))
            {
                facilityTextureCache.TryGetValue(facility.Sprite, out facilityTexture);
            }

            Texture2D priceIconTexture = null;
            if (hasMaterial && !string.IsNullOrEmpty(facility.MaterialItemNosRows[0].Image))
            {
                itemTextureCache.TryGetValue(facility.MaterialItemNosRows[0].Image, out priceIconTexture);
            }

            return new CatalogItem
            {
                Name = name,
                CostAmount = costAmount,
                FacilityTexture = facilityTexture,
                PriceIconTexture = priceIconTexture,
                // Affordability against the combined warehouse + docked-선창 pool (display cue only).
                CostInsufficient = viewModel != null && viewModel.IsAnyBuildMaterialShort(facility),
            };
        }

        private static Button CreateCategoryTab(string displayName, bool selected)
        {
            var tab = new Button();
            tab.AddToClassList("bottom-tray-tab");
            if (selected)
            {
                tab.AddToClassList("bottom-tray-tab--selected");
            }

            var label = new Label(displayName);
            label.AddToClassList("bottom-tray-tab__label");

            tab.Add(label);
            return tab;
        }

        // Single source for the tutorial-overlay card name so the build-catalog and storage
        // cards (different tabs, same facility) always produce the identical lookup string.
        private static string FacilityCardName(object facilityNo) => "bottom-tray-card-" + facilityNo;

        // PortList-mode analogue of FacilityCardName: the MQ5 guide overlay targets the target
        // port's card by this name (overlay maps PortCard → "bottom-tray-port-card-" + TargetPortNo).
        private static string PortCardName(object portNo) => "bottom-tray-port-card-" + portNo;

        private static VisualElement CreateItemCard(CatalogItem item, bool isStorage)
        {
            var card = new VisualElement();
            card.AddToClassList("bottom-tray-card");

            var iconWrap = new VisualElement();
            iconWrap.AddToClassList("bottom-tray-card__icon-wrap");
            if (item.FacilityTexture != null)
            {
                iconWrap.style.backgroundImage = new StyleBackground(Background.FromTexture2D(item.FacilityTexture));
            }

            var info = new VisualElement();
            info.AddToClassList("bottom-tray-card__info");

            var name = new Label(item.Name);
            name.AddToClassList("bottom-tray-card__name");

            var costRow = new VisualElement();
            costRow.AddToClassList("bottom-tray-card__cost-row");

            var coinBadge = new VisualElement();
            coinBadge.AddToClassList("bottom-tray-card__coin-badge");

            var costLabel = new Label();
            costLabel.AddToClassList("bottom-tray-card__cost-label");

            if (isStorage)
            {
                coinBadge.style.display = DisplayStyle.None;
                costLabel.text = $"×{item.Quantity}";
            }
            else
            {
                if (item.PriceIconTexture != null)
                {
                    coinBadge.style.backgroundImage = new StyleBackground(Background.FromTexture2D(item.PriceIconTexture));
                }
                costLabel.text = item.CostAmount.ToString();
                // Red cost text when the combined warehouse + docked-선창 pool can't afford the build.
                // Display-only cue (the buy is gated separately by HasEnoughMaterials); storage cards
                // show a count, not a cost, so they never get this.
                if (item.CostInsufficient)
                {
                    costLabel.AddToClassList("bottom-tray-card__cost-label--insufficient");
                }
            }

            costRow.Add(coinBadge);
            costRow.Add(costLabel);
            info.Add(name);
            info.Add(costRow);

            card.Add(iconWrap);
            card.Add(info);
            return card;
        }

        // BottomTray-specific input lock: while the user is interacting with
        // the horizontal scroll, suppress gameplay shortcuts that would otherwise
        // fire from the same pointer (camera pan, facility click, etc.).
        private void RegisterBottomTrayInteractionTracking(ScrollView scrollView)
        {
            scrollView.RegisterCallback<PointerDownEvent>(e =>
            {
                if (e.pointerType == UnityEngine.UIElements.PointerType.touch) return;
                interaction?.SetPointerDownOnBottomTray(true);
            }, TrickleDown.TrickleDown);

            scrollView.RegisterCallback<PointerUpEvent>(_ =>
                interaction?.SetPointerDownOnBottomTray(false));
            scrollView.RegisterCallback<PointerCancelEvent>(_ =>
                interaction?.SetPointerDownOnBottomTray(false));
        }

        // Freeze the item scroll only for the two BLOCKING guided-build stages whose highlighted
        // target is a card INSIDE this ScrollView — FacilityCard (MQ1 밭, Build mode) and PortCard
        // (MQ5 port, PortList mode). Every other stage (and the non-blocking MainQuestGuide hint,
        // which never writes this state) leaves scrolling free. The overlay's one-shot
        // GuideOverlayRenderer.ScrollIntoView brings the card into view on stage entry; this lock
        // then keeps it there so a stray drag inside the mask hole can't push the sole tappable
        // target off-screen.
        private void OnTutorialStageChanged(TutorialGuideStage stage)
        {
            scrollLocked = stage == TutorialGuideStage.FacilityCard
                || stage == TutorialGuideStage.PortCard;
        }

        private void OnStorageVersionChanged(int _)
        {
            if (selectedCategoryIndex == 0
                && bottomTrayList != null
                && viewModel.IsBottomTrayOpen.Value)
            {
                RebuildItems(0);
            }
        }

        private void OnBottomTrayOpenChanged(bool isOpen)
        {
            if (bottomTrayPanel != null)
            {
                bottomTrayPanel.EnableInClassList("hidden", !isOpen);
            }

            // Repopulate + default-select on transition false→true so the
            // panel reflects the current Mode (Build vs PortList) each open.
            // Service order is SetMode → SetOpen, so Mode.ValueChanged fires
            // while the tray is still closed and OnModeChanged short-circuits.
            // Populating here is the catch-all that runs after both events.
            if (isOpen && !wasBottomTrayOpen)
            {
                PopulateBottomTray();
                if (viewModel.Mode.Value == BottomTrayMode.Build)
                {
                    ApplyDefaultSelection();
                }
            }
            wasBottomTrayOpen = isOpen;
        }

        private void OnFacilityCardClicked(CmsFacilityRow facility)
        {
            // Max-count pre-check FIRST: a facility already owned at its CMS max cannot be built
            // regardless of materials, so show the dedicated message instead of a resource shortfall.
            // Gates whether edit mode opens at all; the authority re-validates at OK/Keep confirm.
            if (viewModel.IsFacilityAtMaxCount(facility))
            {
                string maxMessage = LocalizationSettings.StringDatabase.GetLocalizedString("CommonUI", "Loc_FacilityMaxCount");
                ToastMsg.Show(maxMessage);
                return;
            }

            // Material pre-check — cargo-aware: counts the docked 선창 (cargo) the go server/localbackend
            // authority itself draws from, so a cargo-covered build is NOT wrongly blocked here.
            if (viewModel.IsAnyBuildMaterialShort(facility))
            {
                string message = LocalizationSettings.StringDatabase.GetLocalizedString("CommonUI", "Loc_NotEnoughItem");
                ToastMsg.Show(message);
                return;
            }

            // Deferred-purchase flow: a buy-category click no longer buys immediately. It opens
            // facility edit mode for the chosen FacilityNo WITHOUT a purchase — facility/buy fires
            // only on the edit-mode confirm (OK → BuyPlaceAsync state=Placed; Keep → BuyKeepAsync
            // state=Inventory; Close → no API). FacilityEditController spawns a local WYSIWYG preview
            // keyed by a sentinel id and reconciles on the awaited buy response. The 보관-tab
            // placement path is UNCHANGED — it still routes a real, already-bought FacilityId through
            // NotifyInventoryPlacementRequested → facility/move.
            FacilityClickHandler.NotifyPendingPurchaseRequested(facility.No);
        }
    }
}
