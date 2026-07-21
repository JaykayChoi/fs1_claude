#if FS1_INCLUDE_LOCALBACKEND
using System;
using System.Collections.Generic;
using Cysharp.Threading.Tasks;
using FS1.Core.DI;
using FS1.Models;
using FS1.Models.Application;
using FS1.Network;
using FS1.Backend;
using FS1.Backend.Local;
using FS1.Network.Core;
using FS1.Network.L2C;
using UnityEditor;
using UnityEngine;
using VContainer;
// `LocalBackend` is both a namespace (FS1.Backend.Local) and a type
// (FS1.Backend.Local.LocalBackend); alias the type so the unqualified name
// in the resolve call is unambiguous.
using LocalBackendImpl = FS1.Backend.Local.LocalBackend;
using FS1.Backend.Dto;

namespace FS1.Editor.Diagnostics
{
    // Phase 7 Tier B — Boot DI smoke + resolver-dispatch verification.
    //
    // Unlike the Tier A runners (RunLocalAuthBackendTests etc.) which `new` every
    // dependency in isolation, this runner validates the LIVE container assembled by
    // ProjectLifetimeScope. The container only exists in Play Mode, so this runner is
    // invoked while playing (from the LoginScene). It locates the persistent
    // ProjectLifetimeScope via FindObjectOfType and reads its .Container.
    //
    // This exercises the LOCALBACKEND-ON dev configuration only:
    //   - #elif FS1_INCLUDE_LOCALBACKEND branch of ProjectLifetimeScope is active,
    //     so AuthBackendResolverForDev / PostLoginLoaderResolverForDev are the registered impls
    //     of IAuthBackend / IPostLoginGameStateLoader and dispatch by BuildMode.
    //   - The OFF (Mobile/network) configuration and the FS1_STEAM_RELEASE
    //     configuration are compile-time #if concerns in ProjectLifetimeScope; they
    //     register a single fixed backend with no resolver and cannot be exercised
    //     from the same compiled build, so they are out of scope here by construction.
    //
    // Coverage:
    //   1. DI resolution — every backend/loader/context/build-mode dependency
    //      resolves non-null and throws nothing.
    //   2. AuthBackendResolverForDev dispatch (both directions), proven side-effect-free
    //      via request-type mismatch: each concrete backend throws ArgumentException
    //      for the request type it does not handle, BEFORE any state mutation:
    //        - Steam mode → LocalAuthBackend (message contains "LocalAuthBackend").
    //        - Dev mode   → RemoteAuthBackend (message contains "RemoteAuthBackend").
    //   3. PostLoginLoaderResolverForDev dispatch (Steam→Local only — the safe direction):
    //      LoadAllAsync routes to LocalPostLoginGameStateLoader, which publishes typed
    //      empty events on the container's NetworkEventBus. We subscribe to one of them
    //      (ItemStatus) and assert it fired. The Network path is deliberately NOT
    //      invoked: it would attempt an HTTP call with no go server running.
    //
    // Results are stashed in PlayerPrefs (dismoke_passed / dismoke_failed) AND logged
    // as "=== X passed, Y failed ===" so a follow-up exec/console poll can read them.
    //
    // 실행: 유니티 메뉴 "FS1/Test/Run Boot DI Smoke" 또는 (Play Mode 중)
    //   unity-cli exec "FS1.Editor.Diagnostics.RunBootDiSmoke.RunAllTests();"
    public static class RunBootDiSmoke
    {
        private const string PassedKey = "dismoke_passed";
        private const string FailedKey = "dismoke_failed";

        [MenuItem("FS1/Test/Run Boot DI Smoke")]
        public static void RunAllTests()
        {
            RunAllTestsAsync().Forget();
        }

