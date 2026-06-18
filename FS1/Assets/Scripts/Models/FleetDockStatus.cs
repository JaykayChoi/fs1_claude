using FS1.Core.Ocean;
using FS1.Network;

namespace FS1.Models
{
    /// <summary>
    /// THE single client-side judgment for "is this fleet currently moored at a port".
    /// Definition: the fleet is stationary (its leg-start equals its target — not mid-voyage)
    /// AND parked within the port's dock radius. Every client caller (homestead dock-ship
    /// visual, warehouse popup, Ocean 귀항 gate) routes through this one function so the
    /// judgment can never diverge. (LocalFleetBackend keeps its own server-equivalent docking
    /// logic and is intentionally NOT a consumer of this.)
    /// </summary>
    public static class FleetDockStatus
    {
        /// <summary>
        /// True when <paramref name="fleet"/> is stationary and within the dock radius of the
        /// port at (<paramref name="portX"/>, <paramref name="portY"/>). Distance is measured
        /// to the port itself; every CMS port has a navigable sea tile within ~2.24 tiles, so a
        /// fleet parked on its dock tile is always inside the 3-tile dock radius. A null fleet
        /// reads as "not docked".
        /// </summary>
        public static bool IsDockedAtPort(Fleet fleet, int portX, int portY)
        {
            if (fleet == null)
            {
                return false;
            }
            bool stationary = fleet.PosX == fleet.TargetPosX && fleet.PosY == fleet.TargetPosY;
            return stationary
                && OceanPortProximity.IsWithinDockRadius(fleet.PosX, fleet.PosY, portX, portY);
        }
    }
}
