using System.Collections.Generic;
using FS1.Cms;
using FS1.Core.Base;
using FS1.Models;
using FS1.Models.Application;
using FS1.Network;

namespace FS1.ViewModels.Main
{
    public sealed class MainViewModel : ViewModelBase
    {
        private readonly IBuildCatalogService buildCatalogService;
        private readonly IReadOnlyBuildCatalogState buildCatalogState;
        private readonly IFacilityStore facilityStore;
        private readonly IItemStore itemStore;

        public ReactiveProperty<bool> IsMenuOpen { get; } = new ReactiveProperty<bool>(false);
        public ReactiveProperty<string> PlayerName { get; } = new ReactiveProperty<string>("Captain");
        public ReactiveProperty<float> XpProgress { get; } = new ReactiveProperty<float>(0f);
        public ReactiveProperty<string> QuestGoal { get; } = new ReactiveProperty<string>("— 퀘스트를 수락하세요.");
        public ReactiveProperty<string> QuestSub { get; } = new ReactiveProperty<string>("");

        public IReadOnlyReactiveProperty<bool> IsBuildCatalogOpen => buildCatalogState.IsOpen;

        private readonly ReactiveProperty<int> storageVersion = new ReactiveProperty<int>(0);
        public IReadOnlyReactiveProperty<int> StorageVersion => storageVersion;

        public void RestoreBuildCatalogOpen(bool isOpen)
        {
            if (isOpen)
            {
                buildCatalogService.Open();
            }
            else
            {
                buildCatalogService.Close();
            }
        }

        public MainViewModel(
            IBuildCatalogService buildCatalogService,
            IReadOnlyBuildCatalogState buildCatalogState,
            IFacilityStore facilityStore,
            IItemStore itemStore)
        {
            this.buildCatalogService = buildCatalogService;
            this.buildCatalogState = buildCatalogState;
            this.facilityStore = facilityStore;
            this.itemStore = itemStore;
            facilityStore.FacilityUpdated += OnFacilityUpdated;
        }

        private void OnFacilityUpdated()
        {
            storageVersion.Value++;
        }

        public IReadOnlyList<Facility> Facilities => facilityStore.Facilities;

        public bool HasEnoughMaterials(CmsFacilityRow facility) => itemStore.HasEnoughMaterials(facility);

        public void ToggleMenu()
        {
            IsMenuOpen.Value = !IsMenuOpen.Value;
        }

        public void OnUnfoldClicked()
        {
        }

        public void OnEventClicked()
        {
        }

        public void OnMailClicked()
        {
        }

        public void OnInvenClicked()
        {
        }

        public void OnConstructClicked()
        {
            buildCatalogService.Open();
        }

        public void OnBuildCatalogBackClicked()
        {
            buildCatalogService.Close();
        }

        public void OnChatSendClicked()
        {
        }

        public override void Dispose()
        {
            facilityStore.FacilityUpdated -= OnFacilityUpdated;
            IsMenuOpen.Dispose();
            PlayerName.Dispose();
            XpProgress.Dispose();
            QuestGoal.Dispose();
            QuestSub.Dispose();
            storageVersion.Dispose();
            base.Dispose();
        }
    }
}
