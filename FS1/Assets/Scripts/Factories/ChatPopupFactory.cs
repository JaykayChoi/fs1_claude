using FS1.Views.Chat;
using VContainer;
using VContainer.Unity;

namespace FS1.Factories
{
    /// <summary>
    /// Owns the lazily-instantiated ChatPopupView prefab. ChatSection
    /// calls Open() when the collapsed chat bar is clicked.
    /// </summary>
    public sealed class ChatPopupFactory
    {
        private readonly IObjectResolver resolver;
        private readonly ChatPopupView prefab;
        private ChatPopupView cachedView;

        public ChatPopupFactory(IObjectResolver resolver, ChatPopupView prefab)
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
