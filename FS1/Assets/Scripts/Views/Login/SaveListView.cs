#if FS1_INCLUDE_LOCALBACKEND
using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using FS1.Core.Popup;
using FS1.Core.UI;
using FS1.Core.Utility;
using FS1.Backend;
using FS1.ViewModels.Login;
using UnityEngine;
using UnityEngine.Localization;
using UnityEngine.UIElements;
using FS1.Backend.Dto;

namespace FS1.Views.Login
{
    /// <summary>
    /// Save list popup with ListView virtualization. Replaces the old
    /// <c>LoadGamePopupView</c>. Supports two modes:
    /// <list type="bullet">
    /// <item><description><see cref="SaveListMode.LoadGame"/> — user picks a save to load immediately.</description></item>
    /// <item><description><see cref="SaveListMode.ManageSaves"/> — user deletes saves to free a slot (at 100-save cap).</description></item>
    /// </list>
    /// Created and cached by <see cref="Factories.SaveListPopupFactory"/> which
    /// also injects all dependencies (including the confirm-delete sub-popup
    /// instance) before <see cref="Bind"/> is called.
    /// </summary>
    [RequireComponent(typeof(UIDocument))]
    public sealed class SaveListView : PopupViewBase
    {
        // ── Localized strings ──────────────────────────────────────────────────
        // Assigned in Inspector. StringChanged fires on subscription and on every
        // locale change (LOCALIZATION.md §B). Two separate title strings cover
        // LoadGame vs ManageSaves without conditional formatting.

        [SerializeField]
        private LocalizedString titleLoadGame;

        [SerializeField]
        private LocalizedString titleManageSaves;

        [SerializeField]
        private LocalizedString emptyLabelString;

        // ── UI element cache ───────────────────────────────────────────────────

        private Button closeButton;
        private Label titleLabel;
        private ListView listView;
        private Label emptyStateLabel;
        private Button deleteButton;
        private Button loadButton;

        // ── Confirm sub-popup ──────────────────────────────────────────────────
        // Set by SaveListPopupFactory.SetConfirmDeletePopup() after the factory
        // instantiates and injects the prefab via IObjectResolver. Never set
        // from within this class to keep DI_GUIDE Rule 3 clean.

        private ConfirmPopupView confirmDeletePopup;

        /// <summary>
        /// Called once by <see cref="Factories.SaveListPopupFactory"/> after it
        /// instantiates and injects the <see cref="ConfirmPopupView"/>
        /// prefab. Must be called before the first <see cref="OpenPopup"/>.
        /// </summary>
        public void SetConfirmDeletePopup(ConfirmPopupView popup)
        {
            confirmDeletePopup = popup;
        }

        // ── Close callback ─────────────────────────────────────────────────────
        // Invoked once each time the popup closes (RequestClose / backdrop / ESC).
        // Set fresh by SaveListPopupFactory.Open on every open so the cached View
        // instance always notifies the current caller. Used by LoginView.Steam.cs
        // to refresh the Continue button visibility after deletes — because the
        // instant-open Factory.Open returns at open-time, the caller cannot await
        // the popup's close, so it hooks this callback instead.
        private Action onClosed;

        /// <summary>
        /// Sets the close callback invoked from <see cref="OnPopupClosed"/>. Called
        /// by <see cref="Factories.SaveListPopupFactory"/> on every open so the
        /// cached View instance notifies whichever caller opened it most recently.
        /// </summary>
        public void SetOnClosed(Action callback)
        {
            onClosed = callback;
        }

        /// <summary>
        /// Cancellation token tied to the current open. Created inside
        /// <see cref="OnPopupOpened"/>, so callers must read it AFTER calling
        /// <see cref="OpenPopup"/>. <see cref="Factories.SaveListPopupFactory"/>
        /// captures this right after open and uses it to skip the post-load list
        /// refresh if the popup was closed/reopened while the encrypted-DB cold
        /// open was still in flight. Returns <c>default</c> (which reports
        /// <c>IsCancellationRequested == false</c>) before the first open.
        /// </summary>
        public CancellationToken OpenToken => openCts?.Token ?? default;

        // ── Runtime state ──────────────────────────────────────────────────────

        private SaveListViewModel currentViewModel;

