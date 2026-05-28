using UnityEngine;
using UnityEngine.UIElements;
using FS1.Core.Popup;

namespace FS1.Views.Login
{
    /// <summary>
    /// Load Game popup shown from the Steam login screen. Currently renders
    /// 4 populated slots + 1 empty slot with hard-coded sample data that
    /// mirrors reference/claude_design/log_steam_load_popup.html. Slot 1 is
    /// selected by default; clicking another slot moves the selection.
    /// Delete + Load Selected are enabled when a non-empty slot is selected.
    /// </summary>
    [RequireComponent(typeof(UIDocument))]
    public sealed class LoadGamePopupView : PopupViewBase
    {
        private struct SlotData
        {
            public int Number;
            public string Name;
            public string Chapter;
            public string Level;
            public string Gold;
            public string Time;
            public string Saved;
            public Color ThumbColor;
            public bool IsEmpty;
        }

        private static readonly SlotData[] Slots =
        {
            new SlotData { IsEmpty = true },
            new SlotData { IsEmpty = true },
            new SlotData { IsEmpty = true },
            new SlotData { IsEmpty = true },
            new SlotData { IsEmpty = true },
        };

        // -1 = no slot selected on open. Mock data was removed; with all
        // slots empty there is nothing valid to pre-select.
        private const int DefaultSelectedIndex = -1;

        private Button closeButton;
        private Button deleteButton;
        private Button loadButton;
        private VisualElement slotList;
        private readonly VisualElement[] slotElements = new VisualElement[Slots.Length];

        private int selectedSlotIndex = -1;

        protected override void OnPopupOpened()
        {
            base.OnPopupOpened();

            // Defensive reset so re-opens don't carry the previous run's
            // selection index into the new BuildSlots / SetSelection cycle
            // (BuildSlots clears slotElements but does not reset the index).
            selectedSlotIndex = -1;

            if (closeButton == null)
            {
                closeButton = root.Q<Button>("load-game-popup__close");
                deleteButton = root.Q<Button>("load-game-popup__delete");
                loadButton = root.Q<Button>("load-game-popup__load");
                slotList = root.Q<VisualElement>("load-game-popup__slot-list");

                closeButton.clicked += RequestClose;
                deleteButton.clicked += OnDeleteClicked;
                loadButton.clicked += OnLoadClicked;
            }

            BuildSlots();
            SetSelection(DefaultSelectedIndex);
        }

        private void BuildSlots()
        {
            slotList.Clear();

            for (int i = 0; i < Slots.Length; i++)
            {
                SlotData data = Slots[i];
                int capturedIndex = i;
                VisualElement slot = data.IsEmpty
                    ? CreateEmptySlot()
                    : CreatePopulatedSlot(data);

                if (!data.IsEmpty)
                {
                    slot.RegisterCallback<ClickEvent>(_ => SetSelection(capturedIndex));
                }

                slotList.Add(slot);
                slotElements[i] = slot;
            }
        }

        private static VisualElement CreatePopulatedSlot(SlotData data)
        {
            var slot = new VisualElement();
            slot.AddToClassList("load-game-popup__slot");

            // Thumb with #N badge.
            var thumb = new VisualElement();
            thumb.AddToClassList("load-game-popup__slot-thumb");
            thumb.style.backgroundColor = data.ThumbColor;

            var num = new Label($"#{data.Number}");
            num.AddToClassList("load-game-popup__slot-num");
            thumb.Add(num);
            slot.Add(thumb);

            // Body: name, chapter, stats row.
            var body = new VisualElement();
            body.AddToClassList("load-game-popup__slot-body");

            var name = new Label(data.Name);
            name.AddToClassList("load-game-popup__slot-name");
            body.Add(name);

            // Chapter line removed per design — slot body has only two lines:
            // the name and the stats row.

            var stats = new VisualElement();
            stats.AddToClassList("load-game-popup__slot-stats");
            stats.Add(CreateStat("LVL", data.Level));
            stats.Add(CreateDot());
            stats.Add(CreateStat("GOLD", data.Gold));
            stats.Add(CreateDot());
            stats.Add(CreateStat("TIME", data.Time));
            body.Add(stats);
            slot.Add(body);

            // Meta: saved time only (Saved tag removed per design).
            var meta = new VisualElement();
            meta.AddToClassList("load-game-popup__slot-meta");

            var saved = new Label(data.Saved);
            saved.AddToClassList("load-game-popup__slot-saved");
            meta.Add(saved);
            slot.Add(meta);

            return slot;
        }

        private static VisualElement CreateEmptySlot()
        {
            var slot = new VisualElement();
            slot.AddToClassList("load-game-popup__slot");
            slot.AddToClassList("load-game-popup__slot--empty");

            // Empty thumb placeholder (transparent, no thumb colour).
            var thumb = new VisualElement();
            thumb.AddToClassList("load-game-popup__slot-thumb");
            slot.Add(thumb);

            var body = new VisualElement();
            body.AddToClassList("load-game-popup__slot-body");

            var name = new Label("Empty Slot");
            name.AddToClassList("load-game-popup__slot-name");
            body.Add(name);

            // Two-line layout: name + "No save data" sub. Reusing
            // slot-stat style for the sub line keeps font size ≥ 20px.
            var sub = new Label("No save data");
            sub.AddToClassList("load-game-popup__slot-stat");
            body.Add(sub);
            slot.Add(body);

            // Empty slot has no meta column.
            return slot;
        }

        private static VisualElement CreateStat(string key, string value)
        {
            var wrap = new VisualElement();
            wrap.AddToClassList("load-game-popup__slot-stat");
            wrap.style.flexDirection = FlexDirection.Row;

            var keyLabel = new Label(key);
            keyLabel.AddToClassList("load-game-popup__slot-stat-key");
            wrap.Add(keyLabel);

            var valLabel = new Label(value);
            wrap.Add(valLabel);
            return wrap;
        }

        private static VisualElement CreateDot()
        {
            var dot = new VisualElement();
            dot.AddToClassList("load-game-popup__slot-dot");
            return dot;
        }

        private void SetSelection(int index)
        {
            // Clear previous.
            if (selectedSlotIndex >= 0 && selectedSlotIndex < slotElements.Length)
            {
                slotElements[selectedSlotIndex].RemoveFromClassList(
                    "load-game-popup__slot--selected");
            }

            selectedSlotIndex = index;
            bool hasSelection = index >= 0 && index < Slots.Length && !Slots[index].IsEmpty;

            if (hasSelection)
            {
                slotElements[index].AddToClassList("load-game-popup__slot--selected");
            }

            deleteButton.SetEnabled(hasSelection);
            loadButton.SetEnabled(hasSelection);
        }

        private void OnDeleteClicked()
        {
            // Placeholder — no save backend yet.
        }

        private void OnLoadClicked()
        {
            // Placeholder — no save backend yet.
        }
    }
}