        private static async UniTaskVoid RunAllTestsAsync()
        {
            Debug.Log("=== Boot DI Smoke 테스트 시작 ===");

            // Clear any prior result so a poll-based driver can never read a stale
            // value from a previous run before this async pass writes the new one.
            PlayerPrefs.DeleteKey(PassedKey);
            PlayerPrefs.DeleteKey(FailedKey);
            PlayerPrefs.Save();

            int passed = 0;
            int failed = 0;

            // The live container only exists in Play Mode. If the scope is missing
            // (Edit Mode, scene not yet loaded), record a failed result and return so
            // the poll driver always reads a definite value rather than hitting an NRE.
            ProjectLifetimeScope scope =
                UnityEngine.Object.FindObjectOfType<ProjectLifetimeScope>();
            if (scope == null || scope.Container == null)
            {
                failed++;
                Debug.LogError(
                    "✗ ProjectLifetimeScope not found / container null — "
                    + "run this in Play Mode from a scene where the boot container is live.");
                WriteResult(passed, failed);
                return;
            }

            IObjectResolver container = scope.Container;

            // --- Assertion 1: DI resolution ---
            RunResolve<IAuthBackend>("DI: IAuthBackend resolves", container, ref passed, ref failed);
            RunResolve<IPostLoginGameStateLoader>(
                "DI: IPostLoginGameStateLoader resolves", container, ref passed, ref failed);
            RunResolve<ISaveBackend>("DI: ISaveBackend resolves", container, ref passed, ref failed);
            RunResolve<LocalBackendImpl>(
                "DI: LocalBackend resolves", container, ref passed, ref failed);
            RunResolve<IReadOnlyActiveSaveContext>(
                "DI: IReadOnlyActiveSaveContext resolves", container, ref passed, ref failed);
            RunResolve<IReadOnlyBuildModeState>(
                "DI: IReadOnlyBuildModeState resolves", container, ref passed, ref failed);
            RunResolve<IBuildModeService>(
                "DI: IBuildModeService resolves", container, ref passed, ref failed);
            // IFacilityBackend now resolves to the InputBlockingFacilityBackend decorator (the
            // global server-request input blocker), which (via a DI factory) wraps the backend
            // concrete (FacilityBackendResolverForDev in this dev build) — proves the decorator
            // port rebind did not break the graph. The loader/authority reference-equality (1b
            // below) is unaffected because the decorator wraps the resolver, not the .AsSelf()
            // LocalFacilityBackend concrete.
            RunResolve<IFacilityBackend>(
                "DI: IFacilityBackend resolves (InputBlockingFacilityBackend decorator)",
                container, ref passed, ref failed);
            // ITrackBackend triad (보상 포트) — Phase 와 동일하게 resolver 경유 등록 검증.
            RunResolve<ITrackBackend>(
                "DI: ITrackBackend resolves (TrackBackendResolverForDev)",
                container, ref passed, ref failed);
            // IAuctionBackend triad (거래소) — mutation-only port (no ILocalStatusLoader), so
            // this explicit resolve is its ONLY DI-wiring gate: the decorator factory and the
            // LocalAuctionBackend ctor deps (auction quad + item/track/mail cross-domain
            // concretes) resolve lazily and would otherwise fail only when the auction UI
            // first calls the port.
            RunResolve<IAuctionBackend>(
                "DI: IAuctionBackend resolves (InputBlockingAuctionBackend decorator)",
                container, ref passed, ref failed);
            // The 거래소 HUD open/close service (the Mail twin) — HudChromeView injects it as a
            // pass-through into HudHeaderSection, so a broken registration would otherwise
            // surface only when the persistent HUD spawns on the first gameplay scene.
            RunResolve<FS1.Models.Application.IAuctionHudService>(
                "DI: IAuctionHudService resolves", container, ref passed, ref failed);

            // --- Assertion 1b: single LocalFacilityBackend instance (loader == mutation
            // authority). The Phase 3b registration registers ONE Lifetime.Singleton
            // As<ILocalStatusLoader>().AsSelf(), then injects that AsSelf concrete into the
            // resolver. So the LocalFacilityBackend resolved directly (.AsSelf()) MUST be the
            // very same object that appears in the IEnumerable<ILocalStatusLoader> the
            // post-login orchestrator runs. Two registrations would yield two instances here
            // (and Move would validate a model the loader never filled), so reference-equality
            // is the guard. ---
            RunSingleFacilityInstance(container, ref passed, ref failed);

            // --- Assertion 1c: single LocalTrackBackend instance (loader == GetItem
            // accumulation authority injected into Mail/Cheat/Facility). ---
            RunSingleTrackInstance(container, ref passed, ref failed);

            // --- Assertion 1e: single LocalShipyardBackend instance (loader Order 3 ==
            // IShipyardBackend mutation authority dispatched to by the resolver / decorator). ---
            RunSingleShipyardInstance(container, ref passed, ref failed);

            // --- Assertion 1g: single LocalFriendBackend instance (loader Order 8 ==
            // IFriendBackend mutation authority). Two registrations would silently break the friend
            // red-dot — the mutation authority would validate the bot model the loader never
            // populated, and the login-time FriendList publish (IncomingRequestCount) would come from
            // a different instance than the one serving reads. ---
            RunSingleFriendInstance(container, ref passed, ref failed);

            // --- Assertion 1f: shared LocalShipyardModel instance across LocalShipyardBackend
            // (the loader/mutation authority) and LocalFleetBackend (the sole publisher that
            // composes FleetStatus.Shipyard from it — F2). ---
            RunSharedShipyardModel(container, ref passed, ref failed);

            // --- Assertion 1d: shared LocalCrewModel instance across LocalFacilityBackend
            // and LocalFleetBackend. Both backends are injected the SAME LocalCrewModel DI
            // singleton from the container. If they each received a different instance,
            // facility/fleet assignCrew would validate against a crew model that was never
            // loaded (the loader fills one, mutation validates another → every assign rejects
            // InvalidState). Reference-equality on the model exposed via the public accessor
            // (added for this test) is the guard. ---
            RunSharedCrewModel(container, ref passed, ref failed);

            // Capture the active BuildMode so assertions 2 & 3 can restore it — they
            // mutate it via IBuildModeService.Apply, and the LoginScene must be left
            // in its original mode for any subsequent flow (e.g. SMOKE-3).
            BuildMode originalMode = ResolveBuildModeState(container).Current;

            try
            {
                // --- Assertion 2: AuthBackendResolverForDev dispatch (both directions) ---
                await Run(
                    "AuthResolver dispatch: Steam → LocalAuthBackend (ArgumentException)",
                    () => AssertSteamAuthRoutesToLocal(container),
                    v => passed += v, e => failed += e);

                await Run(
                    "AuthResolver dispatch: Dev → RemoteAuthBackend (ArgumentException)",
                    () => AssertDevAuthRoutesToNetwork(container),
                    v => passed += v, e => failed += e);

                // --- Assertion 3: PostLoginLoaderResolverForDev dispatch (Steam → Local) ---
                await Run(
                    "PostLoginLoaderResolverForDev dispatch: Steam → Local (publishes ItemStatus)",
                    () => AssertSteamLoaderRoutesToLocal(container),
                    v => passed += v, e => failed += e);
            }
            finally
            {
                // Restore whatever the build mode was before this runner ran.
                ResolveBuildModeService(container).Apply(originalMode);
            }

            WriteResult(passed, failed);
        }