        // Cancellation source for async operations started when the popup opens.
        // Cancelled and replaced on each open so stale work from a previous
        // session cannot affect the current one.
        private CancellationTokenSource openCts;

        // Whether UI elements have been queried and event listeners registered.
        // The cached prefab instance lives for the app's lifetime so the one-time
        // setup only needs to run once.
        private bool elementsQueried;

        // Whether the async (encrypted-DB cold) load has completed for the current
        // open. False between instant-open and the post-load RefreshList so the
        // "No saved games" empty-state is suppressed during loading — otherwise the
        // empty list at instant-open would briefly (and misleadingly) tell the user
        // they have no saves right before their saves appear. Reset on every open.
        private bool itemsLoaded;

        // The SaveId of the currently-selected row, or null when nothing is
        // selected. The footer Delete/Load buttons act on this id and are enabled
        // only while it is non-null. Reset on every open / refresh so a re-open
        // never carries a stale selection (mirrors the old LoadGamePopupView's
        // selectedSlotIndex = -1 reset).
        private SaveId? selectedSaveId;

        // ── Cached localized text ──────────────────────────────────────────────
        // StringChanged may fire before the UI elements exist. These hold the
        // last-known value so RefreshTitle can apply them immediately on open.

        private string cachedTitleLoadGame = string.Empty;
        private string cachedTitleManageSaves = string.Empty;

        // ── Public API (called by SaveListPopupFactory) ────────────────────────

        /// <summary>
        /// Binds a fully-initialised <see cref="SaveListViewModel"/> before the
        /// popup is opened. Disposes the previous ViewModel if one exists.
        /// </summary>
        public void Bind(SaveListViewModel viewModel)
        {
            currentViewModel?.Dispose();
            currentViewModel = viewModel;
        }

        // ── PopupViewBase overrides ────────────────────────────────────────────

        protected override void OnEnable()
        {
            base.OnEnable();

            if (titleLoadGame != null)
            {
                titleLoadGame.StringChanged += OnTitleLoadGameChanged;
            }
            if (titleManageSaves != null)
            {
                titleManageSaves.StringChanged += OnTitleManageSavesChanged;
            }
            if (emptyLabelString != null)
            {
                emptyLabelString.StringChanged += OnEmptyLabelChanged;
            }
        }

        protected override void OnDisable()
        {
            base.OnDisable();

            if (titleLoadGame != null)
            {
                titleLoadGame.StringChanged -= OnTitleLoadGameChanged;
            }
            if (titleManageSaves != null)
            {
                titleManageSaves.StringChanged -= OnTitleManageSavesChanged;
            }
            if (emptyLabelString != null)
            {
                emptyLabelString.StringChanged -= OnEmptyLabelChanged;
            }
        }

        protected override void OnPopupOpened()
        {
            base.OnPopupOpened();

            // Cancel any async work left over from a previous open so stale
            // confirm-dialogs and delete operations do not complete against
            // the newly-opened list.
            openCts?.Cancel();
            openCts?.Dispose();
            openCts = new CancellationTokenSource();

            if (!elementsQueried)
            {
                closeButton = root.Q<Button>("save-list__close-button");
                titleLabel = root.Q<Label>("save-list__title");
                listView = root.Q<ListView>("save-list__list");
                emptyStateLabel = root.Q<Label>("save-list__empty-label");
                deleteButton = root.Q<Button>("save-list__delete");
                loadButton = root.Q<Button>("save-list__load");

                closeButton.clicked += RequestClose;

                // Footer buttons act on the currently-selected row. They are wired
                // once here; the handlers read selectedSaveId at click time rather
                // than capturing it, because the selection changes over the popup's
                // lifetime while these subscriptions stay fixed.
                deleteButton.clicked += OnFooterDeleteClicked;
                loadButton.clicked += OnFooterLoadClicked;

                SetupListView();
                elementsQueried = true;
            }

            // Keep the close (×) button hit-testable on top. In the UXML the close
            // button is the panel's FIRST child, so the ListView/footer that follow
            // it in document order paint above it where they overlap the top-right
            // corner. With a row selected, the ListView's selected-row element +
            // scroll machinery sit in that overlap and can intercept the click,
            // which is why the × only fails "while a row is selected".
            // BringToFront reparents the button to the end of the panel's child
            // list so it paints last and wins Pick / click hit-testing. Idempotent
            // and cheap — safe to call on every open.
            closeButton.BringToFront();

            // Disable both footer buttons until a row is selected. Done before the
            // first RefreshView so an immediately-fired selectionChanged (from
            // Rebuild) can re-enable them only when a real selection exists.
            ClearSelection();

            // Mark the list as not-yet-loaded so the instant-open RefreshView below
            // suppresses the "No saved games" empty-state while the async load runs.
            // RefreshList (called by the factory once items arrive) flips this true.
            itemsLoaded = false;

            RefreshView();
        }

