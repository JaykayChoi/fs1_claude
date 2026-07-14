using FS1.Cms;
using FS1.Network;

namespace FS1.Models
{
    /// <summary>
    /// Client-side computation of a fleet's total cargo (선창) capacity = Σ its member ships'
    /// <see cref="CmsShipRow.CargoCapacity"/>. The go server (<c>genv.FShip.FleetCargoCapacity</c>)
    /// and the localbackend (<c>LocalFleetModel.FleetCargoCapacity</c>) compute the SAME sum as the
    /// authoritative load/buy capacity gate; this helper exists ONLY so client UIs
    /// (<see cref="FS1.ViewModels.Port.MarketBuyPopupViewModel"/>,
    /// <see cref="FS1.ViewModels.Storage.StoragePopupViewModel"/>) can DISPLAY the cap and clamp
    /// their quantity prompts to it, so no doomed over-capacity request is sent. Display-only — the
    /// backend re-validates. An empty fleet (0 member ships) → 0, matching the authority's
    /// empty-fleet rule. Centralized here (the <see cref="HomesteadCargoAvailability"/> /
    /// <see cref="FleetDockStatus"/> precedent) so both popups derive capacity one way.
    /// </summary>
    public static class FleetCargoCapacity
    {
        /// <summary>
        /// Capacity of the primary (first) fleet — the fleet every load/buy/cargo UI operates on
        /// (<see cref="FleetStore.FirstFleetIdx"/>). Σ its member ships' CargoCapacity; 0 when the
        /// fleet has no ships or CMS/fleet data is not yet loaded.
        /// </summary>
        public static long FirstFleetCapacity(IFleetStore fleetStore, ICmsProvider cms)
        {
            return CapacityOf(fleetStore, cms, FleetStore.FirstFleetIdx);
        }

        /// <summary>
        /// Σ <see cref="CmsShipRow.CargoCapacity"/> over the ships assigned to
        /// <paramref name="fleetIdx"/> (a ship's <see cref="Ship.FleetIdx"/>; dock ships at idx 0
        /// are excluded unless <paramref name="fleetIdx"/> is 0). A missing CMS row contributes 0
        /// (fail-safe). No ships / no store / no CMS → 0.
        /// </summary>
        public static long CapacityOf(IFleetStore fleetStore, ICmsProvider cms, int fleetIdx)
        {
            if (fleetStore?.Ships == null || cms == null)
            {
                return 0;
            }
            long capacity = 0;
            foreach (Ship ship in fleetStore.Ships)
            {
                if (ship.FleetIdx != fleetIdx)
                {
                    continue;
                }
                CmsShipRow row = cms.GetShip(ship.No);
                if (row != null)
                {
                    capacity += row.CargoCapacity;
                }
            }
            return capacity;
        }
    }
}