        // --- Assertion 2 bodies ---

        // Steam mode must route AuthenticateAsync to LocalAuthBackend. We feed it a
        // DevAuthRequest — the request type LocalAuthBackend does NOT handle — so it
        // throws ArgumentException("LocalAuthBackend ...") BEFORE any state mutation.
        // LocalAuthBackend.AuthenticateAsync is `async` (it awaits the steam provider
        // first), so the throw is wrapped in the returned UniTask and surfaces on
        // await; the call itself does not throw synchronously.
        private static async UniTask AssertSteamAuthRoutesToLocal(IObjectResolver container)
        {
            ResolveBuildModeService(container).Apply(BuildMode.Steam);
            IAuthBackend auth = container.Resolve<IAuthBackend>();

            try
            {
                // Call + await inside the same try: LocalAuthBackend surfaces the
                // ArgumentException on await (async method).
                await auth.AuthenticateAsync(new DevAuthRequest("x", "y"), default);
            }
            catch (ArgumentException e)
            {
                if (!e.Message.Contains("LocalAuthBackend"))
                {
                    throw new Exception(
                        $"ArgumentException did not mention LocalAuthBackend — message: '{e.Message}'");
                }
                return;
            }

            throw new Exception(
                "Steam-mode auth dispatch did not throw — expected LocalAuthBackend "
                + "to reject the DevAuthRequest (so dispatch routed to the wrong backend).");
        }