        protected override void OnPopupClosed()
        {
            // Cancel in-flight async work (delete confirms, etc.) so they do
            // not complete against a closed UI.
            openCts?.Cancel();

            // Notify the caller that the popup closed. This is the single hook
            // LoginView.Steam.cs uses to refresh the Continue button after any
            // exit (load, delete-all, multiple deletes, backdrop dismiss). Fired
            // on close rather than after Factory.Open's await, because instant
            // open makes that await return before the popup is dismissed.
            onClosed?.Invoke();
        }

        protected override void OnLocaleChanged()
        {
            // Title text depends on the current mode; re-apply after locale swap.
            RefreshTitle();
        }

        // ── ListView setup ─────────────────────────────────────────────────────

        private void SetupListView()
        {
            // makeItem creates a reusable row template; bindItem fills in data.
            // Per UI_TOOLKIT.md §3: keep makeItem simple (< 20 elements).
            listView.makeItem = CreateItemTemplate;
            listView.bindItem = BindItemTemplate;

            // Single-row selection drives the footer Delete/Load buttons (the
            // per-row buttons were removed). The gold highlight is applied purely
            // in USS: ListView adds Unity's .unity-collection-view__item--selected
            // modifier to the selected row element (same element as our
            // .save-list__item in Unity 6), which the combined-class rule in
            // save-list-view.uss styles. No per-row class toggling is needed.
            listView.selectionType = SelectionType.Single;

            // selectionChanged (not the obsolete onSelectionChange) reports the
            // selected SaveFileInfo objects. Fires with an empty enumerable when
            // the selection is cleared (e.g. ClearSelection / Rebuild) which we
            // treat as "no selection".
            listView.selectionChanged += OnListSelectionChanged;

            // Mouse drag-to-scroll (UI_TOOLKIT.md §3). A ListView's internal
            // ScrollView only handles wheel / scrollbar / touch by default — on
            // desktop (Steam) the player cannot click the list and drag to scroll.
            // The shared helper adds that legacy ScrollRect behaviour: it ignores
            // touch (native elastic stays), only kicks in past an 8px threshold so
            // a click still selects the row, and StopPropagation while dragging
            // keeps the drag from closing the popup backdrop. The ListView builds
            // its ScrollView in its constructor, so Q finds it once the element
            // exists. Vertical axis — the save list only scrolls vertically.
            ScrollView scrollView = listView.Q<ScrollView>();
            if (scrollView != null)
            {
                // No visible scrollbar (design request). ScrollerVisibility.Hidden
                // is the correct way to remove the bar while keeping the content
                // scrollable. Do NOT hide the scroller via USS display:none: the
                // ScrollView's default Auto mode writes the scroller's display
                // inline whenever content overflows, which would override a USS
                // rule exactly when the bar would otherwise appear.
                scrollView.verticalScrollerVisibility = ScrollerVisibility.Hidden;

                // With no scrollbar, drag is a primary scroll input (alongside the
                // mouse wheel), so keep it wired. See UI_TOOLKIT.md §3.
                ScrollViewDragScroll.Enable(scrollView, ScrollAxis.Vertical);
            }
        }

