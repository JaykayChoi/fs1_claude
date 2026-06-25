#if FS1_INCLUDE_LOCALBACKEND
using Cysharp.Threading.Tasks;
using System;
using FS1.Core.Ocean;
using FS1.Network.Core;

namespace FS1.Editor.Diagnostics
{
    // Shared test fakes + fixtures for the Fleet localbackend runners. The real
    // IWorldTilemapProvider loads worldTilemap.bytes via Addressables + runs the ~300ms
    // MarkInlandWaterAsLand clean — neither is wanted in a deterministic editor test, so
    // these helpers build an in-memory WorldTilemapData fixture and wrap it in a trivial
    // provider. The fixture is PRE-CLEANED (MarkInlandWaterAsLand already applied) so it
    // matches the production provider's contract: on the returned tilemap, `!IsLand(t)` ⟺
    // t is in the single main reachable sea component (the localbackend Target reachability gate
    // relies on exactly this equivalence).
    internal static class FleetTestTilemapSupport
    {
        // The fixture map geometry (all coords are tile coords on the 2160x1080 grid). Kept
        // here as named constants so the runner asserts against the same values the fixture
        // builds.
        //
        // Layout (byte 0 = ocean, >= LandByteThreshold = land):
        //   - The whole map is ocean EXCEPT the two land features below.
        //   - A solid land square at [LandRectMin..LandRectMax]^2 — LandPoint sits inside it
        //     (the "target on land -> InvalidParam" case).
        //   - A 1-tile ocean cell at (PocketX, PocketY) fully ringed by land — after
        //     MarkInlandWaterAsLand it is disconnected from the main sea and becomes land
        //     (the "unreachable inland pocket -> InvalidParam" case; the gate sees IsLand).
        //   - FleetStartX/Y, NearSeaX/Y, FarSeaX/Y are open-ocean tiles in the main
        //     component (success / far-target-accept cases).
        public const int LandRectMin = 100;
        public const int LandRectMax = 120;
        public const int LandPointX = 110;
        public const int LandPointY = 110;

        public const int PocketX = 300;
        public const int PocketY = 300;

        // A large solid land block, used by the Arrive self-repair case. Its center
        // (DeepLandX, DeepLandY) is ~50 tiles from the nearest sea — far enough that
        // OceanPathfinder.FindPath's default goal-snap (radius 20) FAILS (returns null,
        // triggering Arrive's self-repair), but within Arrive's radius-50 TrySnapToNavigable
        // so the snap SUCCEEDS and the fleet arrives at the block's nearest sea edge.
        // SelfRepairPosX/Y is an ocean tile just outside the block (the fleet's start pos).
        public const int BigLandMin = 500;
        public const int BigLandMax = 600;
        public const int DeepLandX = 550;
        public const int DeepLandY = 550;
        public const int SelfRepairPosX = 530;
        public const int SelfRepairPosY = 480;

        public const int FleetStartX = 10;
        public const int FleetStartY = 10;
        public const int NearSeaX = 40;
        public const int NearSeaY = 40;
        public const int FarSeaX = 2000;
        public const int FarSeaY = 1000;

        // A provider over an all-ocean fixture (no land features). Used by the load runner,
        // whose load path never reads the tilemap but whose backend ctor now requires a
        // provider.
        public static IWorldTilemapProvider AllOceanProvider()
        {
            byte[] tiles = new byte[WorldTilemapData.Columns * WorldTilemapData.Rows];
            return new FakeWorldTilemapProvider(new WorldTilemapData(tiles));
        }

        // A provider over the named-feature fixture above, pre-cleaned with
        // MarkInlandWaterAsLand so the inland pocket reads as land (matching production).
        public static IWorldTilemapProvider FeatureProvider()
        {
            byte[] tiles = new byte[WorldTilemapData.Columns * WorldTilemapData.Rows];

            // Solid land square.
            for (int y = LandRectMin; y <= LandRectMax; y++)
            {
                for (int x = LandRectMin; x <= LandRectMax; x++)
                {
                    tiles[y * WorldTilemapData.Columns + x] = WorldTilemapData.LandByteThreshold;
                }
            }

            // Large solid land block for the Arrive self-repair case.
            for (int y = BigLandMin; y <= BigLandMax; y++)
            {
                for (int x = BigLandMin; x <= BigLandMax; x++)
                {
                    tiles[y * WorldTilemapData.Columns + x] = WorldTilemapData.LandByteThreshold;
                }
            }

            // Inland pocket: a ring of land around a single ocean cell at (PocketX, PocketY).
            // The 8-neighbourhood is land; the center stays ocean (byte 0). After the clean
            // pass it is collapsed to land because it is disconnected from the main sea.
            for (int dy = -1; dy <= 1; dy++)
            {
                for (int dx = -1; dx <= 1; dx++)
                {
                    if (dx == 0 && dy == 0)
                    {
                        continue;
                    }
                    int x = PocketX + dx;
                    int y = PocketY + dy;
                    tiles[y * WorldTilemapData.Columns + x] = WorldTilemapData.LandByteThreshold;
                }
            }

            // Pre-clean exactly as the production provider does, so the pocket center
            // becomes land and `!IsLand` is the reachability query. MarkInlandWaterAsLand
            // returns a NEW cleaned array (it does NOT mutate the input), so wrap the
            // RETURNED array — wrapping `tiles` would leave the inland pocket as sea.
            byte[] cleaned = OceanReachability.MarkInlandWaterAsLand(tiles);

            return new FakeWorldTilemapProvider(new WorldTilemapData(cleaned));
        }
    }

    // Trivial IWorldTilemapProvider over a pre-built WorldTilemapData. GetAsync returns the
    // same instance every call (the production caching contract).
    internal sealed class FakeWorldTilemapProvider : IWorldTilemapProvider
    {
        private readonly WorldTilemapData tilemap;

        public FakeWorldTilemapProvider(WorldTilemapData tilemap)
        {
            this.tilemap = tilemap;
        }

        public UniTask<WorldTilemapData> GetAsync()
        {
            return UniTask.FromResult(tilemap);
        }
    }

    // IGameClock whose "now" is settable, so the Arrive too-early / on-time gate is
    // deterministic (the real GameClock returns wall-clock time, which can't be controlled
    // in a test). NowSec is the value GetUnixSec returns; the runner moves it forward to
    // simulate elapsed travel time.
    internal sealed class FakeGameClock : IGameClock
    {
        public long NowSec { get; set; }

        public FakeGameClock(long nowSec)
        {
            NowSec = nowSec;
        }

        public bool IsInitialized => true;

        public long GetUnixSec() => NowSec;

        public DateTimeOffset GetDateTimeOffset() => DateTimeOffset.FromUnixTimeSeconds(NowSec);

        public double GetUnixSecondsPrecise() => NowSec;

        public void UpdateFromServerSec(long serverSec) => NowSec = serverSec;
    }
}
#endif
