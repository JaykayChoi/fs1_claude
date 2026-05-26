using System;
using System.Collections.Generic;
using FS1.Core.Base;
using UnityEngine.Localization;
using UnityEngine.Localization.Settings;

namespace FS1.Models.Application
{
    // Stack of "HUD overlays" — feature HUDs (Port, Inn, future Trade/Harbor)
    // that take over the TopBar's title + close-button overlay. TopBar reads
    // CurrentTitle / IsActive / and routes its X button click through
    // RequestCloseTop, so it never needs to know which feature is at the top.
    //
    // Each feature's Application Service is responsible for:
    //   - Calling Push / PushLocalized in its Open() and storing the returned
    //     IDisposable scope.
    //   - Disposing that scope in its Close() to pop itself off the stack.
    //   - Passing its Close() (or equivalent) as the onCloseRequested callback
    //     so that the TopBar X button routes back into the correct service.
    //
    // This decouples TopBar from individual feature states (no more
    // IReadOnlyPortHudState / IReadOnlyInnHudState injections on a shared View)
    // and lets a new overlay HUD be added without touching TopBar at all.
    public interface IReadOnlyHudOverlayState
    {
        // True while at least one HUD has pushed an overlay entry. TopBar uses
        // this to toggle the port-center + close-row visibility classes.
        IReadOnlyReactiveProperty<bool> IsActive { get; }

        // Live title text from the top entry. Empty string when the stack is
        // empty. The state internally tracks the top entry's title source so a
        // dynamic title (e.g. PortName changing port-to-port) flows through
        // without TopBar re-subscribing.
        IReadOnlyReactiveProperty<string> CurrentTitle { get; }

        // Currency-pill visibility set declared by whichever HUD is currently
        // on top. When the stack is empty (Main HUD context), this falls back
        // to the default set passed in at construction time (typically `All`).
        // TopBarView subscribes to this and toggles per-pill .hidden classes
        // — same decoupling pattern as CurrentTitle so TopBar still never
        // learns which feature is on top.
        IReadOnlyReactiveProperty<HudCurrencySet> CurrentCurrencies { get; }

        // Whether the current top entry wants the title icon (port-flag)
        // shown. False hides the icon and lets the title label center alone.
        IReadOnlyReactiveProperty<bool> ShowIcon { get; }
    }

    public interface IHudOverlayState : IReadOnlyHudOverlayState
    {
        // Push an entry whose title is sourced from an existing reactive
        // property (e.g. PortHudState.PortName). The returned IDisposable is
        // the entry's scope — disposing it pops only THIS entry, regardless of
        // its current depth in the stack.
        //
        // `currencies` declares which TopBar pills should be visible while
        // this entry is the active top. Defaults to GoldAndGem because the
        // overwhelming majority of overlay HUDs (Port, Inn, Trade, future
        // dialogues) are minimal-currency surfaces — accidentally pushing
        // without specifying a set is safer than accidentally exposing the
        // full Main-HUD pill row inside a focused overlay.
        IDisposable Push(
            IReadOnlyReactiveProperty<string> titleSource,
            Action onCloseRequested,
            HudCurrencySet currencies = HudCurrencySet.GoldAndGem,
            bool showIcon = true);

        // Convenience for fixed localized titles. The state subscribes
        // internally to LocalizationSettings.SelectedLocaleChanged so the
        // displayed text refreshes when the locale flips, without requiring
        // each caller to wire that up. Currency-set semantics match Push().
        IDisposable PushLocalized(
            string tableName,
            string entryKey,
            Action onCloseRequested,
            HudCurrencySet currencies = HudCurrencySet.GoldAndGem,
            bool showIcon = true);

        // Invokes the onCloseRequested callback of the top entry, if any.
        // Wired to TopBar's X button.
        void RequestCloseTop();
    }

    public sealed class HudOverlayState : IHudOverlayState, IDisposable
    {
        // Single linked-node entry that owns its lifecycle. Two flavors:
        //   1. External title source (Push): we just forward ValueChanged.
        //   2. Localized title (PushLocalized): we own an internal
        //      ReactiveProperty that mirrors LocalizationSettings.
        // Either way, Dispose() is the single tear-down point.
        private sealed class Entry : IDisposable
        {
            private readonly HudOverlayState owner;
            private readonly ReactiveProperty<string> ownedSource;
            private readonly string tableName;
            private readonly string entryKey;
            private Action<Locale> localeHandler;
            private bool disposed;

