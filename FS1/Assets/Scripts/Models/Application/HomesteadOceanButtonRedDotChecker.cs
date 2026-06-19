using System;
using FS1.Cms;
using FS1.Core.Base;
using FS1.Core.Ocean;
using FS1.Network;
using VContainer.Unity;

namespace FS1.Models.Application
{
    /// <summary>
    /// Read surface for the Homestead ocean-button RedDot badge: true while the player's fleet is
    /// parked (stationary) within dock range of a port OTHER than the homestead (port no 1) — i.e.
    /// the player could enter that port if they sailed out. Display-only derived state; nothing
    /// mutates it from outside.
    /// </summary>
    public interface IHomesteadOceanButtonRedDotChecker
    {
        IReadOnlyReactiveProperty<bool> IsRedDotVisible { get; }

        // The non-homestead port the fleet can currently enter, or null when none (i.e. whenever
        // IsRedDotVisible is false). Set ATOMICALLY with IsRedDotVisible at the single tail write in
        // Reevaluate, so the badge and the port identity never disagree. Read on demand (main thread)
        // by the Homestead ocean-button handler to decide PortScene vs OceanScene and which port to
        // load — NOT subscribed to (the bool drives the badge; this carries the target).
        CmsPortRow EnterablePort { get; }
    }

    /// <summary>
    /// Derived display-state computer for the Homestead ocean-button RedDot.
    ///
    /// Pure stationary check: HomesteadArrivalCommitter proactively commits the fleet's arrival
    /// (Pos == Target) even in the Homestead scene, so this no longer needs the eta timer /
    /// clock-arrival / world-tilemap offline-arrival math — it just reacts to FleetStore events and
    /// tests "is the first fleet stationary within dock range of an enterable foreign port?".
    ///
    /// Stays a small entry-point singleton (Initialize-subscribe, IDisposable) rather than inlined
    /// into MainViewModel: the predicate still needs the CMS port table + port iteration, which the
    /// original layer-placement decision kept out of the ViewModel (and off the pure server-cache
    /// FleetStore). MainViewModel delegates the two read members; the View just toggles a class.
    /// </summary>
    public sealed class HomesteadOceanButtonRedDotChecker
        : IHomesteadOceanButtonRedDotChecker, IInitializable, IDisposable
    {
        private readonly IFleetStore fleetStore;
        private readonly ICmsProvider cmsProvider;

        private readonly ReactiveProperty<bool> isRedDotVisible = new ReactiveProperty<bool>();

        // The matched enterable port, written together with isRedDotVisible at Reevaluate's tail.
        // Plain field (not a ReactiveProperty): consumers read it on demand at click time, never
        // subscribe — the bool already drives the badge. Null whenever isRedDotVisible is false.
        private CmsPortRow enterablePort;

        public IReadOnlyReactiveProperty<bool> IsRedDotVisible => isRedDotVisible;

        public CmsPortRow EnterablePort => enterablePort;

        public HomesteadOceanButtonRedDotChecker(IFleetStore fleetStore, ICmsProvider cmsProvider)
        {
            this.fleetStore = fleetStore;
            this.cmsProvider = cmsProvider;
        }

        // DI_GUIDE Rule 3/4: event subscription is a side effect, so it lives in
        // IInitializable.Initialize (RegisterEntryPoint calls this right after container build), not
        // in the constructor.
        public void Initialize()
        {
            fleetStore.Loaded += Reevaluate;
            fleetStore.FleetTargetUpdated += Reevaluate;
            Reevaluate();
        }

        public void Dispose()
        {
            fleetStore.Loaded -= Reevaluate;
            fleetStore.FleetTargetUpdated -= Reevaluate;
            isRedDotVisible.Dispose();
        }

        private void Reevaluate()
        {
            CmsPortRow matched = null;

            Fleet fleet = fleetStore.FirstFleet;
            // Stationary (Pos == Target) is the only "arrived" state we trust: HomesteadArrivalCommitter
            // commits real arrivals, so a clock-arrival inference is no longer needed. A stationary
            // fleet's Pos IS its arrived dock tile, so raw-port proximity within DockRadius identifies
            // the enterable port reliably.
            if (fleet != null
                && fleet.PosX == fleet.TargetPosX && fleet.PosY == fleet.TargetPosY)
            {
                matched = FindEnterableForeignPort(fleet.PosX, fleet.PosY);
            }

            // Single tail write: set the matched port and the badge bool TOGETHER from the one
            // captured local, so EnterablePort and IsRedDotVisible can never momentarily disagree.
            enterablePort = matched;
            isRedDotVisible.Value = matched != null;
        }

        // Returns the FIRST non-homestead port (in CMS enumeration order) the fleet can enter from
        // (x, y), or null when none. Returning the matched row (not a bool) lets the Homestead ocean
        // button know WHICH port to load. First-match is deterministic but arbitrary for two co-near
        // ports — acceptable (the Ocean click path also resolves a single port).
        private CmsPortRow FindEnterableForeignPort(int x, int y)
        {
            foreach (CmsPortRow port in cmsProvider.GetAllPortRows())
            {
                if (port == null || port.No == PortNoHomestead.Value)
                {
                    continue;
                }

                // Shared dock-radius judgment (OceanPortProximity, raw-port + DockRadius tiles) — the
                // SAME geometry the 귀항 gate / storage / homestead dock-ship use.
                if (OceanPortProximity.IsWithinDockRadius(x, y, port.PosX, port.PosY))
                {
                    return port;
                }
            }

            return null;
        }
    }
}
