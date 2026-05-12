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
using FS1.Game.World;
using FS1.Game.World.Homestead;
using FS1.Models;
using FS1.Models.Application;
using FS1.ViewModels.Main;

namespace FS1.Views.Main.Sections
{
    public sealed class BuildCatalogSection : MainViewSection
    {
        public struct Shortcut
        {
            public bool IsBuildCatalogOpen;
            public int SelectedCategoryIndex;
        }

        private struct CatalogItem
        {
            public string Name;
            public int CostAmount;
            public int Quantity;
            // TEMP: Facility CMS의 Sprite 필드를 아이콘으로 임시 사용. 추후 전용 UI 아이콘으로 교체 예정.
            public Texture2D FacilityTexture;
            public Texture2D PriceIconTexture;
        }

        private readonly IInteractionState interaction;
        private readonly IAssetLoader assetLoader;
        private readonly LocalizedString storageLabel;

        private readonly Dictionary<string, Texture2D> facilityTextureCache =
            new Dictionary<string, Texture2D>();
        private readonly Dictionary<string, Texture2D> itemTextureCache =
            new Dictionary<string, Texture2D>();
        private CancellationTokenSource teardownCts;

        private VisualElement buildCatalogPanel;
        private Button buildCatalogBackButton;
        private VisualElement buildCatalogCatList;
        private VisualElement buildCatalogList;
        private ScrollView buildCatalogItemScroll;
        private int selectedCategoryIndex;
        private List<EConstructCategory> buildCatalogCategories;
        private string currentStorageDisplay = "Storage";
        private bool wasBuildCatalogOpen;
        private bool isBuying;

        public BuildCatalogSection(VisualElement root, MainViewModel viewModel,
            IInteractionState interaction, IAssetLoader assetLoader, LocalizedString storageLabel)
            : base(root, viewModel)
        {
            this.interaction = interaction;
            this.assetLoader = assetLoader;
            this.storageLabel = storageLabel;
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
                Debug.LogWarning("[MainView] storageLabel LocalizedString not assigned in Inspector.");
            }

            teardownCts = new CancellationTokenSource();
            PreloadAndPopulateAsync(teardownCts.Token).Forget();
            if (buildCatalogItemScroll != null)
            {
                SetupDragScroll(buildCatalogItemScroll);
            }

            OnBuildCatalogOpenChanged(viewModel.IsBuildCatalogOpen.Value);
        }