            public IReadOnlyReactiveProperty<string> Source { get; }
            public Action OnClose { get; }

            // Per-entry currency-pill visibility. Captured at Push-time so
            // each HUD owns its own declaration and stack pops automatically
            // restore the lower entry's set (or the state's default).
            public HudCurrencySet Currencies { get; }
            public bool ShowIcon { get; }

            // External-source variant — owner just observes the caller's
            // ReactiveProperty for ValueChanged; no resource owned by Entry.
            public Entry(
                HudOverlayState owner,
                IReadOnlyReactiveProperty<string> source,
                Action onClose,
                HudCurrencySet currencies,
                bool showIcon)
            {
                this.owner = owner;
                Source = source;
                OnClose = onClose;
                Currencies = currencies;
                ShowIcon = showIcon;
            }

            // Localized variant — Entry owns an internal ReactiveProperty fed
            // by LocalizationSettings.SelectedLocaleChanged. The owned source
            // is disposed alongside the locale subscription in Dispose().
            public Entry(
                HudOverlayState owner,
                string tableName,
                string entryKey,
                Action onClose,
                HudCurrencySet currencies,
                bool showIcon)
            {
                this.owner = owner;
                this.tableName = tableName;
                this.entryKey = entryKey;
                ownedSource = new ReactiveProperty<string>(ResolveLocalized());
                Source = ownedSource;
                OnClose = onClose;
                Currencies = currencies;
                ShowIcon = showIcon;

                // Locale-change handler — refreshes the owned source on every
                // SelectedLocaleChanged. Stored in a field so we can detach in
                // Dispose without keeping a captured lambda reference.
                localeHandler = _ => ownedSource.Value = ResolveLocalized();
                LocalizationSettings.SelectedLocaleChanged += localeHandler;
            }

            public void Dispose()
            {
                if (disposed)
                {
                    return;
                }
                disposed = true;
                if (localeHandler != null)
                {
                    LocalizationSettings.SelectedLocaleChanged -= localeHandler;
                    localeHandler = null;
                }
                ownedSource?.Dispose();
                owner.RemoveEntry(this);
            }

            private string ResolveLocalized()
            {
                // Sync lookup: if the localization system isn't ready yet
                // (unlikely after Bootstrap awaits InitializationOperation but
                // defensive nonetheless), returns the fallback string Unity
                // produces for missing entries.
                return LocalizationSettings.StringDatabase
                    .GetLocalizedString(tableName, entryKey);
            }
        }

        // Linked list rather than Stack<T> because Entry.Dispose() can pop
        // from anywhere (not just the top) — e.g. if a service shuts down
        // while another HUD is open. LinkedList.Remove(node) is O(1).
        private readonly LinkedList<Entry> entries = new LinkedList<Entry>();

        private readonly ReactiveProperty<bool> isActive = new ReactiveProperty<bool>(false);
        private readonly ReactiveProperty<string> currentTitle = new ReactiveProperty<string>(string.Empty);

        // The set advertised when the overlay stack is empty — i.e. the
        // Main HUD context. Captured at construction time so Main HUD does
        // not need to push a sentinel entry just to declare its pill set.
        // currentCurrencies is initialized to this value so the first frame
        // already reflects Main HUD even before any HUD touches the state.
        private readonly HudCurrencySet defaultCurrencies;
        private readonly ReactiveProperty<HudCurrencySet> currentCurrencies;
        private readonly ReactiveProperty<bool> showIcon = new ReactiveProperty<bool>(true);

        // Reference to the source we're currently echoing into currentTitle.
        // Tracked separately so we can detach the old ValueChanged handler
        // when the top of the stack changes.
        private IReadOnlyReactiveProperty<string> subscribedTop;

