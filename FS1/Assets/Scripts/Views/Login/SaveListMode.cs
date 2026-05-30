#if FS1_INCLUDE_LOCALBACKEND
namespace FS1.Views.Login
{
    /// <summary>
    /// Controls which title and action set <see cref="SaveListView"/> displays.
    /// <para>- <see cref="LoadGame"/>: shown from the Steam login screen; the
    ///   user picks a save to load and immediately enter the game.</para>
    /// <para>- <see cref="ManageSaves"/>: shown when the 100-save cap is hit
    ///   during New Game; user deletes old saves to free a slot.</para>
    /// </summary>
    public enum SaveListMode
    {
        LoadGame,
        ManageSaves,
    }
}
#endif
