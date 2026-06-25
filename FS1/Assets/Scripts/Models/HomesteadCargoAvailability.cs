using FS1.Cms;
using FS1.Network;

namespace FS1.Models
{
    /// <summary>
    /// THE single client-side judgment for "how much of an item the player can spend at the
    /// homestead right now" — the warehouse stock PLUS, when the first fleet is moored at the
    /// homestead port, that fleet's hold (선창) cargo. The server (online) / LocalFacilityBackend
    /// (localbackend) actually performs the 선창 fallback draw when settlement stock is short; this
    /// helper exists ONLY so the client can DISPLAY that combined availability (e.g. red-coloring
    /// a cost that the player cannot afford from warehouse stock alone but CAN afford once the
    /// docked hold is counted). It is display-only and never mutates a store or sends a request —
    /// the backend stays authoritative for the actual consume + cargo fallback.
    ///
    /// "Docked-aware": the hold only counts toward availability while the fleet is physically at
    /// the homestead (정착지) port, because that is the exact condition under which the authority
    /// allows the 선창 fallback. Away from home the combined amount collapses to warehouse stock,
    /// matching what the server would actually be able to draw from.
    ///
    /// Centralizing both the docking judgment and the combined-sum here keeps a single source of
    /// truth: <see cref="StoragePopupViewModel"/> delegates its own docking check here, and the
    /// material/cost red checks (production popup, build catalog) read <see cref="CombinedOwned"/>.
    /// </summary>
    public static class HomesteadCargoAvailability
    {
        /// <summary>
        /// True ONLY when the first fleet is moored at the homestead port (정착지, port 1) — i.e.
        /// stationary AND within the port's dock radius — via the shared
        /// <see cref="FleetDockStatus.IsDockedAtPort"/> judgment (the same one the homestead
        /// dock-ship visual and the Ocean 귀항 gate use). With no fleet, no CMS provider, or no
        /// homestead port row loaded this reads as "not home", the correct default before
        /// fleet/CMS data is present.
        /// </summary>
        public static bool IsFirstFleetAtHomestead(IFleetStore fleetStore, ICmsProvider cms)
        {
            Fleet first = fleetStore?.FirstFleet;
            if (first == null)
            {
                return false;
            }
            CmsPortRow homePort = cms?.GetPort(PortNoHomestead.Value);
            if (homePort == null)
            {
                return false;
            }
            // Plain stationary judgment. HomesteadArrivalCommitter proactively commits Pos == Target
            // on homecoming even outside the Ocean scene, so the shared IsDockedAtPort check is
            // accurate here — no clock-arrival workaround is needed.
            return FleetDockStatus.IsDockedAtPort(first, homePort.PosX, homePort.PosY);
        }

        /// <summary>
        /// Total of <paramref name="itemNo"/> the player could spend at the homestead right now:
        /// the warehouse-held amount (<see cref="IItemStore.GetItemAmount"/>) plus, when the first
        /// fleet is docked at home, the amount carried in that fleet's hold. Away from home (or
        /// with no fleet/CMS) only the warehouse stock counts — exactly the pool the authority can
        /// draw from in each case. Display-only; the backend re-validates on the actual consume.
        /// </summary>
        public static long CombinedOwned(
            IItemStore itemStore, IFleetStore fleetStore, ICmsProvider cms, ItemNo itemNo)
        {
            long owned = itemStore?.GetItemAmount(itemNo) ?? 0;
            if (!IsFirstFleetAtHomestead(fleetStore, cms))
            {
                return owned;
            }
            // Cargo is one slot per ItemNo, but iterate defensively in case a future manifest
            // ever splits a goods type across slots.
            Fleet first = fleetStore.FirstFleet;
            if (first?.Cargos != null)
            {
                foreach (FleetCargo cargo in first.Cargos)
                {
                    if (cargo.ItemNo.Equals(itemNo))
                    {
                        owned += cargo.Amount;
                    }
                }
            }
            return owned;
        }
    }
}
