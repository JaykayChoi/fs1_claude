#if FS1_INCLUDE_LOCALBACKEND
using System;
using System.Collections.Generic;
using FS1.Backend.Dto;
using FS1.Cms;

namespace FS1.Backend.Local
{
    // What kind of rdb persistence a RefreshInnCrews call needs (the localbackend mirror of genv
    // EPortDirty). The backend persists when dirty != None BEFORE returning.
    public enum EPortDirty { None, Insert, Update }

    // The Port domain's in-memory authoritative model — the localbackend mirror of lobbyd's genv
    // FPort store (genv/port.go). Holds one entry per port the user has inn data for, and owns
    // the inn (여관) generation algorithm, ALGORITHM-IDENTICAL to the server's createPortInn (it
    // picks the same way, filters the same way) though NOT output-identical (independent RNG).
    //
    // PLAIN — no Secure*: the inn data (which crews are offered, when it was generated) is not a
    // cheat-relevant amount/cap/level (the THIN-PLAIN case, like LocalCrewModel). The hire COST
    // is validated against the Secure* LocalItemModel, not against this model.
    //
    // CMS is kept OUT of this model (it is a plain DI singleton): the backend supplies the
    // candidate crew_no list (from cms.Port[portNo].RegionNoRow.CrewNoRows) and the `owned`
    // predicate (from LocalCrewModel), exactly the inputs the genv createPortInn reads.
    public sealed class LocalPortModel
    {
        // One port's inn snapshot. InnUpdatedSec is unix seconds (offline wall-clock); InnCrews
        // holds up to 3 hireable crew_nos. Field names are IDENTICAL to the Go FPortData
        // (InnUpdatedSec / InnCrews) for Go↔C# parity.
        internal sealed class PortDataEntry
        {
            public long InnUpdatedSec;
            public List<int> InnCrews = new List<int>();

            // Bitmask over InnCrews slots: bit i set ⇒ InnCrews[i] was hire-attempted and left the
            // inn (hidden from the client, still holds the port for cross-port dedup until reset).
            // Set on BOTH outcomes: a FAILED hire (crew leaves un-owned — flag is the only thing
            // hiding it) and a SUCCESSFUL hire (redundant — owned-filter already hides it — but
            // recorded so the row reflects the removal). Reset to 0 on regeneration. Persisted in
            // ports.inn_hired_flags. Mirror of go FPortData.HiredFlags.
            public int HiredFlags;

            // The InnCrews index of crewNo, or -1 if not in the inn.
            public int CrewSlot(int crewNo)
            {
                for (int i = 0; i < InnCrews.Count; i++)
                {
                    if (InnCrews[i] == crewNo)
                    {
                        return i;
                    }
                }
                return -1;
            }

            // Whether crewNo's slot carries the failed-hire flag (the crew left the inn).
            public bool IsCrewConsumed(int crewNo)
            {
                int i = CrewSlot(crewNo);
                return i >= 0 && (HiredFlags & (1 << i)) != 0;
            }

            // Set the failed-hire flag for crewNo's slot (no-op if absent). Caller persists.
            public void MarkCrewConsumed(int crewNo)
            {
                int i = CrewSlot(crewNo);
                if (i >= 0)
                {
                    HiredFlags |= 1 << i;
                }
            }

            // The HiredFlags VALUE after marking crewNo's slot consumed, WITHOUT mutating (for the
            // mutate-after-commit hire path: compute → persist in the tx → apply on success).
            public int FlagsAfterConsume(int crewNo)
            {
                int i = CrewSlot(crewNo);
                return i >= 0 ? (HiredFlags | (1 << i)) : HiredFlags;
            }
        }

        private readonly Dictionary<int, PortDataEntry> ports = new Dictionary<int, PortDataEntry>();
        private readonly Random rng = new Random();

        // The save id this model was last loaded for — the localbackend freshness stamp (mirrors
        // LocalItemModel/LocalFacilityModel.LoadedForSaveId).
        public SaveId? LoadedForSaveId { get; private set; }

