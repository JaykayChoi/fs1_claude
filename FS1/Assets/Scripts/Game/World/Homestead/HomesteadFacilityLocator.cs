using FS1.Cms;
using UnityEngine;

namespace FS1.Game.World.Homestead
{
    /// <summary>
    /// Read side of the Homestead facility locator, injected by the project-scoped tutorial
    /// overlay. Resolves a placed facility's world sprite bounds by CMS No.
    /// </summary>
    public interface IReadOnlyHomesteadFacilityLocator
    {
        /// <summary>
        /// World-space sprite bounds of the first placed facility whose CMS No matches
        /// <paramref name="facilityNo"/>. Returns false — the overlay's fail-closed signal — when
        /// no Homestead spawner is active (between scenes) or no such facility is placed.
        /// </summary>
        bool TryGetFacilityWorldBounds(FacilityNo facilityNo, out Bounds bounds);
    }

    /// <summary>
    /// Write side, injected by the Homestead-scene <see cref="FacilitySpawner"/> so it can publish
    /// itself as the live source while the scene is loaded.
    /// </summary>
    public interface IHomesteadFacilityLocator : IReadOnlyHomesteadFacilityLocator
    {
        void Register(FacilitySpawner spawner);
        void Unregister(FacilitySpawner spawner);
    }

    /// <summary>
    /// Project-scoped bridge that lets the persistent (DontDestroyOnLoad) tutorial overlay reach the
    /// scene-scoped <see cref="FacilitySpawner"/> without a DI edge it cannot have (the overlay
    /// outlives the scene; the spawner does not) and without a MonoBehaviour static singleton
    /// (CLIENT_RULE §10.6). Registered as a singleton in ProjectLifetimeScope. Replaces the former
    /// <c>FacilitySpawner.Current</c> static: the spawner registers itself on load and unregisters
    /// on teardown, so <see cref="TryGetFacilityWorldBounds"/> fails closed between scenes.
    /// </summary>
    public sealed class HomesteadFacilityLocator : IHomesteadFacilityLocator
    {
        // The live Homestead-scene spawner, or null between scenes.
        private FacilitySpawner current;

        public void Register(FacilitySpawner spawner)
        {
            current = spawner;
        }

        public void Unregister(FacilitySpawner spawner)
        {
            // Guard against clobbering a newer instance during an additive Home→Home reload: only
            // the currently-registered spawner may clear the slot.
            if (current == spawner)
            {
                current = null;
            }
        }

        public bool TryGetFacilityWorldBounds(FacilityNo facilityNo, out Bounds bounds)
        {
            if (current == null)
            {
                bounds = default;
                return false;
            }
            return current.TryGetFacilityWorldBounds(facilityNo, out bounds);
        }
    }
}