        /// <summary>
        /// Creates one reusable row VisualElement. Called by ListView
        /// virtualization whenever a new physical row is needed.
        /// </summary>
        private static VisualElement CreateItemTemplate()
        {
            // Two-level structure (outer slot + inner card) is REQUIRED for the gap
            // between rows. Unity's FixedHeight ListView virtualization forces the
            // makeItem ROOT's height to fixed-item-height and its margin to 0 via
            // inline styles every layout, overriding any USS height/margin on it — so
            // the inter-row gap cannot live on this outer element. Instead the outer
            // (.save-list__item) is a transparent slot filler whose padding-bottom is
            // the gap, and the visible card (.save-list__item-card, background/border)
            // is an inner wrapper that flex-grows to fill the remaining slot height.
            var row = new VisualElement();
            row.AddToClassList("save-list__item");

            var card = new VisualElement();
            card.AddToClassList("save-list__item-card");
            row.Add(card);

            // Thumbnail placeholder — replaced at runtime when a thumbnail path
            // exists (thumbnail capture pipeline is a Follow-up per plan ADR).
            var thumb = new VisualElement();
            thumb.AddToClassList("save-list__item-thumb");
            thumb.name = "item-thumb";
            card.Add(thumb);

            // Body — character/save name on top, stats row below.
            var body = new VisualElement();
            body.AddToClassList("save-list__item-body");

            var nameLabel = new Label();
            nameLabel.AddToClassList("save-list__item-name");
            nameLabel.name = "item-name";
            body.Add(nameLabel);

            var stats = new VisualElement();
            stats.AddToClassList("save-list__item-stats");
            stats.name = "item-stats";
            body.Add(stats);

            card.Add(body);

            // Meta column — right-aligned last-played date. Mirrors the old
            // LoadGamePopupView's __slot-meta / __slot-saved layout. The per-row
            // Load/Delete buttons were removed in favour of the footer button pair
            // that acts on the selected row.
            var meta = new VisualElement();
            meta.AddToClassList("save-list__item-meta");

            var savedLabel = new Label();
            savedLabel.AddToClassList("save-list__item-saved");
            savedLabel.name = "item-saved";
            meta.Add(savedLabel);

            card.Add(meta);
            return row;
        }

        /// <summary>
        /// Fills a reused row with data for the given <paramref name="index"/>.
        /// Called by ListView virtualization whenever a row scrolls into view or
        /// the list is rebuilt. Must allocate as little as possible.
        /// </summary>
        private void BindItemTemplate(VisualElement element, int index)
        {
            if (currentViewModel == null
                || index < 0
                || index >= currentViewModel.Items.Count)
            {
                return;
            }

            SaveFileInfo info = currentViewModel.Items[index];

            // Name: prefer character name; fall back to the save-slot name.
            var nameLabel = element.Q<Label>("item-name");
            nameLabel.text = !string.IsNullOrEmpty(info.CharacterName)
                ? info.CharacterName
                : info.SaveName;

            var statsContainer = element.Q<VisualElement>("item-stats");
            BuildStatsRow(statsContainer, info);

            // Right meta column — last-played date in local time, YYYY-MM-DD.
            // Local time so the displayed date matches the player's system clock.
            var savedLabel = element.Q<Label>("item-saved");
            DateTimeOffset savedAt = DateTimeOffset.FromUnixTimeSeconds(
                info.LastPlayedAtUnixSec).ToLocalTime();
            savedLabel.text =
                $"{savedAt.Year}-{savedAt.Month:00}-{savedAt.Day:00}";
        }

        // ── Stats row builder ──────────────────────────────────────────────────

        private static void BuildStatsRow(VisualElement container, SaveFileInfo info)
        {
            container.Clear();

            // Settlement name (present once the player founds a settlement).
            if (!string.IsNullOrEmpty(info.SettlementName))
            {
                AddStat(container, info.SettlementName);
                AddDot(container);
            }

            // Playtime as a compact day/hour/minute duration via the shared formatter. The
            // last-played date sits in the right meta column (BindItemTemplate), so this center
            // stats row ends at playtime with no trailing separator dot. Compact preset renders
            // "45m" / "3h 05m" / "3d 18h" / "50d 00h"; pass a PlaytimeFormatOptions for variants.
            AddStat(container, PlaytimeFormat.Format(info.PlaytimeSeconds));
        }

        private static void AddStat(VisualElement row, string text)
        {
            var label = new Label(text);
            label.AddToClassList("save-list__item-stat");
            row.Add(label);
        }

        private static void AddDot(VisualElement row)
        {
            var dot = new VisualElement();
            dot.AddToClassList("save-list__item-dot");
            row.Add(dot);
        }

        // ── Selection + footer action handlers ─────────────────────────────────