        public override void Teardown()
        {
            UnbindEvents();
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
            foreach (CmsFacilityRow facility in CmsManager.GetAllFacilityRows())
            {
                if (!string.IsNullOrEmpty(facility.Sprite))
                {
                    facilityAddresses.Add(facility.Sprite);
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

            PopulateBuildCatalog();
        }

        private async UniTask LoadFacilityTextureAsync(string address, CancellationToken ct)
        {
            // 정적 스프라이트 → 정확한 주소에서 Texture2D 가 잡힌다.
            // 애니메이션 facility 는 base 주소가 controller 라 첫 프레임(_1) 으로 폴백한다.
            Texture2D tex = await TryLoadTexture(address, ct);
            if (tex == null)
            {
                tex = await TryLoadTexture(address + "_1", ct);
            }
            facilityTextureCache[address] = tex;
        }

        private async UniTask LoadItemTextureAsync(string address, CancellationToken ct)
        {
            itemTextureCache[address] = await TryLoadTexture(address, ct);
        }

        private async UniTask<Texture2D> TryLoadTexture(string address, CancellationToken ct)
        {
            try
            {
                return await assetLoader.LoadCachedAsync<Texture2D>(address, ct);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception)
            {
                return null;
            }
        }

        public override void OnLocaleChanged()
        {
            if (buildCatalogCatList == null)
            {
                return;
            }
            PopulateBuildCatalog();
        }

        public Shortcut GetShortcut()
        {
            return new Shortcut
            {
                IsBuildCatalogOpen = viewModel.IsBuildCatalogOpen.Value,
                SelectedCategoryIndex = selectedCategoryIndex,
            };
        }

        public void RestoreShortcut(object shortcut)
        {
            if (shortcut is Shortcut s)
            {
                viewModel.RestoreBuildCatalogOpen(s.IsBuildCatalogOpen);
                selectedCategoryIndex = s.SelectedCategoryIndex;
                OnBuildCatalogOpenChanged(s.IsBuildCatalogOpen);
            }
        }

        public bool OnBackRequested()
        {
            if (viewModel.IsBuildCatalogOpen.Value)
            {
                viewModel.OnBuildCatalogBackClicked();
                return true;
            }
            return false;
        }

        private void QueryElements()
        {
            buildCatalogPanel = root.Q<VisualElement>("main-hud__build-catalog");
            buildCatalogBackButton = root.Q<Button>("main-hud__build-catalog-back");
            buildCatalogCatList = root.Q<VisualElement>("main-hud__build-catalog-cat-list");
            buildCatalogList = root.Q<VisualElement>("main-hud__build-catalog-list");
            buildCatalogItemScroll = root.Q<ScrollView>("main-hud__build-catalog-item-scroll");
        }

        private void BindEvents()
        {
            if (buildCatalogBackButton != null) buildCatalogBackButton.clicked += viewModel.OnBuildCatalogBackClicked;
            viewModel.IsBuildCatalogOpen.ValueChanged += OnBuildCatalogOpenChanged;
            viewModel.StorageVersion.ValueChanged += OnStorageVersionChanged;
        }

        private void UnbindEvents()
        {
            if (buildCatalogBackButton != null) buildCatalogBackButton.clicked -= viewModel.OnBuildCatalogBackClicked;
            viewModel.IsBuildCatalogOpen.ValueChanged -= OnBuildCatalogOpenChanged;
            viewModel.StorageVersion.ValueChanged -= OnStorageVersionChanged;
        }

        private void PopulateBuildCatalog()
        {
            if (buildCatalogCatList == null || buildCatalogList == null)
            {
                return;
            }

            int previousIndex = selectedCategoryIndex;

            buildCatalogCatList.Clear();
            buildCatalogCategories = new List<EConstructCategory>();

            // Storage tab (always leftmost, sentinel index 0).
            Button storageTab = CreateCategoryTab(currentStorageDisplay, false);
            storageTab.clicked += () => SelectCategory(0);
            buildCatalogCatList.Add(storageTab);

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
                tab.clicked += () => SelectCategory(captured);
                buildCatalogCatList.Add(tab);
                buildCatalogCategories.Add(cat);
                catalogIndex++;
            }

            // Preserve current selection across rebuild (locale change must NOT reset selection).
            int restored = Mathf.Clamp(previousIndex, 0, buildCatalogCatList.childCount - 1);
            selectedCategoryIndex = -1;
            SelectCategory(restored);
        }

        private void UpdateStorageTabLabelOnly()
        {
            if (buildCatalogCatList == null || buildCatalogCatList.childCount == 0)
            {
                return;
            }
            VisualElement storageTab = buildCatalogCatList.ElementAt(0);
            Label label = storageTab.Q<Label>(className: "build-catalog-tab__label");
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
            if (buildCatalogCatList == null || buildCatalogCatList.childCount <= target)
            {
                target = 0;
            }

            if (target == selectedCategoryIndex)
            {
                RebuildItems(selectedCategoryIndex);
                return;
            }

            SelectCategory(target);
        }

        private void SelectCategory(int index)
        {
            if (index == selectedCategoryIndex)
            {
                return;
            }

            if (selectedCategoryIndex >= 0 && selectedCategoryIndex < buildCatalogCatList.childCount)
            {
                VisualElement prevTab = buildCatalogCatList.ElementAt(selectedCategoryIndex);
                prevTab.RemoveFromClassList("build-catalog-tab--selected");
            }

            selectedCategoryIndex = index;

            if (selectedCategoryIndex >= 0 && selectedCategoryIndex < buildCatalogCatList.childCount)
            {
                VisualElement nextTab = buildCatalogCatList.ElementAt(selectedCategoryIndex);
                nextTab.AddToClassList("build-catalog-tab--selected");
            }

            RebuildItems(selectedCategoryIndex);
        }

        private void RebuildItems(int categoryIndex)
        {
            buildCatalogList.Clear();

            if (categoryIndex == 0)
            {
                RebuildStorageItems();
                return;
            }

            int catIdx = categoryIndex - 1;
            if (buildCatalogCategories == null || catIdx < 0 || catIdx >= buildCatalogCategories.Count)
            {
                return;
            }

            EConstructCategory cat = buildCatalogCategories[catIdx];
            if (!CmsEx.FacilitiesByCategory.TryGetValue(cat, out List<CmsFacilityRow> facilities))
            {
                return;
            }

            foreach (CmsFacilityRow facility in facilities)
            {
                VisualElement card = CreateItemCard(BuildCatalogItem(facility), false);
                CmsFacilityRow capturedFacility = facility;
                card.RegisterCallback<ClickEvent>(_ => OnFacilityCardClicked(capturedFacility));
                buildCatalogList.Add(card);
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
                CatalogItem item = BuildCatalogItem(row);
                item.Quantity = group.Count();
                VisualElement card = CreateItemCard(item, true);
                FacilityId firstId = group.First().Id;
                card.RegisterCallback<ClickEvent>(_ =>
                    FacilityClickHandler.NotifyInventoryPlacementRequested(firstId));
                buildCatalogList.Add(card);
            }
        }

        private CatalogItem BuildCatalogItem(CmsFacilityRow facility)
        {
            string name = facility.ItemNoRow?.Name ?? string.Empty;

            // TEMP: MaterialItemAmounts 배열의 첫 번째 원소를 가격으로 사용. 추후 다수 재료 지원 예정.
            bool hasMaterial = facility.MaterialItemNosRows != null && facility.MaterialItemNosRows.Count > 0;
            int costAmount = hasMaterial ? facility.MaterialItemAmounts[0] : 0;

            Texture2D facilityTexture = null;
            if (!string.IsNullOrEmpty(facility.Sprite))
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
            };
        }

