using FS1.Core.Base;

namespace FS1.Models.Application
{
    // Which visual palette the persistent HUD should use. Scene-scoped
    // binders call SetTheme on entry; TopBarView and MainView subscribe and
    // toggle USS class modifiers accordingly.
    public enum HudTheme
    {
        Dark,
        Light,
    }

    // Read-only facet — consumed by Views and Scene Binders that only need
    // to react to theme changes.
    public interface IReadOnlyHudThemeState
    {
        IReadOnlyReactiveProperty<HudTheme> CurrentTheme { get; }
    }

    // Writable facet — consumed by Scene LifetimeScopes that set the theme
    // on scene entry via RegisterBuildCallback.
    public interface IHudThemeState : IReadOnlyHudThemeState
    {
        void SetTheme(HudTheme theme);
    }

    // Singleton — ProjectLifetimeScope registers it as both interfaces.
    // Default = Dark (Ocean, Port, Inn, Trade backgrounds are all dark).
    // HomesteadLifetimeScope flips to Light at build time.
    public sealed class HudThemeState : IHudThemeState
    {
        private readonly ReactiveProperty<HudTheme> currentTheme =
            new ReactiveProperty<HudTheme>(HudTheme.Dark);

        public IReadOnlyReactiveProperty<HudTheme> CurrentTheme => currentTheme;

        public void SetTheme(HudTheme theme)
        {
            currentTheme.Value = theme;
        }
    }
}
