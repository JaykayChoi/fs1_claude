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
    // IReadOnlyPortHudState / IReadOnlyMailHudState injections on a shared View)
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

        // Chrome-region visibility set declared by whichever entry is on top
        // (a focused overlay HUD, or the base entry installed by the active
        // root HUD). HudChromeView subscribes to this and toggles per-region
        // .hidden — same decoupling pattern as CurrentCurrencies. Empty
        // (HudChromeSet.None) until a root HUD installs its base entry.
        IReadOnlyReactiveProperty<HudChromeSet> CurrentChrome { get; }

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
            HudChromeSet chrome = HudChromeSet.None,
            bool showIcon = true);

        // Convenience for fixed localized titles. The state subscribes
        // internally to LocalizationSettings.SelectedLocaleChanged so the
        // displayed text refreshes when the locale flips, without requiring
        // each caller to wire that up. Currency/chrome-set semantics match
        // Push(); chrome defaults to None so a focused overlay hides all
        // chrome unless it opts a region back in.
        IDisposable PushLocalized(
            string tableName,
            string entryKey,
            Action onCloseRequested,
            HudCurrencySet currencies = HudCurrencySet.GoldAndGem,
            HudChromeSet chrome = HudChromeSet.None,
            bool showIcon = true);

        // Install the base entry for the active ROOT HUD (Homestead / Ocean).
        // Unlike Push, the base advertises a currency + chrome set but claims
        // no title / close button / icon, and never makes the overlay row
        // active. It sits at the BOTTOM of the stack, so any feature overlay
        // pushed on top temporarily overrides the advertised sets, and popping
        // that overlay restores the base — reusing the same RefreshTop
        // pop-restore machinery as feature entries. The active root installs
        // it in OnEnter and disposes the returned scope in OnLeave, so exactly
        // one base entry exists at a time (the coordinator's swap calls
        // OnLeave before OnEnter). This is the per-scene replacement for the
        // old hard-coded empty-stack default and avoids a mutable shared field
        // that two root HUDs would clobber.
        IDisposable PushBase(HudCurrencySet currencies, HudChromeSet chrome);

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

            // Per-entry currency-pill + chrome-region visibility. Captured at
            // Push-time so each HUD owns its own declaration and stack pops
            // automatically restore the lower entry's set (or the base entry).
            public HudCurrencySet Currencies { get; }
            public HudChromeSet Chrome { get; }
            public bool ShowIcon { get; }

            // True for the root HUD's base entry: advertises currency + chrome
            // only, no title / close / icon, never makes the overlay active.
            // Always installed at the bottom of the stack.
            public bool IsBase { get; }

            // Base variant — root HUD's currency + chrome advertisement. No
            // title source, no close, no locale subscription.
            public Entry(
                HudOverlayState owner,
                HudCurrencySet currencies,
                HudChromeSet chrome)
            {
                this.owner = owner;
                Source = null;
                OnClose = null;
                Currencies = currencies;
                Chrome = chrome;
                ShowIcon = false;
                IsBase = true;
            }

            // External-source variant — owner just observes the caller's
            // ReactiveProperty for ValueChanged; no resource owned by Entry.
            public Entry(
                HudOverlayState owner,
                IReadOnlyReactiveProperty<string> source,
                Action onClose,
                HudCurrencySet currencies,
                HudChromeSet chrome,
                bool showIcon)
            {
                this.owner = owner;
                Source = source;
                OnClose = onClose;
                Currencies = currencies;
                Chrome = chrome;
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
                HudChromeSet chrome,
                bool showIcon)
            {
                this.owner = owner;
                this.tableName = tableName;
                this.entryKey = entryKey;
                ownedSource = new ReactiveProperty<string>(ResolveLocalized());
                Source = ownedSource;
                OnClose = onClose;
                Currencies = currencies;
                Chrome = chrome;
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

        // Currency + chrome advertised to TopBarView / HudChromeView. Both
        // start at None: nothing is shown until a root HUD installs its base
        // entry via PushBase (replacing the old hard-coded empty-stack
        // default, which could not differ per scene). The bottom-most base
        // entry then drives these whenever no feature overlay is on top.
        private readonly ReactiveProperty<HudCurrencySet> currentCurrencies =
            new ReactiveProperty<HudCurrencySet>(HudCurrencySet.None);
        private readonly ReactiveProperty<HudChromeSet> currentChrome =
            new ReactiveProperty<HudChromeSet>(HudChromeSet.None);
        private readonly ReactiveProperty<bool> showIcon = new ReactiveProperty<bool>(true);

        // Reference to the source we're currently echoing into currentTitle.
        // Tracked separately so we can detach the old ValueChanged handler
        // when the top of the stack changes.
        private IReadOnlyReactiveProperty<string> subscribedTop;

        public IReadOnlyReactiveProperty<bool> IsActive => isActive;
        public IReadOnlyReactiveProperty<string> CurrentTitle => currentTitle;
        public IReadOnlyReactiveProperty<HudCurrencySet> CurrentCurrencies => currentCurrencies;
        public IReadOnlyReactiveProperty<HudChromeSet> CurrentChrome => currentChrome;
        public IReadOnlyReactiveProperty<bool> ShowIcon => showIcon;

        // Parameter-less so VContainer can resolve the singleton without
        // registering HudCurrencySet/HudChromeSet. The per-scene base set is
        // installed at runtime by the active root HUD through PushBase — a
        // stack-owned entry rather than a mutable default field (two root HUDs
        // would clobber a shared field).
        public HudOverlayState()
        {
        }

        public IDisposable Push(
            IReadOnlyReactiveProperty<string> titleSource,
            Action onCloseRequested,
            HudCurrencySet currencies = HudCurrencySet.GoldAndGem,
            HudChromeSet chrome = HudChromeSet.None,
            bool showIcon = true)
        {
            if (titleSource == null)
            {
                throw new ArgumentNullException(nameof(titleSource));
            }
            var entry = new Entry(this, titleSource, onCloseRequested, currencies, chrome, showIcon);
            AddEntry(entry);
            return entry;
        }

        public IDisposable PushLocalized(
            string tableName,
            string entryKey,
            Action onCloseRequested,
            HudCurrencySet currencies = HudCurrencySet.GoldAndGem,
            HudChromeSet chrome = HudChromeSet.None,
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
            var entry = new Entry(this, tableName, entryKey, onCloseRequested, currencies, chrome, showIcon);
            AddEntry(entry);
            return entry;
        }

        public IDisposable PushBase(HudCurrencySet currencies, HudChromeSet chrome)
        {
            var entry = new Entry(this, currencies, chrome);
            // Base always sits at the bottom so any feature overlay pushed
            // later (AddLast) is on top and overrides the advertised sets.
            entries.AddFirst(entry);
            RefreshTop();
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
            currentChrome.Dispose();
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
                // No base installed yet (before the first root HUD enters).
                // Advertise nothing — TopBar/HudChrome show no pills/regions.
                isActive.Value = false;
                currentTitle.Value = string.Empty;
                currentCurrencies.Value = HudCurrencySet.None;
                currentChrome.Value = HudChromeSet.None;
                showIcon.Value = true;
                return;
            }

            Entry top = entries.Last.Value;

            // Currency + chrome always come from the topmost entry, whether
            // that is a feature overlay or (when no overlay is open) the base.
            currentCurrencies.Value = top.Currencies;
            currentChrome.Value = top.Chrome;

            if (top.IsBase)
            {
                // Only the base remains: no overlay title / close / icon.
                // ReactiveProperty's Value setter is a no-op on equal values,
                // so this won't churn subscribers across overlay open/close.
                currentTitle.Value = string.Empty;
                showIcon.Value = false;
                isActive.Value = false;
                return;
            }

            subscribedTop = top.Source;
            subscribedTop.ValueChanged += OnTopSourceChanged;
            currentTitle.Value = subscribedTop.Value;
            showIcon.Value = top.ShowIcon;
            isActive.Value = true;
        }

        private void OnTopSourceChanged(string newValue)
        {
            currentTitle.Value = newValue;
        }
    }
}