        /// <summary>
        /// Tracks the row selected in the ListView and enables/disables the footer
        /// buttons accordingly. Fired by <c>ListView.selectionChanged</c> on every
        /// selection change, including clears (empty enumerable → no selection).
        /// </summary>
        private void OnListSelectionChanged(IEnumerable<object> selectedItems)
        {
            // SelectionType.Single means at most one item; take the first and
            // stop. SaveFileInfo is a record (reference type), so a null result
            // means "no selection" (empty enumerable, e.g. after ClearSelection).
            SaveFileInfo selected = null;
            foreach (object item in selectedItems)
            {
                selected = item as SaveFileInfo;
                break;
            }

            if (selected != null)
            {
                selectedSaveId = selected.SaveId;
                deleteButton.SetEnabled(true);
                loadButton.SetEnabled(true);
            }
            else
            {
                selectedSaveId = null;
                deleteButton.SetEnabled(false);
                loadButton.SetEnabled(false);
            }
        }

        /// <summary>
        /// Footer "Load Selected" click. Loads the currently-selected save via the
        /// caller's load callback (set by SaveListPopupFactory) then closes — the
        /// same behaviour the old per-row Load button had, preserving
        /// LoginView.Steam.cs's onLoadSelected → LoadSaveAsync + LoginAsync flow.
        /// </summary>
        private void OnFooterLoadClicked()
        {
            // Guard: button is disabled without a selection, but check defensively.
            if (selectedSaveId == null)
            {
                return;
            }

            currentViewModel?.OnLoadClicked?.Invoke(selectedSaveId.Value);
            RequestClose();
        }

        /// <summary>
        /// Footer "Delete" click. Confirms via the sub-popup, deletes the selected
        /// save, notifies the caller, refreshes the list, then clears the
        /// selection so the now-deleted row's id can no longer be acted upon.
        /// </summary>
        private void OnFooterDeleteClicked()
        {
            // Button is disabled without a selection; check defensively.
            if (selectedSaveId == null)
            {
                return;
            }

            // Snapshot the id + token at click time; the async flow must act on the
            // selection that was current when the button was pressed.
            OnDeleteSelectedAsync(selectedSaveId.Value, openCts.Token).Forget();
        }

        private async UniTaskVoid OnDeleteSelectedAsync(
            SaveId saveId, CancellationToken ct)
        {
            // Guard: if the confirm popup was never assigned, skip confirmation
            // to avoid silent no-ops. This should not happen in production since
            // SaveListPopupFactory always calls SetConfirmDeletePopup().
            if (confirmDeletePopup == null)
            {
                Debug.LogError(
                    "[SaveListView] ConfirmPopupView was not set by " +
                    "SaveListPopupFactory. Call SetConfirmDeletePopup() before opening.");
                return;
            }

            bool confirmed;
            try
            {
                // Reusable confirm dialog: labels are passed here (hardcoded
                // English — this login screen is pre-localization) so the dialog
                // never renders an empty card from unbound LocalizedStrings.
                confirmed = await confirmDeletePopup.OpenAsync(
                        "Delete Save",
                        "Delete this save? This cannot be undone.",
                        "Delete",
                        "Cancel")
                    .AttachExternalCancellation(ct);
            }
            catch (OperationCanceledException)
            {
                return;
            }

            if (!confirmed)
            {
                return;
            }

            await currentViewModel.DeleteAsync(saveId, ct);

            // Notify caller (e.g. so LoginView.Steam.cs can update Continue
            // button visibility after a deletion).
            currentViewModel.OnDeleteClicked?.Invoke(saveId);

            // Rebuild the list to reflect the deleted row, then clear the
            // selection + disable the footer buttons so the deleted id is no
            // longer actionable.
            RefreshView();
            ClearSelection();
        }

        /// <summary>
        /// Clears the ListView selection, resets <see cref="selectedSaveId"/>, and
        /// disables both footer buttons. Called on open and after a delete so a
        /// re-open never carries a stale selection.
        /// </summary>
        private void ClearSelection()
        {
            // ClearSelection fires selectionChanged with an empty enumerable when
            // a selection existed; the handler then resets state. Set the fields
            // explicitly too so the case where nothing was selected (no event) is
            // also covered.
            listView?.ClearSelection();
            selectedSaveId = null;
            deleteButton?.SetEnabled(false);
            loadButton?.SetEnabled(false);
        }