        // Dev mode must route AuthenticateAsync to RemoteAuthBackend. We feed it a
        // SteamAuthRequest — the request type RemoteAuthBackend does NOT handle — so
        // it throws ArgumentException("RemoteAuthBackend ..."). RemoteAuthBackend
        // .AuthenticateAsync throws SYNCHRONOUSLY (its guard runs before returning a
        // UniTask), so the throw escapes the call expression itself. Both the call and
        // the await therefore live inside the same try; never hoist the call out.
        private static async UniTask AssertDevAuthRoutesToNetwork(IObjectResolver container)
        {
            ResolveBuildModeService(container).Apply(BuildMode.Dev);
            IAuthBackend auth = container.Resolve<IAuthBackend>();

            try
            {
                await auth.AuthenticateAsync(new SteamAuthRequest(), default);
            }
            catch (ArgumentException e)
            {
                if (!e.Message.Contains("RemoteAuthBackend"))
                {
                    throw new Exception(
                        $"ArgumentException did not mention RemoteAuthBackend — message: '{e.Message}'");
                }
                return;
            }

            throw new Exception(
                "Dev-mode auth dispatch did not throw — expected RemoteAuthBackend "
                + "to reject the SteamAuthRequest (so dispatch routed to the wrong backend).");
        }

        // --- Assertion 3 body ---

        // Steam mode must route LoadAllAsync to LocalPostLoginGameStateLoader, which
        // publishes typed empty events (ItemStatus/FacilityStatus/...) on the
        // container's NetworkEventBus. We subscribe to ItemStatus on the SAME bus
        // instance the loader was constructed with (resolved from the container — a
        // freshly `new`-ed bus would never see the publish) and assert it fires.
        //
        // The Network direction is intentionally not exercised here: it would issue an
        // HTTP request with no lobby server running. Only the safe Local direction is
        // verified.
        //
        // Side effect note: the empty events also reach the live, already-subscribed
        // stores and reset them to empty. Harmless at the LoginScene (no game state
        // exists pre-login), which is why this runner is run before login.
        private static async UniTask AssertSteamLoaderRoutesToLocal(IObjectResolver container)
        {
            ResolveBuildModeService(container).Apply(BuildMode.Steam);

            IPostLoginGameStateLoader loader = container.Resolve<IPostLoginGameStateLoader>();
            NetworkEventBus bus = container.Resolve<NetworkEventBus>();

            bool fired = false;
            Action<ItemStatus> handler = _ => fired = true;
            bus.Subscribe(handler);
            try
            {
                // LoadAllAsync publishes synchronously then returns CompletedTask, so
                // `fired` is already true by the time the await returns.
                await loader.LoadAllAsync();

                if (!fired)
                {
                    throw new Exception(
                        "ItemStatus was not published — Steam-mode LoadAllAsync did not "
                        + "route to LocalPostLoginGameStateLoader.");
                }
            }
            finally
            {
                bus.Unsubscribe(handler);
            }
        }

        // --- Helpers ---

        // Resolve helper for assertion 1: counts a pass when the type resolves to a
        // non-null instance without throwing, a fail otherwise.
        private static void RunResolve<T>(
            string name, IObjectResolver container, ref int passed, ref int failed)
            where T : class
        {
            try
            {
                T instance = container.Resolve<T>();
                if (instance == null)
                {
                    throw new Exception($"Resolve<{typeof(T).Name}> returned null");
                }
                passed++;
                Debug.Log("✓ " + name);
            }
            catch (Exception e)
            {
                failed++;
                Debug.LogError("✗ " + name + " → " + e.Message + "\n" + e.StackTrace);
            }
        }

