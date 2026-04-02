using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UIElements;
using FS1.ViewModels.Main;

namespace FS1.Views.Main
{
    [RequireComponent(typeof(UIDocument))]
    public sealed class MainView : MonoBehaviour
    {
        private MainViewModel viewModel;
        private VisualElement root;
        private Button menuButton;
        private Button bagButton;
        private VisualElement menuIcon;
        private VisualElement bagIcon;

        private const string ComputerIconPath = "Art/UI/Icons/icon-computer";
        private const string BagIconPath = "Art/UI/Icons/icon-bag";

        private void Start()
        {
            viewModel = new MainViewModel();
            root = GetComponent<UIDocument>().rootVisualElement;
            QueryElements();
            SetupIcon();
            BindEvents();
        }

        private void OnDestroy()
        {
            UnbindEvents();
            viewModel?.Dispose();
        }

        private void Update()
        {
            if (Keyboard.current != null
                && Keyboard.current.escapeKey.wasPressedThisFrame)
            {
                viewModel.ToggleMenu();
            }
        }

        private void QueryElements()
        {
            menuButton = root.Q<Button>("main-hud__menu-button");
            menuIcon = root.Q<VisualElement>("main-hud__menu-icon");
            bagButton = root.Q<Button>("main-hud__bag-button");
            bagIcon = root.Q<VisualElement>("main-hud__bag-icon");
        }

        private void SetupIcon()
        {
            LoadIcon(menuIcon, ComputerIconPath);
            LoadIcon(bagIcon, BagIconPath);
        }

        private void LoadIcon(VisualElement element, string resourcePath)
        {
            if (element == null)
            {
                return;
            }

            var texture = Resources.Load<Texture2D>(resourcePath);
            if (texture != null)
            {
                element.style.backgroundImage = new StyleBackground(texture);
            }
        }

        private void BindEvents()
        {
            if (menuButton != null)
            {
                menuButton.clicked += OnMenuClicked;
            }

            viewModel.IsMenuOpen.ValueChanged += OnMenuOpenChanged;
        }

        private void UnbindEvents()
        {
            if (menuButton != null)
            {
                menuButton.clicked -= OnMenuClicked;
            }

            viewModel.IsMenuOpen.ValueChanged -= OnMenuOpenChanged;
        }

        private void OnMenuClicked()
        {
            viewModel.ToggleMenu();
        }

        private void OnMenuOpenChanged(bool isOpen)
        {
            Debug.Log($"[MainView] Menu toggled: {isOpen}");
        }
    }
}
