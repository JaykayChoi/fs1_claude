#if FS1_INCLUDE_LOCALBACKEND
using FS1.Backend.Dto;
using FS1.Core.Base;

namespace FS1.Backend.Local
{
    // The shared in-memory user-state authority — the localbackend mirror of the go server's
    // session-store user row (genv.FUser / s.Store().User). A DI singleton (like LocalItemModel /
    // LocalFacilityModel): whoever seeds it and whoever reads it operate on the SAME instance, so
    // the count a reader validates against is exactly the one the writer advanced.
    //
    // Holds only homestead_expansion_count today — the one users-row field that is BOTH
    // cheat-relevant (it gates the paid 공관 tile expansion) AND needed cross-domain (the Track
    // world reads it for the ExpandTile quest completion value, exactly as go's
    // wtrack.GetNonAccumulatingValue reads s.Store().User.HomesteadExpansionCount). Cheat-sensitive,
    // so the count is Secure*-wrapped (STEAM_BUILD_MODE.md § Cheat-Defense Layer 2) — never plain.
    //
    // Seed timing (mirrors go's User-loaded-at-session-bootstrap): LocalAuthBackend seeds it at
    // login from users.homestead_expansion_count, so it is populated before any status loader or
    // reward/complete runs. LocalUserBackend also lazy-seeds it on its first ExpandTile (the
    // standalone / test path that never runs a full login) and is the SOLE writer thereafter
    // (SetHomesteadExpansionCount on each expand). Both seed paths guard on LoadedForSaveId, so
    // whoever runs first seeds and the other reuses it; a save switch re-seeds for the new save.
    public sealed class LocalUserModel
    {
        private SecureInt homesteadExpansionCount;

        // The active-save freshness stamp (LocalItemModel.LoadedForSaveId pattern): null until the
        // first seed; a mismatch against backend.ActiveSaveId means a save switch (re-seed needed).
        internal SaveId? LoadedForSaveId { get; private set; }

        // The 공관 소유지 확장 횟수 — the completion value the Track world returns for ExpandTile and
        // the base LocalUserBackend derives the next step from. 0 when never seeded (defensive
        // default; go likewise reads a zero-value User field as 0).
        public int HomesteadExpansionCount => homesteadExpansionCount;

        public bool IsLoadedFor(SaveId saveId)
        {
            return LoadedForSaveId != null && LoadedForSaveId == saveId;
        }

        // Login/first-use load: stamp the count from the users row and mark the model fresh for
        // this save.
        public void Seed(int homesteadExpansionCount, SaveId saveId)
        {
            this.homesteadExpansionCount = (SecureInt)homesteadExpansionCount;
            LoadedForSaveId = saveId;
        }

        // Write-through after a committed expand (LocalUserBackend is the sole caller). The model is
        // already fresh for the active save at this point, so only the value moves.
        public void SetHomesteadExpansionCount(int homesteadExpansionCount)
        {
            this.homesteadExpansionCount = (SecureInt)homesteadExpansionCount;
        }
    }
}
#endif
