namespace FS1.Models.Application
{
    // Result of evaluating a single CMS unlock (UnlockNo). IsUnlocked = the gate is open.
    // IsVisibleWhenLocked mirrors the CMS row's flag and only matters while locked: a
    // locked-but-visible element renders normally and shows the "not yet available" toast on tap.
    public readonly struct UnlockState
    {
        public bool IsUnlocked { get; }
        public bool IsVisibleWhenLocked { get; }

        public UnlockState(bool isUnlocked, bool isVisibleWhenLocked)
        {
            IsUnlocked = isUnlocked;
            IsVisibleWhenLocked = isVisibleWhenLocked;
        }

        // What the player should see: unlocked elements always show; locked elements show only
        // when the CMS row opts into visible-when-locked. UI folds this into its hidden toggle.
        public bool IsVisible => IsUnlocked || IsVisibleWhenLocked;

        public static UnlockState Unlocked => new UnlockState(true, false);

        public static UnlockState Locked(bool visibleWhenLocked) =>
            new UnlockState(false, visibleWhenLocked);
    }
}