        // Proves LocalFacilityBackend is a SINGLE shared instance serving BOTH roles: the
        // ILocalStatusLoader (which populates the in-memory Secure* model) and the
        // resolver-injected IFacilityBackend mutation authority (which validates Move against
        // that same model). Resolves the AsSelf concrete and the loader collection and asserts
        // the concrete is reference-present among the loaders. If the loader had a SECOND
        // registration, VContainer would hand back a different instance and this fails.
        private static void RunSingleFacilityInstance(
            IObjectResolver container, ref int passed, ref int failed)
        {
            const string name =
                "DI: single LocalFacilityBackend (loader instance == AsSelf mutation authority)";
            try
            {
                var asSelf = container.Resolve<LocalFacilityBackend>();
                if (asSelf == null)
                {
                    throw new Exception("Resolve<LocalFacilityBackend>() returned null");
                }

                IEnumerable<ILocalStatusLoader> loaders =
                    container.Resolve<IEnumerable<ILocalStatusLoader>>();
                if (loaders == null)
                {
                    throw new Exception("Resolve<IEnumerable<ILocalStatusLoader>>() returned null");
                }

                bool found = false;
                foreach (ILocalStatusLoader loader in loaders)
                {
                    if (ReferenceEquals(loader, asSelf))
                    {
                        found = true;
                        break;
                    }
                }

                if (!found)
                {
                    throw new Exception(
                        "the AsSelf LocalFacilityBackend is NOT the same instance as the "
                        + "registered ILocalStatusLoader — two instances exist (Move would "
                        + "validate a model the loader never populated)");
                }

                passed++;
                Debug.Log("✓ " + name);
            }
            catch (Exception e)
            {
                failed++;
                Debug.LogError("✗ " + name + " → " + e.Message + "\n" + e.StackTrace);
            }
        }

        // Track 도메인 미러 (G6): LocalTrackBackend 가 로더(ILocalStatusLoader)이자
        // Mail/Cheat/Facility 가 주입받는 적립 권위(AsSelf)로서 단일 인스턴스인지 검증.
        // 두 번 등록되면 적립이 로더가 채우지 않은 LocalTrackModel 을 읽게 된다.
        private static void RunSingleTrackInstance(
            IObjectResolver container, ref int passed, ref int failed)
        {
            const string name =
                "DI: single LocalTrackBackend (loader instance == AsSelf accumulation authority)";
            try
            {
                var asSelf = container.Resolve<LocalTrackBackend>();
                if (asSelf == null)
                {
                    throw new Exception("Resolve<LocalTrackBackend>() returned null");
                }

                IEnumerable<ILocalStatusLoader> loaders =
                    container.Resolve<IEnumerable<ILocalStatusLoader>>();
                bool found = false;
                foreach (ILocalStatusLoader loader in loaders)
                {
                    if (ReferenceEquals(loader, asSelf))
                    {
                        found = true;
                        break;
                    }
                }

                if (!found)
                {
                    throw new Exception(
                        "the AsSelf LocalTrackBackend is NOT the same instance as the "
                        + "registered ILocalStatusLoader — two instances exist (accumulation "
                        + "would read a model the loader never populated)");
                }

                passed++;
                Debug.Log("✓ " + name);
            }
            catch (Exception e)
            {
                failed++;
                Debug.LogError("✗ " + name + " → " + e.Message + "\n" + e.StackTrace);
            }
        }

