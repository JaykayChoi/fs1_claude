using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;
using FS1.Cms;
using FS1.Core.Popup;
using FS1.Game.World;
using FS1.ViewModels.Main;
using VContainer;

namespace FS1.Views.Main
{
    public sealed class ProductionPopupView : PopupViewBase
    {
        private struct CharacterStub
        {
            public string Name;
            public string Role;
        }

        private static readonly CharacterStub[] MockCharacters =
        {
            new CharacterStub { Name = "Mari", Role = "Farmer" },
            new CharacterStub { Name = "Kai", Role = "Craftsman" },
            new CharacterStub { Name = "Lena", Role = "Merchant" },
        };

        private ProductionPopupViewModelFactory vmFactory;

        private ProductionPopupViewModel viewModel;
        private Label titleLabel;
        private Button closeButton;
        private ListView recipeList;
        private VisualElement characterSection;
        private FacilityId currentFacilityId;

        [Inject]
        public void Construct(ProductionPopupViewModelFactory vmFactory)
        {
            this.vmFactory = vmFactory;
        }

        protected override void Awake()
        {
            base.Awake();
            FacilityClickHandler.RegisterUIDocument(UIDocument);
        }

        private void OnDestroy()
        {
            FacilityClickHandler.UnregisterUIDocument(UIDocument);
        }

        public void OpenPopup(FacilityId facilityId)
        {
            currentFacilityId = facilityId;
            viewModel?.Dispose();
            viewModel = vmFactory.Create(facilityId);
            base.OpenPopup();
        }

        protected override void OnLocaleChanged()
        {
            viewModel?.Dispose();
            viewModel = vmFactory.Create(currentFacilityId);
            if (titleLabel != null)
            {
                titleLabel.text = viewModel.FacilityName;
            }
            if (recipeList != null)
            {
                recipeList.itemsSource = viewModel.Recipes;
                recipeList.RefreshItems();
            }
        }

        protected override void OnPopupOpened()
        {
            QueryElements();

            if (titleLabel != null)
            {
                titleLabel.text = viewModel.FacilityName;
            }
            if (closeButton != null)
            {
                closeButton.clicked += RequestClose;
            }

            SetupRecipeList();
            PopulateCharacterSection();
        }

        protected override void OnPopupClosed()
        {
            if (closeButton != null)
            {
                closeButton.clicked -= RequestClose;
            }
            viewModel?.Dispose();
            viewModel = null;
        }

        private void QueryElements()
        {
            titleLabel = root.Q<Label>("production-popup__title");
            closeButton = root.Q<Button>("production-popup__close-button");
            recipeList = root.Q<ListView>("production-popup__recipe-list");
            characterSection = root.Q<VisualElement>("production-popup__character-section");
        }

        private void SetupRecipeList()
        {
            if (recipeList == null) return;
            recipeList.makeItem = CreateRecipeItem;
            recipeList.bindItem = BindRecipeItem;
            recipeList.itemsSource = viewModel.Recipes;
            recipeList.fixedItemHeight = 120;
            recipeList.selectionType = SelectionType.None;
        }

        private static VisualElement CreateRecipeItem()
        {
            var container = new VisualElement();
            container.AddToClassList("recipe-item");

            var productRow = new VisualElement();
            productRow.style.flexDirection = FlexDirection.Row;
            var productName = new Label();
            productName.name = "recipe-item__product-name";
            productName.AddToClassList("recipe-item__product-name");
            var productAmount = new Label();
            productAmount.name = "recipe-item__product-amount";
            productAmount.AddToClassList("recipe-item__product-amount");
            productRow.Add(productName);
            productRow.Add(productAmount);
            container.Add(productRow);

            var materials = new VisualElement();
            materials.name = "recipe-item__materials";
            materials.AddToClassList("recipe-item__materials");
            container.Add(materials);

            var duration = new Label();
            duration.name = "recipe-item__duration";
            duration.AddToClassList("recipe-item__duration");
            container.Add(duration);

            return container;
        }

        private void BindRecipeItem(VisualElement element, int index)
        {
            ProductionPopupViewModel.RecipeModel recipe = viewModel.Recipes[index];
            element.Q<Label>("recipe-item__product-name").text = recipe.ProductName;
            element.Q<Label>("recipe-item__product-amount").text = $"x{recipe.ProductAmount}";

            VisualElement materials = element.Q<VisualElement>("recipe-item__materials");
            materials.Clear();
            foreach ((string name, int amount) in recipe.Materials)
            {
                var chip = new Label($"{name} x{amount}");
                chip.AddToClassList("recipe-item__material-chip");
                materials.Add(chip);
            }

            int minutes = recipe.DurationSec / 60;
            int seconds = recipe.DurationSec % 60;
            string durationText = minutes > 0 ? $"{minutes}m {seconds}s" : $"{seconds}s";
            element.Q<Label>("recipe-item__duration").text = durationText;
        }

        private void PopulateCharacterSection()
        {
            if (characterSection == null) return;
            characterSection.Clear();
            foreach (CharacterStub stub in MockCharacters)
            {
                var card = new VisualElement();
                card.AddToClassList("character-stub-card");
                var name = new Label(stub.Name);
                name.AddToClassList("character-stub-card__name");
                var role = new Label(stub.Role);
                role.AddToClassList("character-stub-card__role");
                card.Add(name);
                card.Add(role);
                characterSection.Add(card);
            }
        }
    }
}