        // ── View refresh helpers ───────────────────────────────────────────────

        /// <summary>
        /// Public refresh entry point called by
        /// <see cref="Factories.SaveListPopupFactory"/> after the async
        /// (encrypted-DB cold) load populates the bound ViewModel's
        /// <see cref="SaveListViewModel.Items"/>. Repaints the list from the
        /// now-populated source. Selection stays cleared (the factory only calls
        /// this once items have arrived; no row is auto-selected — see
        /// <see cref="OnListSelectionChanged"/>), so the footer buttons remain
        /// disabled until the user clicks a row.
        /// </summary>
        public void RefreshList()
        {
            // The async load has completed; allow the empty-state message to show
            // from now on (instant-open suppressed it while loading).
            itemsLoaded = true;
            RefreshView();
        }

        private void RefreshView()
        {
            if (currentViewModel == null)
            {
                return;
            }

            RefreshTitle();

            bool hasItems = currentViewModel.Items.Count > 0;

            // Show the empty-state message ONLY after the async load has completed
            // (itemsLoaded) AND there are genuinely no saves. During the instant-
            // open loading window itemsLoaded is false, so the empty panel fills in
            // silently instead of flashing "No saved games" before the saves arrive.
            bool showEmpty = itemsLoaded && !hasItems;
            if (emptyStateLabel != null)
            {
                emptyStateLabel.style.display =
                    showEmpty ? DisplayStyle.Flex : DisplayStyle.None;
                // Same rationale as RefreshTitle: the emptyLabelString
                // LocalizedString is currently unbound, so without a hardcoded
                // default the empty state would render no message at all. A
                // later CommonUI binding fills .text via OnEmptyLabelChanged
                // and this guard then no-ops.
                if (showEmpty && string.IsNullOrEmpty(emptyStateLabel.text))
                {
                    emptyStateLabel.text = "No saved games";
                }
            }

            // Hide the ListView entirely while the empty state is shown so the
            // empty label (flex-grow: 1, centered both axes in USS) can fill the
            // panel and sit dead-center instead of being pushed to the top by the
            // flex-grow ListView above it. Restore the ListView when there are
            // items to display.
            if (listView != null)
            {
                listView.style.display =
                    showEmpty ? DisplayStyle.None : DisplayStyle.Flex;
            }

            // Assign the list source and rebuild the virtualized rows.
            listView.itemsSource =
                currentViewModel.Items as System.Collections.IList;
            listView.Rebuild();

            // Scroll to the first item so the most-recently-played save is
            // visible immediately. Guard on list having items — ScrollToItem
            // on an empty list is a no-op in some Unity versions but may log
            // a warning; skip it explicitly.
            if (currentViewModel.Items.Count > 0)
            {
                listView.ScrollToItem(0);
            }
        }

        private void RefreshTitle()
        {
            if (titleLabel == null || currentViewModel == null)
            {
                return;
            }

            // Prefer the localized string for the current mode; fall back to a
            // hardcoded English default when the LocalizedString is unbound or
            // has not resolved yet. The old LoadGamePopupView hardcoded its
            // "Load Game" title (this login screen is English-only / pre-loc),
            // so this fallback restores that behavior and survives the
            // currently-unbound prefab fields. If a CommonUI key is later wired
            // to titleLoadGame/titleManageSaves, StringChanged fills the cache
            // and the localized value takes precedence.
            string localized = currentViewModel.Mode == SaveListMode.ManageSaves
                ? cachedTitleManageSaves
                : cachedTitleLoadGame;
            titleLabel.text = !string.IsNullOrEmpty(localized)
                ? localized
                : (currentViewModel.Mode == SaveListMode.ManageSaves
                    ? "Manage Saves"
                    : "Load Game");
        }

        // ── LocalizedString callbacks ──────────────────────────────────────────

        private void OnTitleLoadGameChanged(string value)
        {
            cachedTitleLoadGame = value;
            RefreshTitle();
        }

        private void OnTitleManageSavesChanged(string value)
        {
            cachedTitleManageSaves = value;
            RefreshTitle();
        }

        private void OnEmptyLabelChanged(string value)
        {
            if (emptyStateLabel != null)
            {
                emptyStateLabel.text = value;
            }
        }
    }
}
#endif
