using FS1.Views.Chat;
using VContainer;
using VContainer.Unity;

namespace FS1.Factories
{
    /// <summary>
    /// Owns the lazily-instantiated ChatSettingsPopupView prefab.
    /// ChatPopupView calls Open() when the gear button is clicked.
    /// The settings popup stacks on top of the chat popup in
    /// PopupManager, so ESC closes settings first.
    /// </summary>
    public sealed class ChatSettingsPopupFactory
    {
        private readonly IObjectResolver resolver;
        private readonly ChatSettingsPopupView prefab;
        private ChatSettingsPopupView cachedView;

        public ChatSettingsPopupFactory(IObjectResolver resolver, ChatSettingsPopupView prefab)
        {
            this.resolver = resolver;
            this.prefab = prefab;
        }

        public void Open()
        {
            if (cachedView == null)
            {
                cachedView = resolver.Instantiate(prefab);
                UnityEngine.Object.DontDestroyOnLoad(cachedView.gameObject);
            }
            cachedView.OpenPopup();
        }
    }
}
