using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using FS1.Core.Assets;
using UnityEngine;
using UnityEngine.UIElements;
using VContainer;

namespace FS1.Core.UI
{
    /// <summary>
    /// Persistent, DontDestroyOnLoad full-screen opaque cover for gated in-game
    /// scene transitions (Home↔Ocean). Owned by ProjectLifetimeScope and
    /// instantiated eagerly + hidden — like ToastMsg — so it exists before the
    /// first transition and stays alive in every scene. Its UIDocument sorts
    /// above the persistent HUD + console (sortingOrder 150) but BELOW ToastMsg
    /// (200), so a manual-failure toast renders above the overlay automatically
    /// (no hide-before-toast dance needed).
    ///
    /// The spinner reuses LoginView's approach: the `loading-compass` Addressables
    /// alias is loaded as a Texture2D and a VisualElement is rotated in Update
    /// (CompassDegreesPerSecond) while the cover is visible. No new art is
    /// introduced — the same alias the login screen already ships.
    /// </summary>
    [RequireComponent(typeof(UIDocument))]
    public sealed class LoadingOverlay : MonoBehaviour, ILoadingOverlay
    {
        // The Addressables alias the login screen already loads for its spinner
        // (LoginView.SetupLoadingImagesAsync). Reused verbatim — no new asset.
        private const string CompassAddress = "loading-compass";

        // Matches LoginView.CompassDegreesPerSecond so the spinner spins at the
        // same rate the player already sees on the login screen.
        private const float CompassDegreesPerSecond = 120f;

        private IAssetLoader assetLoader;

        private VisualElement root;
        private VisualElement compass;

        // True only between Show() and Hide() — gates both the display toggle and
        // the per-frame rotation so Update does nothing while the cover is hidden.
        private bool isVisible;
        private float compassAngle;

        [Inject]
        public void Construct(IAssetLoader assetLoader)
        {
            this.assetLoader = assetLoader;
        }

        private async UniTaskVoid Start()
        {
            // Cache the root + spinner element from the UIDocument bound to this
            // prefab. The overlay starts HIDDEN regardless of when Show is first
            // called — a transition that fires the same frame as instantiation
            // still finds the element queried (Start runs before any in-game nav).
            root = GetComponent<UIDocument>().rootVisualElement;
            compass = root.Q<VisualElement>("loading-overlay__compass");

            // Hidden until the first Show(). Done in C# (not USS) so the same
            // prefab is reusable for any future gated transition without a USS edit.
            root.style.display = DisplayStyle.None;

            // Load the spinner texture lazily, off the critical path — the cover is
            // opaque even before the compass texture lands, so a slow Addressables
            // open never delays occlusion. Cancel-safe on destroy.
            CancellationToken ct = this.GetCancellationTokenOnDestroy();
            try
            {
                if (assetLoader != null && compass != null)
                {
                    var texture =
                        await assetLoader.LoadCachedAsync<Texture2D>(CompassAddress, ct);
                    if (texture != null)
                    {
                        compass.style.backgroundImage = new StyleBackground(texture);
                    }
                }
            }
            catch (OperationCanceledException)
            {
            }
        }

        private void Update()
        {
            if (!isVisible || compass == null)
            {
                return;
            }

            // Same wrap-at-360 rotation LoginView uses for its compass spinner.
            compassAngle += CompassDegreesPerSecond * Time.deltaTime;
            if (compassAngle >= 360f)
            {
                compassAngle -= 360f;
            }

            compass.style.rotate = new StyleRotate(new Rotate(compassAngle));
        }

        public void Show()
        {
            isVisible = true;
            compassAngle = 0f;
            if (root != null)
            {
                root.style.display = DisplayStyle.Flex;
            }
        }

        public void Hide()
        {
            isVisible = false;
            if (root != null)
            {
                root.style.display = DisplayStyle.None;
            }
        }
    }
}
