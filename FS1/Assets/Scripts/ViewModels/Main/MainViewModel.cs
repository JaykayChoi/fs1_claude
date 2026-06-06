using System.Collections.Generic;
using Cysharp.Threading.Tasks;
using FS1.Cms;
using FS1.Core.Base;
using FS1.Models;
using FS1.Models.Application;
using FS1.Network;
using FS1.Network.Core;
using FS1.Network.Clients;
using FS1.Backend;

namespace FS1.ViewModels.Main
{
    public sealed class MainViewModel : ViewModelBase
    {
        private readonly NetworkEventBus eventBus;
        private readonly IFacilityBackend facilityBackend;
        private readonly IBottomTrayService bottomTrayService;
        private readonly IReadOnlyBottomTrayState bottomTrayState;
        private readonly IFacilityStore facilityStore;
        private readonly IItemStore itemStore;
        private readonly IMailHudService mailHudService;
        private readonly IOceanRedDotTracker oceanRedDotTracker;

        public ReactiveProperty<bool> IsMenuOpen { get; } = new ReactiveProperty<bool>(false);
        public ReactiveProperty<string> PlayerName { get; } = new ReactiveProperty<string>("Captain");
        public ReactiveProperty<float> XpProgress { get; } = new ReactiveProperty<float>(0f);
        public ReactiveProperty<string> QuestGoal { get; } = new ReactiveProperty<string>("퀘스트를 수락하세요.");
        public ReactiveProperty<string> QuestSub { get; } = new ReactiveProperty<string>("");

        public IReadOnlyReactiveProperty<bool> IsBottomTrayOpen => bottomTrayState.IsOpen;
        public IReadOnlyReactiveProperty<BottomTrayMode> Mode => bottomTrayState.Mode;

        // RedDot badge on the OceanButton: fleet parked within enter distance
        // of a non-homestead port. Pure delegation — the derivation lives in
        // OceanRedDotTracker; NavButtonsSection just toggles a class on this.
        public IReadOnlyReactiveProperty<bool> IsOceanRedDotVisible => oceanRedDotTracker.IsRedDotVisible;

        private readonly ReactiveProperty<int> storageVersion = new ReactiveProperty<int>(0);
        public IReadOnlyReactiveProperty<int> StorageVersion => storageVersion;

        public ReactiveProperty<bool> IsExpandRowOpen { get; } = new ReactiveProperty<bool>(false);

        public void RestoreBottomTrayOpen(bool isOpen, BottomTrayMode mode, int categoryIndex)
        {
            string activeScene = UnityEngine.SceneManagement.SceneManager.GetActiveScene().name;
            if (mode == BottomTrayMode.PortList && activeScene != "OceanScene")
            {
                bottomTrayService.Close();
                return;
            }
            if (mode == BottomTrayMode.Build && activeScene != "HomesteadScene")
            {
                bottomTrayService.Close();
                return;
            }

            if (isOpen)
            {
                if (mode == BottomTrayMode.Build)
                {
                    bottomTrayService.OpenBuild();
                }
                else
                {
                    bottomTrayService.OpenPortList();
                }
            }
            else
            {
                bottomTrayService.Close();
            }
        }

        public MainViewModel(
            NetworkEventBus eventBus, IFacilityBackend facilityBackend,
            IBottomTrayService bottomTrayService,
            IReadOnlyBottomTrayState bottomTrayState,
            IFacilityStore facilityStore,
            IItemStore itemStore,
            IMailHudService mailHudService,
            IOceanRedDotTracker oceanRedDotTracker)
        {
            this.eventBus = eventBus;
            this.facilityBackend = facilityBackend;
            this.bottomTrayService = bottomTrayService;
            this.bottomTrayState = bottomTrayState;
            this.facilityStore = facilityStore;
            this.itemStore = itemStore;
            this.mailHudService = mailHudService;
            this.oceanRedDotTracker = oceanRedDotTracker;
            facilityStore.FacilityUpdated += OnFacilityUpdated;
        }

        // Posts facility/buy and returns the new FacilityId on success.
        // Material consumption + facility cache update happen in their stores
        // through ItemDiffEvent / L2C.FacilityBuy subscriptions before this UniTask
        // resolves (eventBus.Publish is synchronous), so the caller may use the
        // returned id immediately for placement.
        public async UniTask<FacilityId?> BuyFacilityAsync(FacilityNo facilityNo)
        {
            var response = await facilityBackend.BuyAsync(facilityNo);
            if (!response.IsSuccess || response.Data?.Facility == null)
            {
                return null;
            }
            return response.Data.Facility.Id;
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
            IsExpandRowOpen.Value = !IsExpandRowOpen.Value;
        }

        public void OnEventClicked()
        {
        }

        public void OnMailClicked()
        {
            mailHudService.Open();
        }

        public void OnInvenClicked()
        {
        }

        public void OnConstructClicked()
        {
            bottomTrayService.OpenBuild();
        }

        public void OnBottomTrayBackClicked()
        {
            bottomTrayService.Close();
        }

        public void OpenBottomTrayForBuild() => bottomTrayService.OpenBuild();

        public void OpenBottomTrayForPortList() => bottomTrayService.OpenPortList();

        public void OnChatSendClicked()
        {
        }

        public override void Dispose()
        {
            facilityStore.FacilityUpdated -= OnFacilityUpdated;
            IsMenuOpen.Dispose();
            IsExpandRowOpen.Dispose();
            PlayerName.Dispose();
            XpProgress.Dispose();
            QuestGoal.Dispose();
            QuestSub.Dispose();
            storageVersion.Dispose();
            base.Dispose();
        }
    }
}
