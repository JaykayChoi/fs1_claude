using FS1.Core.Base;

namespace FS1.ViewModels.Main
{
    public sealed class MainViewModel : ViewModelBase
    {
        public ReactiveProperty<bool> IsMenuOpen { get; } = new ReactiveProperty<bool>(false);
        public ReactiveProperty<bool> IsBuildCatalogOpen { get; } = new ReactiveProperty<bool>(false);
        public ReactiveProperty<string> Gold { get; } = new ReactiveProperty<string>("0");
        public ReactiveProperty<string> GemCount { get; } = new ReactiveProperty<string>("0");
        public ReactiveProperty<string> Labor { get; } = new ReactiveProperty<string>("0/0");
        public ReactiveProperty<string> PlayerName { get; } = new ReactiveProperty<string>("Captain");
        public ReactiveProperty<float> XpProgress { get; } = new ReactiveProperty<float>(0f);
        public ReactiveProperty<string> QuestGoal { get; } = new ReactiveProperty<string>("— 퀘스트를 수락하세요.");
        public ReactiveProperty<string> QuestSub { get; } = new ReactiveProperty<string>("");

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
            IsBuildCatalogOpen.Value = true;
        }

        public void OnBuildCatalogBackClicked()
        {
            IsBuildCatalogOpen.Value = false;
        }

        public void OnChatSendClicked()
        {
        }

        public override void Dispose()
        {
            IsMenuOpen.Dispose();
            IsBuildCatalogOpen.Dispose();
            Gold.Dispose();
            GemCount.Dispose();
            Labor.Dispose();
            PlayerName.Dispose();
            XpProgress.Dispose();
            QuestGoal.Dispose();
            QuestSub.Dispose();
            base.Dispose();
        }
    }
}