        public IReadOnlyReactiveProperty<bool> IsActive => isActive;
        public IReadOnlyReactiveProperty<string> CurrentTitle => currentTitle;
        public IReadOnlyReactiveProperty<HudCurrencySet> CurrentCurrencies => currentCurrencies;
        public IReadOnlyReactiveProperty<bool> ShowIcon => showIcon;

        // Single ctor — uses HudCurrencySet.All for the empty-stack (Main
        // HUD) case. Kept parameter-less so VContainer can resolve the
        // singleton without needing to register HudCurrencySet itself. If a
        // scene ever needs a different Main-HUD default, factor this into a
        // small config interface and inject that — don't reintroduce a
        // parameter-taking ctor here.
        public HudOverlayState()
        {
            defaultCurrencies = HudCurrencySet.All;
            currentCurrencies = new ReactiveProperty<HudCurrencySet>(defaultCurrencies);
        }

        public IDisposable Push(
            IReadOnlyReactiveProperty<string> titleSource,
            Action onCloseRequested,
            HudCurrencySet currencies = HudCurrencySet.GoldAndGem,
            bool showIcon = true)
        {
            if (titleSource == null)
            {
                throw new ArgumentNullException(nameof(titleSource));
            }
            var entry = new Entry(this, titleSource, onCloseRequested, currencies, showIcon);
            AddEntry(entry);
            return entry;
        }

        public IDisposable PushLocalized(
            string tableName,
            string entryKey,
            Action onCloseRequested,
            HudCurrencySet currencies = HudCurrencySet.GoldAndGem,
            bool showIcon = true)
        {
            if (string.IsNullOrEmpty(tableName))
            {
                throw new ArgumentNullException(nameof(tableName));
            }
            if (string.IsNullOrEmpty(entryKey))
            {
                throw new ArgumentNullException(nameof(entryKey));
            }
            var entry = new Entry(this, tableName, entryKey, onCloseRequested, currencies, showIcon);
            AddEntry(entry);
            return entry;
        }

        public void RequestCloseTop()
        {
            // No-op when the stack is empty so TopBar's X button is safe to
            // click even between an Inn close and the next Port open.
            if (entries.Count == 0)
            {
                return;
            }
            entries.Last.Value.OnClose?.Invoke();
        }

        public void Dispose()
        {
            // Best-effort tear-down: pop entries from top to bottom. Each
            // Entry.Dispose calls back into RemoveEntry which mutates the
            // list, so we re-check Count on every iteration.
            while (entries.Count > 0)
            {
                entries.Last.Value.Dispose();
            }
            isActive.Dispose();
            currentTitle.Dispose();
            currentCurrencies.Dispose();
            showIcon.Dispose();
        }

        private void AddEntry(Entry entry)
        {
            entries.AddLast(entry);
            RefreshTop();
        }

        // Called by Entry.Dispose. Safe to invoke even if `entry` is no longer
        // in the list (e.g. duplicate Dispose) — LinkedList.Remove returns
        // false silently in that case.
        private void RemoveEntry(Entry entry)
        {
            entries.Remove(entry);
            RefreshTop();
        }

        private void RefreshTop()
        {
            // Detach from the previously-top source so currentTitle stops
            // mirroring it. Critical to avoid a leak where a popped entry's
            // ReactiveProperty keeps publishing into us.
            if (subscribedTop != null)
            {
                subscribedTop.ValueChanged -= OnTopSourceChanged;
                subscribedTop = null;
            }

            if (entries.Count == 0)
            {
                isActive.Value = false;
                currentTitle.Value = string.Empty;
                // Fall back to the Main-HUD set when nothing is on top.
                // ReactiveProperty's Value setter is a no-op when the value
                // matches, so this won't churn subscribers if Main HUD was
                // already in effect.
                currentCurrencies.Value = defaultCurrencies;
                showIcon.Value = true;
                return;
            }

            Entry top = entries.Last.Value;
            subscribedTop = top.Source;
            subscribedTop.ValueChanged += OnTopSourceChanged;
            currentTitle.Value = subscribedTop.Value;
            currentCurrencies.Value = top.Currencies;
            showIcon.Value = top.ShowIcon;
            isActive.Value = true;
        }

        private void OnTopSourceChanged(string newValue)
        {
            currentTitle.Value = newValue;
        }
    }
}