        // Shipyard 도메인 미러 (deliverable): LocalShipyardBackend 가 로더(ILocalStatusLoader,
        // Order 3)이자 리졸버/데코레이터가 디스패치하는 IShipyardBackend 뮤테이션 권위(AsSelf)로서
        // 단일 인스턴스인지 검증. 두 번 등록되면 buildShip/getShip 이 로더가 채우지 않은
        // LocalShipyardModel 을 검증하게 되어 모든 뮤테이션이 spuriously reject 된다.
        private static void RunSingleShipyardInstance(
            IObjectResolver container, ref int passed, ref int failed)
        {
            const string name =
                "DI: single LocalShipyardBackend (loader instance == AsSelf mutation authority)";
            try
            {
                var asSelf = container.Resolve<LocalShipyardBackend>();
                if (asSelf == null)
                {
                    throw new Exception("Resolve<LocalShipyardBackend>() returned null");
                }

                IEnumerable<ILocalStatusLoader> loaders =
                    container.Resolve<IEnumerable<ILocalStatusLoader>>();
                bool found = false;
                foreach (ILocalStatusLoader loader in loaders)
                {
                    if (ReferenceEquals(loader, asSelf))
                    {
                        found = true;
                        break;
                    }
                }

                if (!found)
                {
                    throw new Exception(
                        "the AsSelf LocalShipyardBackend is NOT the same instance as the "
                        + "registered ILocalStatusLoader — two instances exist (buildShip/getShip "
                        + "would validate a model the loader never populated)");
                }

                passed++;
                Debug.Log("✓ " + name);
            }
            catch (Exception e)
            {
                failed++;
                Debug.LogError("✗ " + name + " → " + e.Message + "\n" + e.StackTrace);
            }
        }

        // Friend 도메인 미러 (친구 red-dot): LocalFriendBackend 가 로더(ILocalStatusLoader, Order 8 —
        // 로그인 시 FriendList 를 publish 해 FriendStore.IncomingRequestCount 를 프라임)이자
        // IFriendBackend 뮤테이션 권위(AsSelf)로서 단일 인스턴스인지 검증. 두 번 등록되면 뮤테이션이
        // 로더가 채우지 않은 봇 모델을 검증하고, 로그인 로더와 다른 인스턴스가 되어 친구 요청 red-dot 이
        // 조용히 깨진다.
        private static void RunSingleFriendInstance(
            IObjectResolver container, ref int passed, ref int failed)
        {
            const string name =
                "DI: single LocalFriendBackend (loader instance == AsSelf mutation authority)";
            try
            {
                var asSelf = container.Resolve<LocalFriendBackend>();
                if (asSelf == null)
                {
                    throw new Exception("Resolve<LocalFriendBackend>() returned null");
                }

                IEnumerable<ILocalStatusLoader> loaders =
                    container.Resolve<IEnumerable<ILocalStatusLoader>>();
                bool found = false;
                foreach (ILocalStatusLoader loader in loaders)
                {
                    if (ReferenceEquals(loader, asSelf))
                    {
                        found = true;
                        break;
                    }
                }

                if (!found)
                {
                    throw new Exception(
                        "the AsSelf LocalFriendBackend is NOT the same instance as the "
                        + "registered ILocalStatusLoader — two instances exist (friend mutations "
                        + "would validate a model the loader never populated; the red-dot breaks)");
                }

                passed++;
                Debug.Log("✓ " + name);
            }
            catch (Exception e)
            {
                failed++;
                Debug.LogError("✗ " + name + " → " + e.Message + "\n" + e.StackTrace);
            }
        }

        // Proves LocalShipyardModel is a SINGLE shared DI singleton injected into both
        // LocalShipyardBackend (the loader/mutation authority that STAMPS it) and
        // LocalFleetBackend (the sole publisher that READS it into FleetStatus.Shipyard, F2).
        // If the container handed out two instances, LocalFleetBackend would publish a shipyard
        // model the Shipyard loader never stamped — the client would see stale/zero shipyard
        // state. Reference-equality on the model exposed via the public accessors is the guard.
        private static void RunSharedShipyardModel(
            IObjectResolver container, ref int passed, ref int failed)
        {
            const string name =
                "DI: shared LocalShipyardModel (LocalShipyardBackend.Model == LocalFleetBackend.ShipyardModel)";
            try
            {
                var shipyardBackend = container.Resolve<LocalShipyardBackend>();
                if (shipyardBackend == null)
                {
                    throw new Exception("Resolve<LocalShipyardBackend>() returned null");
                }

                var fleetBackend = container.Resolve<LocalFleetBackend>();
                if (fleetBackend == null)
                {
                    throw new Exception("Resolve<LocalFleetBackend>() returned null");
                }

                LocalShipyardModel shipyardOwn = shipyardBackend.Model;
                LocalShipyardModel fleetReads = fleetBackend.ShipyardModel;

                if (shipyardOwn == null)
                {
                    throw new Exception("LocalShipyardBackend.Model is null");
                }
                if (fleetReads == null)
                {
                    throw new Exception("LocalFleetBackend.ShipyardModel is null");
                }
                if (!ReferenceEquals(shipyardOwn, fleetReads))
                {
                    throw new Exception(
                        "LocalShipyardBackend.Model and LocalFleetBackend.ShipyardModel are " +
                        "different instances — two LocalShipyardModel singletons exist, so " +
                        "FleetStatus.Shipyard would publish a model the Shipyard loader never stamped");
                }

                passed++;
                Debug.Log("✓ " + name);
            }
            catch (Exception e)
            {
                failed++;
                Debug.LogError("✗ " + name + " → " + e.Message + "\n" + e.StackTrace);
            }
        }