        // CLEAR-THEN-LOAD the active save's port rows (never append, so a save switch cannot
        // leave stale entries). Each row carries port_no, inn_updated_unix_sec, and the 3 inn_crew_no
        // columns (zeros dropped).
        public void LoadFrom(IEnumerable<PortRow> rows, SaveId? loadedForSaveId)
        {
            ports.Clear();
            foreach (PortRow row in rows)
            {
                var entry = new PortDataEntry
                {
                    InnUpdatedSec = row.InnUpdatedUnixSec,
                    HiredFlags = row.InnHiredFlags,
                };
                AddCrewIfValid(entry.InnCrews, row.InnCrewNo1);
                AddCrewIfValid(entry.InnCrews, row.InnCrewNo2);
                AddCrewIfValid(entry.InnCrews, row.InnCrewNo3);
                ports[row.PortNo] = entry;
            }
            LoadedForSaveId = loadedForSaveId;
        }

        // The in-memory entry for a port (null if absent). Used by the backend to read the
        // freshly-refreshed data for persistence + DTO mapping.
        internal PortDataEntry Get(int portNo)
        {
            ports.TryGetValue(portNo, out PortDataEntry entry);
            return entry;
        }

        // PURE read of the current inn snapshot — NEVER mutates `ports`. crew/hire validation
        // uses this (not RefreshInnCrews) so a hire can never trigger an inn regen. Returns the
        // current crews, the snapshot time, and whether an entry exists AND is still valid.
        public bool PeekInnCrews(int portNo, long nowSec, out IReadOnlyList<int> innCrews, out long innUpdatedSec)
        {
            if (ports.TryGetValue(portNo, out PortDataEntry entry))
            {
                innCrews = entry.InnCrews;
                innUpdatedSec = entry.InnUpdatedSec;
                return InnValid(entry.InnUpdatedSec, nowSec);
            }
            innCrews = Array.Empty<int>();
            innUpdatedSec = 0;
            return false;
        }

        // The MUTATING inn path, used by crew/port_status ONLY. Missing port → createPort
        // (Insert); expired inn → createPortInn (Update); valid → None. candidateCrewNos is the
        // port's region crew list (from CMS); owned reports whether the user owns a crew. When
        // dirty != None the caller MUST persist the returned entry before responding.
        internal PortDataEntry RefreshInnCrews(
            int portNo, long nowSec, IReadOnlyList<int> candidateCrewNos, Func<int, bool> owned,
            out EPortDirty dirty)
        {
            if (!ports.TryGetValue(portNo, out PortDataEntry entry))
            {
                entry = new PortDataEntry();
                ports[portNo] = entry;
                CreatePortInn(portNo, entry, nowSec, candidateCrewNos, owned);
                dirty = EPortDirty.Insert;
                return entry;
            }
            if (!InnValid(entry.InnUpdatedSec, nowSec))
            {
                CreatePortInn(portNo, entry, nowSec, candidateCrewNos, owned);
                dirty = EPortDirty.Update;
                return entry;
            }
            dirty = EPortDirty.None;
            return entry;
        }

        // Forces the port's inn to the single tutorial crew (CrewNoTutorial) with a zeroed
        // timestamp — the localbackend mirror of genv FPort.ForceTutorialInn, used while the owned
        // crew count is 2. InnUpdatedSec=0 reads as expired the moment the player leaves the
        // tutorial, so the next normal RefreshInnCrews regenerates it. Reports whether the row
        // changed (so the caller persists). Clears HiredFlags.
        internal PortDataEntry ForceTutorialInn(int portNo, out EPortDirty dirty)
        {
            int tut = CrewNoTutorial.Value;
            if (!ports.TryGetValue(portNo, out PortDataEntry existing))
            {
                existing = new PortDataEntry { InnUpdatedSec = 0, HiredFlags = 0 };
                existing.InnCrews.Add(tut);
                ports[portNo] = existing;
                dirty = EPortDirty.Insert;
                return existing;
            }
            if (existing.InnUpdatedSec == 0 && existing.HiredFlags == 0 &&
                existing.InnCrews.Count == 1 && existing.InnCrews[0] == tut)
            {
                dirty = EPortDirty.None;
                return existing;
            }
            existing.InnUpdatedSec = 0;
            existing.HiredFlags = 0;
            existing.InnCrews = new List<int> { tut };
            dirty = EPortDirty.Update;
            return existing;
        }

