#if FS1_INCLUDE_LOCALBACKEND
using FS1.Backend.Dto;

namespace FS1.Backend.Local
{
    // The localbackend mirror of go's store-completeness latch (genv.FStore.IsComplete +
    // rtutil.RevalidateStoreComplete / ValidateStoreComplete, go/lobbyd/route/rtutil/rtutil.go).
    //
    // go gates every mutation handler that reads the in-memory FStore on a single
    // store.IsComplete bool — latched true by the LAST login-sweep step (track/status ->
    // RevalidateStoreComplete) once every domain store has loaded. It is a DEFENSIVE
    // ASSERTION: a mutation that somehow ran before the client finished its login status
    // sweep must not read a half-loaded store (a nil Crew, a Facility whose derived
    // assigned_crew_no was never filled). In a correct flow it never fires.
    //
    // localbackend LocalPostLoginGameStateLoader runs the six domain loaders (Item / Crew /
    // Facility / Fleet / Mail / Track, Order 0..5) and calls MarkComplete AFTER the loop —
    // the localbackend analogue of go's last-loader latch (placed after the whole loop rather
    // than inside the final loader so it is robust to a future Order change; a loader that
    // throws aborts LoadAllAsync before the mark, leaving the store incomplete, which is
    // correct).
    //
    // KEYED BY SAVE ID so a user switch needs no explicit reset: until the new save's sweep
    // marks it, IsComplete for the new ActiveSaveId is false (the stored id is the previous
    // save's), exactly as go starts each session's FStore with IsComplete = false.
    //
    // Consumer: the model-less mutation backends (LocalPrologueBackend). A backend that
    // owns a domain model gates on ITS OWN model's freshness (model.LoadedForSaveId ==
    // ActiveSaveId, the established per-domain freshness guard) and does NOT need this. The
    // prologue path reads NO in-memory model (it reads/writes the users.is_prologue_seen row
    // straight through the Save DB), so it has nothing of its own to gate on — this aggregate
    // latch IS its localbackend ValidateStoreComplete, mirroring why go routes prologue through the
    // shared gate. Nickname is intentionally NOT a consumer: go EXPLICITLY EXEMPTS
    // registerNickname from the gate (it runs during onboarding BEFORE the sweep, so gating it
    // would reject every fresh registration — see go/lobbyd/route/user/nickname.go), and
    // LocalUserBackend stays ungated to match.
    public sealed class LocalStoreCompletion
    {
        private SaveId? completedForSaveId;

        // Latch completion for saveId — called by LocalPostLoginGameStateLoader once every
        // status loader has run for the active save (the localbackend last-loader latch).
        public void MarkComplete(SaveId saveId)
        {
            this.completedForSaveId = saveId;
        }

        // True once the login status sweep finished for saveId. Keyed by save id so a stale
        // completion latched for a PRIOR user never reads as complete for the current save
        // (the user-switch safety that lets this carry no explicit reset).
        public bool IsComplete(SaveId saveId)
        {
            return this.completedForSaveId == saveId;
        }
    }
}
#endif