        private static Button CreateCategoryTab(string displayName, bool selected)
        {
            var tab = new Button();
            tab.AddToClassList("build-catalog-tab");
            if (selected)
            {
                tab.AddToClassList("build-catalog-tab--selected");
            }

            var label = new Label(displayName);
            label.AddToClassList("build-catalog-tab__label");

            tab.Add(label);
            return tab;
        }

        private static VisualElement CreateItemCard(CatalogItem item, bool isStorage)
        {
            var card = new VisualElement();
            card.AddToClassList("build-catalog-card");

            var iconWrap = new VisualElement();
            iconWrap.AddToClassList("build-catalog-card__icon-wrap");
            if (item.FacilityTexture != null)
            {
                iconWrap.style.backgroundImage = new StyleBackground(Background.FromTexture2D(item.FacilityTexture));
            }

            var info = new VisualElement();
            info.AddToClassList("build-catalog-card__info");

            var name = new Label(item.Name);
            name.AddToClassList("build-catalog-card__name");

            var costRow = new VisualElement();
            costRow.AddToClassList("build-catalog-card__cost-row");

            var coinBadge = new VisualElement();
            coinBadge.AddToClassList("build-catalog-card__coin-badge");

            var costLabel = new Label();
            costLabel.AddToClassList("build-catalog-card__cost-label");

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
            }

            costRow.Add(coinBadge);
            costRow.Add(costLabel);
            info.Add(name);
            info.Add(costRow);