        // (Re)generates the inn crew snapshot for portNo IN PLACE — the localbackend mirror of the
        // server createPortInn (genv/port.go):
        //   1. pick up to 3 DISTINCT random crew_nos from candidateCrewNos,
        //   2. drop any the user already owns,
        //   3. drop any crew_no shown at ANY OTHER still-valid port's inn (self-excluded),
        //   4. the remainder (possibly EMPTY — intended) becomes InnCrews; InnUpdatedSec = now.
        // Algorithm-identical to the server; only the random PICK differs (independent RNG).
        private void CreatePortInn(
            int portNo, PortDataEntry entry, long nowSec,
            IReadOnlyList<int> candidateCrewNos, Func<int, bool> owned)
        {
            // 1. up to 3 distinct random picks. FULL Fisher-Yates shuffle of a local copy, then
            //    take the last `takeCount` — a UNIFORM random 3-subset, mirroring go's
            //    rand.Shuffle(len(picks)) + picks[:3] (genv/port.go). The RNG stays independent of
            //    the server (algorithm-identical, NOT output-identical), but the DISTRIBUTION is now
            //    uniform like go (the earlier partial shuffle of only the last 3 slots
            //    under-represented the earliest candidates).
            var picks = new List<int>(candidateCrewNos);
            for (int i = picks.Count - 1; i > 0; i--)
            {
                int j = rng.Next(i + 1);
                (picks[i], picks[j]) = (picks[j], picks[i]);
            }
            int takeCount = picks.Count < 3 ? picks.Count : 3;

            // 3. exclusion set: crew_nos at any OTHER still-valid port inn (self skipped; expired
            //    other-port inns skipped — their crews are stale).
            var excluded = new HashSet<int>();
            foreach (KeyValuePair<int, PortDataEntry> kv in ports)
            {
                if (kv.Key == portNo)
                {
                    continue;
                }
                if (!InnValid(kv.Value.InnUpdatedSec, nowSec))
                {
                    continue;
                }
                foreach (int c in kv.Value.InnCrews)
                {
                    excluded.Add(c);
                }
            }

            // 2 + 3. keep only crews the user doesn't own and that aren't at another port. The
            // whole list is now fully shuffled (above), so the last `takeCount` slots are a uniform
            // random subset.
            var result = new List<int>(takeCount);
            for (int k = 0; k < takeCount; k++)
            {
                int c = picks[picks.Count - 1 - k];
                if (owned(c))
                {
                    continue;
                }
                if (excluded.Contains(c))
                {
                    continue;
                }
                result.Add(c);
            }

            entry.InnCrews = result;
            entry.InnUpdatedSec = nowSec;
            // Fresh inn → no slot has been hire-attempted yet.
            entry.HiredFlags = 0;
        }

        // TEST seam (the editor diagnostics assembly cannot see internals): runs RefreshInnCrews
        // and returns the resulting inn crew_no list (public type) + the dirty kind as an int.
        // Mirrors the facility model's public test-only surface. NOT used by production code.
        public IReadOnlyList<int> RefreshInnCrewsForTest(
            int portNo, long nowSec, IReadOnlyList<int> candidateCrewNos, Func<int, bool> owned,
            out int dirty)
        {
            PortDataEntry data =
                RefreshInnCrews(portNo, nowSec, candidateCrewNos, owned, out EPortDirty d);
            dirty = (int)d;
            return data.InnCrews;
        }

        // TEST seam: forces the tutorial inn and returns (innCrews, innUpdatedSec, dirty). Mirrors
        // RefreshInnCrewsForTest. NOT used by production code.
        public (IReadOnlyList<int> Crews, long UpdatedSec, int Dirty) ForceTutorialInnForTest(int portNo)
        {
            PortDataEntry data = ForceTutorialInn(portNo, out EPortDirty d);
            return (data.InnCrews, data.InnUpdatedSec, (int)d);
        }

        private static void AddCrewIfValid(List<int> list, int crewNo)
        {
            if (crewNo != 0)
            {
                list.Add(crewNo);
            }
        }

        // The inn reset cycle in seconds, from the CMS const (hours). Identical to the server.
        private static long ResetSec() => (long)CrewPortResetCycleHours.Value * 3600L;

        // Strict: an exactly-at-boundary snapshot is already expired (now >= updated + reset).
        private static bool InnValid(long innUpdatedSec, long nowSec) =>
            nowSec < innUpdatedSec + ResetSec();
    }
}
#endif