        // Proves LocalCrewModel is a SINGLE shared DI singleton injected into both
        // LocalFacilityBackend and LocalFleetBackend. Both backends expose the model via
        // .CrewModel (a public accessor added for this test). If the container handed out
        // two separate instances, facility/fleet assignCrew would validate against a model
        // the crew loader never populated — every assign would reject InvalidState.
        private static void RunSharedCrewModel(
            IObjectResolver container, ref int passed, ref int failed)
        {
            const string name =
                "DI: shared LocalCrewModel (LocalFacilityBackend.CrewModel == LocalFleetBackend.CrewModel)";
            try
            {
                var facilityBackend = container.Resolve<LocalFacilityBackend>();
                if (facilityBackend == null)
                {
                    throw new Exception("Resolve<LocalFacilityBackend>() returned null");
                }

                var fleetBackend = container.Resolve<LocalFleetBackend>();
                if (fleetBackend == null)
                {
                    throw new Exception("Resolve<LocalFleetBackend>() returned null");
                }

                LocalCrewModel facCrewModel = facilityBackend.CrewModel;
                LocalCrewModel fleetCrewModel = fleetBackend.CrewModel;

                if (facCrewModel == null)
                {
                    throw new Exception("LocalFacilityBackend.CrewModel is null");
                }
                if (fleetCrewModel == null)
                {
                    throw new Exception("LocalFleetBackend.CrewModel is null");
                }
                if (!ReferenceEquals(facCrewModel, fleetCrewModel))
                {
                    throw new Exception(
                        "LocalFacilityBackend.CrewModel and LocalFleetBackend.CrewModel are " +
                        "different instances — two LocalCrewModel singletons exist, so " +
                        "assignCrew would validate against a model the loader never filled");
                }

                passed++;
                Debug.Log("✓ " + name);
            }
            catch (Exception e)
            {
                failed++;
                Debug.LogError("✗ " + name + " → " + e.Message + "\n" + e.StackTrace);
            }
        }

        private static async UniTask Run(
            string name, Func<UniTask> body, Action<int> onPass, Action<int> onFail)
        {
            try
            {
                await body();
                onPass(1);
                Debug.Log("✓ " + name);
            }
            catch (Exception e)
            {
                onFail(1);
                Debug.LogError("✗ " + name + " → " + e.Message + "\n" + e.StackTrace);
            }
        }

        private static IReadOnlyBuildModeState ResolveBuildModeState(IObjectResolver container)
        {
            return container.Resolve<IReadOnlyBuildModeState>();
        }

        private static IBuildModeService ResolveBuildModeService(IObjectResolver container)
        {
            return container.Resolve<IBuildModeService>();
        }

        private static void WriteResult(int passed, int failed)
        {
            string summary = $"=== {passed} passed, {failed} failed ===";
            Debug.Log(summary);
            PlayerPrefs.SetInt(PassedKey, passed);
            PlayerPrefs.SetInt(FailedKey, failed);
            PlayerPrefs.Save();
        }
    }
}
#endif