            card.Add(iconWrap);
            card.Add(info);
            return card;
        }

        private void SetupDragScroll(ScrollView scrollView)
        {
            const float DragThreshold = 5f;
            bool tracking = false;
            bool dragging = false;
            float lastX = 0f;
            int trackedPointerId = -1;

            scrollView.RegisterCallback<PointerDownEvent>(e =>
            {
                if (e.button != 0)
                {
                    return;
                }
                // Touch uses native ScrollView scrolling (touch-scroll-type="Elastic" in UXML).
                if (e.pointerType == UnityEngine.UIElements.PointerType.touch) return;
                tracking = true;
                dragging = false;
                lastX = e.position.x;
                trackedPointerId = e.pointerId;
                interaction?.SetPointerDownOnBuildCatalog(true);
            }, TrickleDown.TrickleDown);

            scrollView.RegisterCallback<PointerMoveEvent>(e =>
            {
                if (!tracking || e.pointerId != trackedPointerId)
                {
                    return;
                }
                float delta = lastX - e.position.x;
                if (!dragging)
                {
                    if (Mathf.Abs(delta) < DragThreshold)
                    {
                        return;
                    }
                    dragging = true;
                    scrollView.CapturePointer(e.pointerId);
                }
                lastX = e.position.x;
                scrollView.scrollOffset = new Vector2(scrollView.scrollOffset.x + delta, scrollView.scrollOffset.y);
            });

            scrollView.RegisterCallback<PointerUpEvent>(e =>
            {
                if (e.pointerId != trackedPointerId)
                {
                    return;
                }
                tracking = false;
                interaction?.SetPointerDownOnBuildCatalog(false);
                if (dragging)
                {
                    dragging = false;
                    if (scrollView.HasPointerCapture(e.pointerId))
                    {
                        scrollView.ReleasePointer(e.pointerId);
                    }
                }
            });

            scrollView.RegisterCallback<PointerCancelEvent>(e =>
            {
                tracking = false;
                dragging = false;
                interaction?.SetPointerDownOnBuildCatalog(false);
                if (scrollView.HasPointerCapture(e.pointerId))
                {
                    scrollView.ReleasePointer(e.pointerId);
                }
            });
        }

        private void OnStorageVersionChanged(int _)
        {
            if (selectedCategoryIndex == 0
                && buildCatalogList != null
                && viewModel.IsBuildCatalogOpen.Value)
            {
                RebuildItems(0);
            }
        }

        private void OnBuildCatalogOpenChanged(bool isOpen)
        {
            if (buildCatalogPanel != null)
            {
                buildCatalogPanel.EnableInClassList("hidden", !isOpen);
            }

            // Default-selection only on transition false→true.
            if (isOpen && !wasBuildCatalogOpen)
            {
                ApplyDefaultSelection();
            }
            wasBuildCatalogOpen = isOpen;
        }

        private async void OnFacilityCardClicked(CmsFacilityRow facility)
        {
            if (isBuying)
            {
                return;
            }

            if (!viewModel.HasEnoughMaterials(facility))
            {
                string message = LocalizationSettings.StringDatabase.GetLocalizedString("CommonUI", "Loc_NotEnoughItem");
                ToastMsg.Show(message);
                return;
            }

            isBuying = true;
            try
            {
                FacilityId? newId = await viewModel.BuyFacilityAsync(facility.No);

                if (!newId.HasValue || !newId.Value.IsValid)
                {
                    return;
                }
                // FacilityStore + ItemStore are already updated by the time the UniTask resolves
                // (publish is synchronous), so we can hand the new id straight to the same
                // placement entry point used by the storage tab.
                FacilityClickHandler.NotifyInventoryPlacementRequested(newId.Value);
            }
            catch (Exception ex)
            {
                Debug.LogException(ex);
            }
            finally
            {
                isBuying = false;
            }
        }
    }
}
