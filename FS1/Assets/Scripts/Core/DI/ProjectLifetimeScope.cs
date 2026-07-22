using System;
using System.Linq;
using Cysharp.Threading.Tasks;
using UnityEngine.Serialization;
using FS1.Cms;
using FS1.Core;
using FS1.Core.Assets;
using FS1.Core.Ocean;
using FS1.Core.Config;
using FS1.Core.Navigation;
using FS1.Core.Popup;
using FS1.Core.Toast;
using FS1.Core.UI;
using FS1.Factories;
using FS1.Models;
using FS1.Models.Application;
using FS1.Models.Application.Presentation;
using FS1.Game.Ocean;
using FS1.Game.World.Homestead;
using FS1.Network;
using FS1.Backend;
using FS1.Backend.Remote;
using FS1.Network.Clients;
using FS1.Network.Core;
#if FS1_INCLUDE_LOCALBACKEND
using FS1.Backend.Local;
using FS1.Backend.Local.World;
using FS1.Backend.Dev;
using FS1.Steam;
#endif
using FS1.ViewModels.Common;
using FS1.ViewModels.Main;
using FS1.ViewModels.Ocean;
using FS1.Views.Common;
using FS1.Views.Main;
using FS1.Views.Ocean;
using FS1.Views.Port;
using FS1.Views.Auction;
using FS1.Views.Guild;
using FS1.Views.Mail;
using FS1.ViewModels.Port;
using FS1.ViewModels.Auction;
using FS1.ViewModels.Guild;
using FS1.ViewModels.Mail;
using UnityEngine;
using VContainer;
using VContainer.Unity;
#if UNITY_EDITOR || DEVELOPMENT_BUILD
using FS1.Game.DebugTools.Console;
using FS1.Game.DebugTools.Console.Features;
#endif

namespace FS1.Core.DI
{
    public class ProjectLifetimeScope : LifetimeScope
    {
        [Header("Persistent UI Prefabs")]
        [SerializeField] private ToastMsg toastMsgPrefab;
        // Persistent loading overlay for gated in-game scene transitions (Home↔Ocean).
        // Same ownership pattern as ToastMsg: RegisterComponentInNewPrefab + DontDestroyOnLoad
        // + eager resolve at boot so it exists (hidden) before the first transition.
        [SerializeField] private FS1.Core.UI.LoadingOverlay loadingOverlayPrefab;
        // Persistent translucent input-blocking overlay for the global server-request
        // input blocker (sibling of LoadingOverlay; .omc/plans/server-request-input-blocker.md).
        // Same ownership pattern: RegisterComponentInNewPrefab + DontDestroyOnLoad + eager
        // resolve hidden at boot. UIDocument sortingOrder 190 (above HUD/popups/dialogue/
        // tutorial, below ToastMsg 200). Driven by ServerRequestBlockService.
        [SerializeField] private FS1.Core.UI.InputBlockOverlay inputBlockOverlayPrefab;
        // Persistent prologue cutscene overlay (PrologueOverlay — the LoadingOverlay
        // ownership pattern). Eager-resolved hidden at boot; played once per user at
        // the post-login seam (LoginViewModel). Its UIDocument sortingOrder (160)
        // sits above the persistent HUD and LoadingOverlay (150), below ToastMsg (200).
        [SerializeField] private FS1.Views.Prologue.PrologueOverlay prologueOverlayPrefab;
        // Persistent dialogue overlay (DialogueOverlayView — same LoadingOverlay/Prologue
        // ownership pattern). Eager-resolved hidden at boot so it exists in Login/Homestead/
        // Ocean. UIDocument sortingOrder 170 sits above HUD (0) and Prologue (160), below
        // ToastMsg (200). Registered .AsSelf().As<IDialogueView>() only (NOT IDialogueService —
        // the gameplay-input toggle is owned by the pure-C# DialogueService, CLIENT_RULE §3).
        [SerializeField] private FS1.Views.Dialogue.DialogueOverlayView dialogueOverlayPrefab;
        // Persistent MQ1 guided-build tutorial overlay (same LoadingOverlay/Prologue/Dialogue
        // ownership pattern). Eager-resolved hidden at boot; renders mask + highlight from
        // TutorialGuideState. UIDocument sortingOrder 165: above HUD (0)/TopBar (1)/Prologue
        // (160) so its mask blocks them all, BELOW the dialogue overlay (170) so a re-opened
        // quest dialogue stays operable over the mask, below ToastMsg (200).
        [SerializeField] private FS1.Views.Tutorial.TutorialGuideOverlayView tutorialGuideOverlayPrefab;
        // Persistent scene-default HUDs + shared chrome/tray, replacing the old single MainView.
        // Each is RegisterComponentInNewPrefab(...).DontDestroyOnLoad() like MainView was, and
        // resolved by PersistentHudCoordinator. HudChromeView is the always-on consolidated chrome
        // (currencies + profile + quest + chat + top-right + ALL corner medals; claimBurstIcons
        // SerializeField); BottomTrayView holds the shared bottom tray (storageLabel SerializeField).
        // HomesteadHud / OceanHud are the THIN scene-default root HUDs — they own no visible medals
        // (those live in HudChromeView); each only declares its per-scene currency + chrome base
        // entry, routes world facility taps, and restores the tray shortcut. The coordinator
        // SetRoots whichever scene's HUD is active and drives OnEnter/OnLeave (Port keeps PortHudView;
        // every gameplay scene has a root HudViewBase). Assigned in the Editor (BootstrapScene
        // ProjectLifetimeScope).
        [SerializeField] private HudChromeView hudChromeViewPrefab;
        [SerializeField] private BottomTrayView bottomTrayViewPrefab;
        [SerializeField] private FS1.Views.Homestead.HomesteadHud homesteadHudPrefab;
        [SerializeField] private FS1.Views.Ocean.OceanHud oceanHudPrefab;
        [SerializeField] private PopupManager popupManagerPrefab;
        [SerializeField] private HudManager hudManagerPrefab;
        [SerializeField] private PortHudView portHudViewPrefab;
        [SerializeField] private InnPopupView innPopupViewPrefab;
        [SerializeField] private MarketPopupView marketPopupViewPrefab;
        // Shared item-quantity popup, opened from the market 구매 button and the storage
        // load/unload flow. The serialized field has been renamed twice; the stacked
        // FormerlySerializedAs chain (buyQuantityPopupViewPrefab → marketBuyPopupViewPrefab →
        // itemQuantityPopupViewPrefab) preserves the BootstrapScene Inspector assignment across
        // both renames. The on-disk name today is marketBuyPopupViewPrefab.
        [FormerlySerializedAs("buyQuantityPopupViewPrefab")]
        [FormerlySerializedAs("marketBuyPopupViewPrefab")]
        [SerializeField] private ItemQuantityPopupView itemQuantityPopupViewPrefab;
        [SerializeField] private MailHudView mailHudViewPrefab;
        [SerializeField] private AuctionHudView auctionHudViewPrefab;
        [SerializeField] private GuildHudView guildHudViewPrefab;
        [SerializeField] private GuildJoinPopupView guildJoinPopupViewPrefab;
        [SerializeField] private FS1.Views.Friend.FriendPopupView friendPopupViewPrefab;

#if UNITY_EDITOR || DEVELOPMENT_BUILD
        [Header("Debug")]
        // In-game console overlay (backtick toggle). Wired into the same
        // Persistent-HUD ToastMsg pattern so it stays alive across every
        // scene including Login / Bootstrap. Compiled out of release/IL2CPP
        // builds via the DEVELOPMENT_BUILD guard.
        [SerializeField] private FS1.Game.DebugTools.ConsoleCommand consoleCommandPrefab;
#endif

        [Header("Popup Prefabs")]
        [SerializeField] private ProductionPopupView productionPopupViewPrefab;
        [SerializeField] private FS1.Views.Homestead.GoverPopupView goverPopupViewPrefab;
        [SerializeField] private PortPopupView portPopupViewPrefab;
        [SerializeField] private FS1.Views.Chat.ChatPopupView chatPopupViewPrefab;
        [SerializeField] private FS1.Views.Chat.ChatSettingsPopupView chatSettingsPopupViewPrefab;
        [SerializeField] private FS1.Views.Storage.StoragePopupView storagePopupViewPrefab;
        [SerializeField] private FS1.Views.Shipyard.ShipyardPopupView shipyardPopupViewPrefab;
        [SerializeField] private FS1.Views.Fleet.FleetPopupView fleetPopupViewPrefab;
        [SerializeField] private FS1.Views.Reward.RewardPopupView rewardPopupViewPrefab;
        // Shared ConfirmPopupView prefab — wired by the ungated ConfirmPopupFactory
        // and reused by SaveListPopupFactory. UNGATED: the confirm popup is usable
        // from every scene and build (Homestead/Ocean exist in all builds), so the
        // field and its registration must compile everywhere. The field NAME is kept
        // as confirmDeleteSavePopupPrefab across the original ConfirmDeleteSavePopupView
        // → ConfirmPopupView rename so Unity's name-keyed serialization preserves the
        // prefab reference set in BootstrapScene.
        [SerializeField] private FS1.Views.Login.ConfirmPopupView confirmDeleteSavePopupPrefab;
        // SaveListView prefab — gated because SaveListView is #if FS1_INCLUDE_LOCALBACKEND
        // (its type does not exist in Mobile builds, so the field cannot either).
#if FS1_INCLUDE_LOCALBACKEND
        [SerializeField] private FS1.Views.Login.SaveListView saveListPopupPrefab;
#endif

        [Header("Network")]
        [SerializeField] private NetworkConfig networkConfigOverride;

        // GameConfig는 PushClient ctor 주입용 — 같은 .asset 인스턴스가
        // ClientNetworkBootstrap의 [SerializeField] gameConfig 와 동일하게 Inspector 할당돼야 함.
        // (RegisterInstance(gameConfig)로 컨테이너 노출하면 PushClient는 ctor로 받음.)
        [Header("Config")]
        [SerializeField] private GameConfig gameConfig;

        // PrologueConfig — every PRD timing/size/address of the prologue cutscene.
        // Same convention as GameConfig: exposed to runtime only as IPrologueConfig;
        // the serialized defaults ARE the PRD values, so the CreateInstance fallback
        // below still plays the authored sequence if this slot is unwired.
        [SerializeField] private PrologueConfig prologueConfig;

        // TutorialConfig — per-main-quest tutorial-presentation tuning (MQ1 cinematic slide
        // length, etc.). Same convention as GameConfig/PrologueConfig: exposed only as
        // ITutorialConfig; the serialized default (3s) carries through the CreateInstance
        // fallback so an unwired slot still works.
        [SerializeField] private TutorialConfig tutorialConfig;

        // HomesteadConfig — every Homestead-domain knob (map bands, expansion, dock ship
        // arrival, editor-bake frame rates), split out of GameConfig. Exposed only as
        // IHomesteadMapConfig / IHomesteadShipArrivalConfig; the CreateInstance fallback
        // carries the serialized defaults so an unwired slot still builds the map and
        // plays arrivals.
        [SerializeField] private HomesteadConfig homesteadConfig;

        // DialogueConfig — dialogue-overlay presentation tuning (typewriter speed, portrait
        // shake). Exposed only as IDialogueConfig; the CreateInstance fallback carries the
        // serialized defaults so an unwired slot still animates.
        [SerializeField] private DialogueConfig dialogueConfig;

        // ProjectLifetimeScope lives in BootstrapScene but owns stores
        // (AccountStore, ItemStore, FacilityStore) that must survive scene
        // transitions. Without DontDestroyOnLoad, the scope is destroyed when
        // BootstrapScene unloads (SingleMode LoadScene), disposing the container
        // and losing the store instances. Downstream scenes (MainScene) then
        // fail to resolve these stores via fallback lookup.
        //
        // The lazy persistent-HUD creation (first gameplay-scene load, login-reveal
        // and cinematic deferrals) lives in PersistentHudCoordinator — a VContainer
        // entry point registered below — NOT here. The composition root holds
        // registrations only.
        protected override void Awake()
        {
            base.Awake();
            DontDestroyOnLoad(gameObject);
        }

        private void ValidateRequiredPrefabs()
        {
            if (toastMsgPrefab == null)
            {
                Debug.LogError("[ProjectLifetimeScope] ToastMsg prefab is not assigned.");
            }
            if (hudChromeViewPrefab == null)
            {
                Debug.LogError("[ProjectLifetimeScope] HudChromeView prefab is not assigned.");
            }
            if (bottomTrayViewPrefab == null)
            {
                Debug.LogError("[ProjectLifetimeScope] BottomTrayView prefab is not assigned.");
            }
            if (homesteadHudPrefab == null)
            {
                Debug.LogError("[ProjectLifetimeScope] HomesteadHud prefab is not assigned.");
            }
            if (oceanHudPrefab == null)
            {
                Debug.LogError("[ProjectLifetimeScope] OceanHud prefab is not assigned.");
            }
            if (popupManagerPrefab == null)
            {
                Debug.LogError("[ProjectLifetimeScope] PopupManager prefab is not assigned.");
            }
            if (hudManagerPrefab == null)
            {
                Debug.LogError("[ProjectLifetimeScope] HudManager prefab is not assigned.");
            }
            if (productionPopupViewPrefab == null)
            {
                Debug.LogError("[ProjectLifetimeScope] ProductionPopupView prefab is not assigned.");
            }
            if (portPopupViewPrefab == null)
            {
                Debug.LogError("[ProjectLifetimeScope] PortPopupView prefab is not assigned.");
            }
            if (portHudViewPrefab == null)
            {
                Debug.LogError("[ProjectLifetimeScope] PortHudView prefab is not assigned.");
            }
            if (innPopupViewPrefab == null)
            {
                Debug.LogError("[ProjectLifetimeScope] InnPopupView prefab is not assigned.");
            }
            if (marketPopupViewPrefab == null)
            {
                Debug.LogError("[ProjectLifetimeScope] MarketPopupView prefab is not assigned.");
            }
            if (itemQuantityPopupViewPrefab == null)
            {
                Debug.LogError("[ProjectLifetimeScope] ItemQuantityPopupView prefab is not assigned.");
            }
            if (mailHudViewPrefab == null)
            {
                Debug.LogError("[ProjectLifetimeScope] MailHudView prefab is not assigned.");
            }
            if (auctionHudViewPrefab == null)
            {
                Debug.LogError("[ProjectLifetimeScope] AuctionHudView prefab is not assigned.");
            }
            if (guildHudViewPrefab == null)
            {
                Debug.LogError("[ProjectLifetimeScope] GuildHudView prefab is not assigned.");
            }
            if (guildJoinPopupViewPrefab == null)
            {
                Debug.LogError("[ProjectLifetimeScope] GuildJoinPopupView prefab is not assigned.");
            }
            if (friendPopupViewPrefab == null)
            {
                Debug.LogError("[ProjectLifetimeScope] FriendPopupView prefab is not assigned.");
            }
            if (chatPopupViewPrefab == null)
            {
                Debug.LogError("[ProjectLifetimeScope] ChatPopupView prefab is not assigned.");
            }
            if (chatSettingsPopupViewPrefab == null)
            {
                Debug.LogError("[ProjectLifetimeScope] ChatSettingsPopupView prefab is not assigned.");
            }
            if (storagePopupViewPrefab == null)
            {
                Debug.LogError("[ProjectLifetimeScope] StoragePopupView prefab is not assigned.");
            }
            // LoginViewModel has a HARD ctor dependency on IPrologueOverlay, but the
            // registration below is null-guarded — an unwired slot would otherwise
            // surface only as a VContainerException at LoginScene load (review fix:
            // conditional registration vs hard ctor dependency must fail loudly here).
            if (prologueOverlayPrefab == null)
            {
                Debug.LogError("[ProjectLifetimeScope] PrologueOverlay prefab is not assigned.");
            }
            // DialogueService resolves IDialogueView lazily; an unwired slot would surface only
            // as a hidden no-op (dialogueui opens nothing) at runtime — fail loudly here instead.
            if (dialogueOverlayPrefab == null)
            {
                Debug.LogError("[ProjectLifetimeScope] DialogueOverlay prefab is not assigned.");
            }
            // An unwired tutorial overlay would silently skip the MQ1 guided-build mask (the
            // step would still lock gameplay input with no visible guide) — fail loudly.
            if (tutorialGuideOverlayPrefab == null)
            {
                Debug.LogError("[ProjectLifetimeScope] TutorialGuideOverlay prefab is not assigned.");
            }
        }

        protected override void Configure(IContainerBuilder builder)
        {
            ValidateRequiredPrefabs();

            // NetworkClientBase + ILobbyClient pattern.
            // Inspector-assigned override wins; otherwise CreateInstance uses field defaults.
            NetworkConfig networkConfig = networkConfigOverride != null
                ? networkConfigOverride
                : ScriptableObject.CreateInstance<NetworkConfig>();
            builder.RegisterInstance(networkConfig);

            // GameConfig 의 모든 designer 값은 좁은 read-only 인터페이스 5개로만 노출한다
            // (IInputConfig / IOceanConfig / IPingConfig / IPushdConfig / IGatewayConfig).
            // Homestead 도메인 값들은 별도 HomesteadConfig 에셋으로 분리됨 (아래 등록 참고).
            // 소비자는 자신이 쓰는 인터페이스 하나만 [Inject] 받아야 하며 concrete GameConfig
            // 를 참조하면 코드 리뷰에서 막힘. 자세한 규칙은 GameConfig.cs 상단 주석 참고.
            //
            // Inspector slot 이 비어 있으면 fallback 으로 default ScriptableObject 를 생성
            // — 이 때는 EnablePushd=false / EnableGateway=false 라 PushClient 등록 안 됨 +
            // gateway URL resolution 도 미사용 (NetworkConfig.ServerAddress hardcoded).
            GameConfig effectiveGameConfig = gameConfig != null
                ? gameConfig
                : ScriptableObject.CreateInstance<GameConfig>();
            builder.RegisterInstance(effectiveGameConfig)
                .As<IInputConfig>()
                .As<IOceanConfig>()
                .As<IPingConfig>()
                .As<IPushdConfig>()
                .As<IGatewayConfig>()
                .AsSelf();

            // HomesteadConfig — Homestead 도메인 knob 전부 (맵 밴드, 확장, 입항 연출, 에디터
            // 베이크 프레임레이트). GameConfig 와 동일 규약: 좁은 인터페이스 2개로만 노출.
            // CreateInstance fallback 은 직렬화 기본값을 그대로 가지므로 미연결 슬롯에서도
            // 맵 생성·입항 연출이 동작한다.
            HomesteadConfig effectiveHomesteadConfig = homesteadConfig != null
                ? homesteadConfig
                : ScriptableObject.CreateInstance<HomesteadConfig>();
            // The SO keeps the ship-arrival binding and is exposed AsSelf so the composite below
            // can constructor-inject it for the static map-band fields. It is NO LONGER bound
            // As<IHomesteadMapConfig> directly — the RuntimeHomesteadMapConfig composite owns that
            // face so IHomesteadMapConfig.ExpansionCount can read the live AccountStore count
            // (advanced by L2C.ExpandTile) instead of the SO's Inspector field. Every
            // IHomesteadMapConfig consumer (OwnedAreaService, HomesteadFenceBinder) resolves the
            // composite unchanged; the SO's As<IHomesteadShipArrivalConfig> consumers are unaffected.
            builder.RegisterInstance(effectiveHomesteadConfig)
                .As<IHomesteadShipArrivalConfig>()
                .AsSelf();
            builder.Register<RuntimeHomesteadMapConfig>(Lifetime.Singleton)
                .As<IHomesteadMapConfig>();

            // DialogueConfig — 다이얼로그 오버레이 연출 튜닝 (타이프라이터 속도, 초상화 셰이크).
            // IDialogueConfig 로만 노출 (동일 규약). CreateInstance fallback 은 직렬화 기본값
            // 으로 동작한다.
            DialogueConfig effectiveDialogueConfig = dialogueConfig != null
                ? dialogueConfig
                : ScriptableObject.CreateInstance<DialogueConfig>();
            builder.RegisterInstance(effectiveDialogueConfig)
                .As<IDialogueConfig>();

            // PrologueConfig — the prologue cutscene's PRD values, exposed only as
            // IPrologueConfig (the GameConfig convention). The CreateInstance fallback
            // carries the PRD defaults, so an unwired slot still plays correctly.
            PrologueConfig effectivePrologueConfig = prologueConfig != null
                ? prologueConfig
                : ScriptableObject.CreateInstance<PrologueConfig>();
            builder.RegisterInstance(effectivePrologueConfig)
                .As<IPrologueConfig>();

            // TutorialConfig — exposed only as ITutorialConfig (same convention). CreateInstance
            // fallback carries the 3s MQ1 default so an unwired slot still drives the cinematic.
            TutorialConfig effectiveTutorialConfig = tutorialConfig != null
                ? tutorialConfig
                : ScriptableObject.CreateInstance<TutorialConfig>();
            builder.RegisterInstance(effectiveTutorialConfig)
                .As<ITutorialConfig>();

            builder.Register<NetworkSession>(Lifetime.Singleton);
            builder.Register<NetworkEventBus>(Lifetime.Singleton);

            // Phase I: IStatusClient — gatewayd 의 /endpoint/status 호출.
            // EnableGateway 분기는 SessionRecoveryManager 내부에서 (호출 여부 조절).
            // 항상 등록해야 SessionRecoveryManager 의 ctor 가 안전하게 inject 받음 —
            // 조건부 등록 + ctor 의 default 파라미터는 VContainer 버전에 따라 fragile.
            builder.Register<StatusClient>(Lifetime.Singleton).As<IStatusClient>().AsSelf();

            // IPostLoginGameStateLoader composition-root branch — mirrors the
            // IAuthBackend branch below. In the active #else path (no LocalBackend
            // defines) RemotePostLoginGameStateLoader is the sole impl, preserving
            // existing behavior. The #elif branch introduces PostLoginLoaderResolverForDev
            // for dev builds that compile both impls; the #if branch wires the
            // Steam-release-only local impl (Phase 4 vaporware, excluded until
            // FS1_STEAM_RELEASE is defined).
#if FS1_STEAM_RELEASE
            builder.Register<LocalPostLoginGameStateLoader>(Lifetime.Singleton)
                .As<IPostLoginGameStateLoader>().AsSelf();
#elif FS1_INCLUDE_LOCALBACKEND
            // Dev build: both impls compiled in; PostLoginLoaderResolverForDev dispatches by
            // BuildMode at call time and is the SOLE IPostLoginGameStateLoader. The two
            // concrete loaders register AsSelf-ONLY so the resolver can inject them
            // directly — mirrors the IAuthBackend branch below. Registering both loaders
            // As<IPostLoginGameStateLoader>() would create a fragile last-wins where
            // consumers (SessionRecoveryManager / LoginViewModel) resolve whichever
            // registered last instead of the build-mode dispatcher.
            builder.Register<RemotePostLoginGameStateLoader>(Lifetime.Singleton)
                .AsSelf();
            builder.Register<LocalPostLoginGameStateLoader>(Lifetime.Singleton).AsSelf();
            builder.Register<PostLoginLoaderResolverForDev>(Lifetime.Singleton)
                .As<IPostLoginGameStateLoader>();
#else
            // Network/Mobile build: LocalBackend excluded; fixed to Network impl.
            builder.Register<RemotePostLoginGameStateLoader>(Lifetime.Singleton)
                .As<IPostLoginGameStateLoader>().AsSelf();
#endif

            // IAuthCredentialStore — 자동 re-login 용 credential 저장소.
            // Walking-skeleton: 메모리 기반 (process lifetime). production 은
            // EncryptedPlayerPrefs 또는 platform-native secure storage 로 교체
            // (SESSION_TODO Phase I follow-up).
            //
            // MemoryAuthCredentialStore 는 `#if UNITY_EDITOR || DEVELOPMENT_BUILD`
            // 가드 (평문 password 보관, production 금지). 비-데브 플레이어 빌드
            // (Steam release / mobile release)는 NoOpAuthCredentialStore 를 등록 —
            // SessionRecoveryManager / LoginViewModel 의 ctor 의존을 충족시키되
            // credential 은 항상 부재로 보고하므로 자동 re-login 미동작
            // (LoginScene fallback). production credential store 가 land 되면
            // 이 #else 가 그 구현으로 교체된다.
#if UNITY_EDITOR || DEVELOPMENT_BUILD
            builder.Register<MemoryAuthCredentialStore>(Lifetime.Singleton)
                .As<IAuthCredentialStore>().AsSelf();
#else
            builder.Register<NoOpAuthCredentialStore>(Lifetime.Singleton)
                .As<IAuthCredentialStore>().AsSelf();
#endif

            // SessionRecoveryManager — OnSessionExpired 받아서 status 호출 + jitter +
            // 자동 re-login (credential 있을 시) + LoginScene fallback.
            // RegisterEntryPoint 는 build 직후 IInitializable.Initialize 를 호출하므로
            // 부팅 시점에 OnSessionExpired 구독이 보장된다 (이전의 RegisterBuildCallback
            // + eager Resolve 패턴 대체).
            builder.RegisterInstance(
                new SessionRecoveryOptions(SessionRecoveryOptions.ProductionJitterMaxMs));
            builder.Register<RandomSessionRecoveryDelayPolicy>(Lifetime.Singleton)
                .As<ISessionRecoveryDelayPolicy>();
            builder.RegisterEntryPoint<SessionRecoveryManager>(Lifetime.Singleton).AsSelf();
            // Server-time-synchronized clock. LobbyClient feeds it from Login
            // + Pong responses; business logic comparing against server _unix_sec
            // fields reads through GetUnixSec / GetDateTimeOffset.
            builder.Register<GameClock>(Lifetime.Singleton).As<IGameClock>().AsSelf();
            builder.Register<LobbyClient>(Lifetime.Singleton).As<ILobbyClient>().AsSelf();

            // PushClient: GameConfig.enablePushd=true 일 때만 등록.
            // false면 IPushClient resolve 시도가 VContainerException (AC: "PushClient 아예 생성 안 함").
            // ClientNetworkBootstrap은 IObjectResolver로 try-resolve 후 push==null이면 short-circuit.
            // IDisposable로도 등록 — VContainer 컨테이너 teardown 시 자동 Dispose(StopFetchLoop).
            // EnablePushd 는 IPushdConfig 를 거쳐서만 읽는다 — concrete 필드 접근 금지 규칙
            // (GameConfig.cs 주석)을 composition root 본인이 어기지 않도록 캐스팅.
            if (((IPushdConfig)effectiveGameConfig).EnablePushd)
            {
                builder.Register<PushClient>(Lifetime.Singleton)
                    .As<IPushClient>()
                    .As<IDisposable>()
                    .AsSelf();
            }

            // Asset loader (Addressables-backed). CMS loads via CmsManager.InitializeAsync(IAssetLoader); non-CMS new assets via direct LoadAsync.
            builder.Register<AddressablesAssetLoader>(Lifetime.Singleton).As<IAssetLoader>().AsSelf();

            // Shared tilemap provider — un-gated so both the Ocean scene (rendering +
            // pathfinding) and the localbackend Fleet backend (Phase 2, FS1_INCLUDE_LOCALBACKEND)
            // share one lazily-loaded, MarkInlandWaterAsLand-cleaned WorldTilemapData
            // singleton. Registered outside #if FS1_INCLUDE_LOCALBACKEND intentionally:
            // the Ocean scene needs it in ALL builds (Dev / Mobile / Steam).
            builder.Register<WorldTilemapProvider>(Lifetime.Singleton).As<IWorldTilemapProvider>();

            // Item icon loader — caches Addressables handles for Texture2D
            // icons used by UI Toolkit Views (MailHudView, HudChromeView currency pills).
            // IDisposable releases all handles on container teardown.
            builder.Register<ItemIconService>(Lifetime.Singleton)
                .As<IItemIconService>()
                .As<IDisposable>()
                .AsSelf();

            // Scene navigation
            builder.Register<GameSceneService>(Lifetime.Singleton).As<IGameSceneService>().AsSelf();

            // Persistent-HUD creation state machine (first-gameplay-scene lazy create,
            // login-reveal + MQ1-cinematic deferrals). Entry point: Initialize()
            // subscribes SceneManager.sceneLoaded right after build, Dispose()
            // unsubscribes on container teardown. See PersistentHudCoordinator.
            builder.RegisterEntryPoint<PersistentHudCoordinator>(Lifetime.Singleton).AsSelf();

            // Single ESC / back-button driver for the whole HUD, migrated from MainView.Update.
            // ITickable entry point so exactly one instance polls the keyboard regardless of
            // scene; the scene-default HUDs no longer each run an ESC Update loop.
            builder.RegisterEntryPoint<HudInputDriver>(Lifetime.Singleton).AsSelf();

            // Centralized safe-area authority. SafeAreaState is the single inset source of truth
            // (both interfaces + self); SafeAreaDriver is the ITickable entry point that polls
            // Screen.safeArea + Screen.orientation every frame and writes it. This is the ONLY
            // safe-area recompute path — it replaces every per-document GeometryChangedEvent
            // recompute, and the poll is what catches a same-pixel landscape↔landscape notch flip
            // (no GeometryChangedEvent fires for that). The driver no-ops until a HUD panel exists.
            builder.Register<SafeAreaState>(Lifetime.Singleton).AsImplementedInterfaces().AsSelf();
            builder.RegisterEntryPoint<SafeAreaDriver>(Lifetime.Singleton).AsSelf();

            // Stores — registered as both their concrete type (legacy callers) and
            // their domain interface (preferred for ViewModel injection).
            builder.Register<AccountStore>(Lifetime.Singleton).As<IAccountStore>().AsSelf();
            builder.Register<ItemStore>(Lifetime.Singleton).As<IItemStore>().AsSelf();
            builder.Register<FacilityStore>(Lifetime.Singleton).As<IFacilityStore>().AsSelf();
            builder.Register<CrewStore>(Lifetime.Singleton).As<ICrewStore>().AsSelf();
            builder.Register<FleetStore>(Lifetime.Singleton).As<IFleetStore>().AsSelf();
            builder.Register<MailStore>(Lifetime.Singleton).As<IMailStore>().AsSelf();
            builder.Register<TrackStore>(Lifetime.Singleton).As<ITrackStore>().AsSelf();
            builder.Register<TradeStore>(Lifetime.Singleton).As<ITradeStore>().AsSelf();
            // FriendStore (친구) — mode-agnostic cache; RemoteFriendBackend publishes the real server
            // FriendList online, LocalFriendBackend publishes the dev bot FriendList in localbackend mode.
            builder.Register<FriendStore>(Lifetime.Singleton).As<IFriendStore>().AsSelf();

            // Homestead ocean-button RedDot — derived display-state computer (fleet parked
            // stationary within dock range of a non-homestead port; see the class comment for the
            // layer-placement rationale). RegisterEntryPoint (DI_GUIDE Rule 4):
            // IInitializable.Initialize subscribes the FleetStore events right after container build,
            // so the checker is live before the first FleetStatus arrives.
            builder.RegisterEntryPoint<HomesteadOceanButtonRedDotChecker>(Lifetime.Singleton)
                .As<IHomesteadOceanButtonRedDotChecker>()
                .AsSelf();

            // Harvest-all ("모두 획득") RedDot — derived display-state computer (any placed facility
            // has settled, collectable output). Same RegisterEntryPoint shape as the ocean checker
            // above: IInitializable.Initialize subscribes the FacilityStore events right after
            // container build, so the badge is live before the first FacilityStatus arrives.
            builder.RegisterEntryPoint<HarvestAllRedDotChecker>(Lifetime.Singleton)
                .As<IHarvestAllRedDotChecker>()
                .AsSelf();

            // 메인 퀘스트 ready 연출 게이트 — TrackStore.MainQuestChanged 를 구독해
            // ready 퀘스트의 시작 대화 TODO + (PrevStartDialogueNo==0) 즉시 accept
            // 가드를 처리한다. RegisterEntryPoint: 첫 TrackStatus 도착 전에 구독 활성.
            builder.RegisterEntryPoint<MainQuestFlowService>(Lifetime.Singleton)
                .AsSelf();

            // auto-finish 메인 퀘스트 무음 자동 완료 — TrackStore.ProgressChanged/MainQuestChanged 를
            // 구독해 활성 퀘스트가 auto-finish 이고 완료되면 CompleteMainQuestAsync 를 발화한다.
            // 보상 클레임(MainViewModel) 경로와 분리; 씬/연출 무관. RegisterEntryPoint: 첫
            // TrackStatus 도착 전에 구독 활성.
            builder.RegisterEntryPoint<MainQuestAutoFinishService>(Lifetime.Singleton)
                .AsSelf();

            // 언락 공용 시스템 — CMS unlock 행을 EUnlockType 별 evaluator 로 평가해 UnlockNo
            // 별 잠금/가시 상태를 산출하고, TrackStore.MainQuestChanged/Loaded 에 맞춰
            // UnlockChanged 를 발화한다. 평가자는 IEnumerable<IUnlockEvaluator> 로 주입
            // (ConsoleCommandRegistry 선례); 새 타입(UserLevel 등)은 evaluator 한 개 추가로 끝난다.
            // RegisterEntryPoint: 첫 TrackStatus 도착 전에 Initialize 구독이 활성(DI_GUIDE Rule 4).
            builder.Register<MainQuestUnlockEvaluator>(Lifetime.Singleton).As<IUnlockEvaluator>();
            builder.RegisterEntryPoint<UnlockService>(Lifetime.Singleton)
                .As<IUnlockService>().AsSelf();

            // CMS provider — singleton wrapper around CmsManager. Replaces
            // the per-call `new CmsProvider()` pattern.
            builder.Register<CmsProvider>(Lifetime.Singleton).As<ICmsProvider>().AsSelf();

            // Popup prefab + factories — Factory creates the view lazily and
            // ViewModelFactory injects shared stores into each new VM instance.
            if (productionPopupViewPrefab != null)
            {
                builder.RegisterInstance(productionPopupViewPrefab);
            }
            builder.Register<ProductionPopupViewModelFactory>(Lifetime.Singleton);
            builder.Register<ProductionPopupFactory>(Lifetime.Singleton);
            // 공관(Gover) tile-expansion popup — same lazy-factory shape as the production popup.
            if (goverPopupViewPrefab != null)
            {
                builder.RegisterInstance(goverPopupViewPrefab);
            }
            builder.Register<FS1.ViewModels.Homestead.GoverPopupViewModelFactory>(Lifetime.Singleton);
            builder.Register<GoverPopupFactory>(Lifetime.Singleton);
            if (portPopupViewPrefab != null)
            {
                builder.RegisterInstance(portPopupViewPrefab);
            }
            builder.Register<PortPopupViewModelFactory>(Lifetime.Singleton);
            builder.Register<PortPopupFactory>(Lifetime.Singleton);

            // Chat popup + settings popup — no ViewModelFactory needed
            // (singleton VM, no per-open context argument).
            builder.Register<FS1.ViewModels.Chat.ChatPopupViewModel>(Lifetime.Singleton);
            builder.Register<PopupFactory<FS1.Views.Chat.ChatPopupView>>(Lifetime.Singleton);
            if (chatPopupViewPrefab != null)
            {
                builder.RegisterInstance(chatPopupViewPrefab);
            }
            builder.Register<PopupFactory<FS1.Views.Chat.ChatSettingsPopupView>>(Lifetime.Singleton);
            if (chatSettingsPopupViewPrefab != null)
            {
                builder.RegisterInstance(chatSettingsPopupViewPrefab);
            }

            // Storage (창고) popup — parameterless generic factory + DI-singleton VM
            // (Chat precedent). Opened from MainViewModel.OnStorageClicked.
            builder.Register<FS1.ViewModels.Storage.StoragePopupViewModel>(Lifetime.Singleton);
            builder.Register<PopupFactory<FS1.Views.Storage.StoragePopupView>>(Lifetime.Singleton);
            if (storagePopupViewPrefab != null)
            {
                builder.RegisterInstance(storagePopupViewPrefab);
            }
            // Storage facility click → storage popup: self-gates on EFacilityType.Storage and reuses
            // the parameterless PopupFactory above (mirrors ProductionPopupFactory/GoverPopupFactory).
            builder.Register<StoragePopupFactory>(Lifetime.Singleton);

            // Shipyard (조선소) popup — parameterless generic factory + DI-singleton VM (Storage
            // precedent). The VM injects IShipyardBackend (InputBlocking-decorated port) + FleetStore
            // + ICmsProvider + IItemStore. Opened from a shipyard facility click.
            builder.Register<FS1.ViewModels.Shipyard.ShipyardPopupViewModel>(Lifetime.Singleton);
            builder.Register<PopupFactory<FS1.Views.Shipyard.ShipyardPopupView>>(Lifetime.Singleton);
            if (shipyardPopupViewPrefab != null)
            {
                builder.RegisterInstance(shipyardPopupViewPrefab);
            }
            // Shipyard facility click → shipyard popup: self-gates on EFacilityType.Shipyard and
            // reuses the parameterless PopupFactory above (mirrors StoragePopupFactory).
            builder.Register<ShipyardPopupFactory>(Lifetime.Singleton);

            // 함대 편성(FleetPopup) popup — DI-singleton VM + parameterless generic PopupFactory
            // (Shipyard precedent). The VM injects IFleetStore + ICrewStore + IItemStore +
            // ICmsProvider + IFleetBackend (the InputBlocking-decorated port). FleetPopupFactory is a
            // dedicated parameterized factory (Open(ShipId? focusShipId)) that reuses the generic
            // PopupFactory and applies the focus via the singleton VM. Opened from the HUD 함대 button
            // / a homestead ship click (wired in a later task).
            builder.Register<FS1.ViewModels.Fleet.FleetPopupViewModel>(Lifetime.Singleton);
            builder.Register<PopupFactory<FS1.Views.Fleet.FleetPopupView>>(Lifetime.Singleton);
            if (fleetPopupViewPrefab != null)
            {
                builder.RegisterInstance(fleetPopupViewPrefab);
            }
            builder.Register<FleetPopupFactory>(Lifetime.Singleton);

            // Reward acquired (보상 획득) popup — dedicated RewardPopupFactory (not generic
            // PopupFactory<T>) because Open() takes the acquired-reward list. Opened from
            // MainViewModel on a successful main-quest reward claim; reusable for any
            // future item-acquisition path.
            builder.Register<FS1.Factories.RewardPopupFactory>(Lifetime.Singleton);
            if (rewardPopupViewPrefab != null)
            {
                builder.RegisterInstance(rewardPopupViewPrefab);
            }

            // Single reward-popup presentation service — maps a server-granted ItemDiff to
            // reward entries and opens the popup via RewardPopupFactory. Both the quest-reward
            // claim and harvest-all route through ShowFromDiff so the open lives in ONE place
            // (CLIENT_RULE: per-callsite open, never transport). Injected by MainViewModel.
            builder.Register<FS1.Models.Application.RewardPresentationService>(Lifetime.Singleton)
                .As<FS1.Models.Application.IRewardPresentationService>()
                .AsSelf();

            // SaveList popup — shown from the Steam login screen for both
            // LoadGame and ManageSaves modes. Uses a dedicated SaveListPopupFactory
            // (not generic PopupFactory<T>) because Open() requires a SaveListMode arg.
            // Gated so Mobile builds (FS1_INCLUDE_LOCALBACKEND=OFF) skip these
            // registrations entirely; the SaveListView type is also gated so there
            // is no dangling type reference in Mobile builds.
            // Shared confirm popup — registered UNGATED so ConfirmPopupFactory can
            // open it from any scene/build. SaveListPopupFactory injects this factory
            // instead of caching its own confirm instance.
            if (confirmDeleteSavePopupPrefab != null)
            {
                builder.RegisterInstance(confirmDeleteSavePopupPrefab);
            }
            builder.Register<FS1.Factories.ConfirmPopupFactory>(Lifetime.Singleton);

#if FS1_INCLUDE_LOCALBACKEND
            builder.Register<FS1.ViewModels.Login.SaveListViewModelFactory>(Lifetime.Singleton);
            builder.Register<FS1.Factories.SaveListPopupFactory>(Lifetime.Singleton);
            if (saveListPopupPrefab != null)
            {
                builder.RegisterInstance(saveListPopupPrefab);
            }
#endif

            // Application State / Services — Singleton, sit between ViewModels and
            // Stores. Owns global UI-mode flags (BottomTray open, gameplay input
            // blockers) so ViewModels stay narrow Presentation layer.
            builder.Register<BottomTrayState>(Lifetime.Singleton)
                .As<IReadOnlyBottomTrayState>()
                .As<IBottomTrayState>()
                .AsSelf();
            builder.Register<GameplayInputBlockState>(Lifetime.Singleton)
                .As<IReadOnlyGameplayInputBlockState>()
                .As<IGameplayInputBlockState>()
                .AsSelf();

            // Global server-request input blocker (.omc/plans/server-request-input-blocker.md).
            // The id-keyed in-flight registry: read-only + writable + self, like every
            // Application State (CLIENT_RULE §3 read/write split).
            builder.Register<ServerRequestBlockState>(Lifetime.Singleton)
                .As<IReadOnlyServerRequestBlockState>()
                .As<IServerRequestBlockState>()
                .AsSelf();
            // The single side-effect writer + watchdog. Registered EXACTLY ONCE as an
            // entry point so the Track-facing IServerRequestBlockService and the
            // ITickable watchdog/overlay instance are the SAME object. A
            // Register<>()+RegisterEntryPoint<>() pair would create TWO instances and
            // silently split the watchdog/Stage-2/overlay state from Track (the hazard
            // the codebase warns about for split registrations). The IInputBlockOverlay
            // it injects is registered with the InputBlockOverlay prefab below.
            builder.RegisterEntryPoint<ServerRequestBlockService>(Lifetime.Singleton)
                .As<IServerRequestBlockService>()
                .AsSelf();

            // Scene-readiness gate — aggregate, self-registering ready-signal spanning
            // the LoginScene→HomesteadScene boundary, so it lives on the persistent root
            // (DontDestroyOnLoad). The async homestead visual loaders register pending
            // tokens; GameSceneService.LoadHomesteadAsync awaits the gate before reveal.
            // Timeout supplied via options (DI_GUIDE Rule 1 — no primitive ctor param);
            // 15000 ms is a QA-tunable hang-detection budget.
            builder.Register<SceneReadinessGate>(Lifetime.Singleton)
                .As<IReadOnlySceneReadinessGate>()
                .As<ISceneReadinessGate>()
                .AsSelf();
            builder.RegisterInstance(new SceneReadinessGateOptions(15000));

            builder.Register<ServerErrorService>(Lifetime.Singleton);

            builder.Register<BottomTrayService>(Lifetime.Singleton)
                .As<IBottomTrayService>().AsSelf();
            builder.Register<FacilityEditState>(Lifetime.Singleton)
                .As<IReadOnlyFacilityEditState>()
                .As<IFacilityEditState>()
                .AsSelf();
            builder.Register<FacilityEditService>(Lifetime.Singleton)
                .As<IFacilityEditService>().AsSelf();
            // Project-scoped bridge from the scene-scoped FacilitySpawner to the persistent tutorial
            // overlay (replaces the former FacilitySpawner.Current static; CLIENT_RULE §10.6). The
            // Homestead spawner registers itself on load; the overlay reads via the read-only face.
            builder.Register<HomesteadFacilityLocator>(Lifetime.Singleton)
                .As<IReadOnlyHomesteadFacilityLocator>()
                .As<IHomesteadFacilityLocator>()
                .AsSelf();
            builder.Register<InteractionState>(Lifetime.Singleton)
                .As<IReadOnlyInteractionState>()
                .As<IInteractionState>()
                .AsSelf();
            builder.Register<InputBoundaryService>(Lifetime.Singleton)
                .As<IInputBoundaryService>()
                .AsSelf();
            builder.Register<PortNavigationService>(Lifetime.Singleton)
                .As<IPortNavigationService>()
                .AsSelf();
            builder.Register<CameraFollowService>(Lifetime.Singleton)
                .As<ICameraFollowService>()
                .AsSelf();

            // Shared HUD-overlay stack. Each feature HUD's Service pushes a
            // title source + Close callback when it opens, and disposes the
            // returned scope when it closes. HudChromeView subscribes to this
            // single state — it no longer references any feature-specific
            // HudState/Service. Registered before Port/Inn services so they
            // can constructor-inject IHudOverlayState.
            builder.Register<HudOverlayState>(Lifetime.Singleton)
                .As<IReadOnlyHudOverlayState>()
                .As<IHudOverlayState>()
                .AsSelf();

            // PortHud state + service. PortHudService resolves PortHudView
            // lazily via IObjectResolver at Open() time, breaking the apparent
            // Service←View cycle without a View→Service Bind callback. This
            // VContainer version does not auto-generate an implicit Func<T>
            // factory for arbitrary registered types, so IObjectResolver is
            // used directly instead of an injected Func<PortHudView>.
            // Friend homestead visit (친구 마을 방문) state — seeded by GameSceneService before a gated
            // full-reload of HomesteadScene into "visitor" mode, read at scene build by the
            // visitor-aware systems (FacilitySpawner / OwnedAreaService / HomesteadLifetimeScope /
            // HUD). Project-scoped so it survives the Single reload, like PortHudState.
            builder.Register<FriendVisitState>(Lifetime.Singleton)
                .As<IReadOnlyFriendVisitState>()
                .As<IFriendVisitState>()
                .AsSelf();

            builder.Register<PortHudState>(Lifetime.Singleton)
                .As<IReadOnlyPortHudState>()
                .As<IPortHudState>()
                .AsSelf();
            builder.Register<PortHudService>(Lifetime.Singleton)
                .As<IPortHudService>()
                .AsSelf();

            // Inn (여관) popup — opened from PortHudView's 여관 tile via the generic
            // parameterless PopupFactory<InnPopupView> (Market/Chat/Storage precedent).
            // The factory lazily Instantiates the registered prefab instance + caches
            // it DontDestroyOnLoad. No HUD state/service and no HudOverlayState push:
            // the popup renders over the Port HUD (which keeps its currency pills), so
            // it never touches the TopBar. The Scoped VM is registered with the other
            // ViewModels below.
            builder.Register<PopupFactory<InnPopupView>>(Lifetime.Singleton);
            if (innPopupViewPrefab != null)
            {
                builder.RegisterInstance(innPopupViewPrefab);
            }

            // Market (교역소) popup — opened from PortHudView's 교역소 tile via the generic
            // parameterless PopupFactory<MarketPopupView> (Chat/Storage precedent). The
            // factory injects the registered prefab instance; the Scoped VM is registered
            // with the other ViewModels below. No HUD state/service: a popup pushes nothing
            // onto HudOverlayState and never touches the TopBar.
            builder.Register<PopupFactory<MarketPopupView>>(Lifetime.Singleton);
            if (marketPopupViewPrefab != null)
            {
                builder.RegisterInstance(marketPopupViewPrefab);
            }

            // Shared item-quantity popup — a global ungated singleton (ConfirmPopup pattern),
            // opened from the market 구매 button and the storage load/unload flow. The
            // ItemQuantityPopupFactory lazily instantiates the registered prefab and forwards an
            // ItemQuantityPopupParams snapshot; the popup is VM-less + callback-driven. Like Market,
            // it pushes nothing onto HudOverlayState. MarketBuyPopupViewModelFactory is KEPT — the
            // market call site uses it to build the popup's params snapshot from live stores.
            if (itemQuantityPopupViewPrefab != null)
            {
                builder.RegisterInstance(itemQuantityPopupViewPrefab);
            }
            builder.Register<MarketBuyPopupViewModelFactory>(Lifetime.Singleton);
            builder.Register<MarketSellPopupViewModelFactory>(Lifetime.Singleton);
            builder.Register<ItemQuantityPopupFactory>(Lifetime.Singleton).AsSelf();

            // Mail HUD state + service — same shape as Inn/Market (slim
            // 1-file state, service uses HudOverlayState's PushLocalized
            // for the localized "메일함" title).
            builder.Register<MailHudState>(Lifetime.Singleton)
                .As<IReadOnlyMailHudState>()
                .As<IMailHudState>()
                .AsSelf();
            builder.Register<MailHudService>(Lifetime.Singleton)
                .As<IMailHudService>()
                .AsSelf();

            // 거래소 HUD state + service — the Mail twin (the second focused-overlay user of
            // the shared chrome title/close; PushLocalized "거래소" + Gold pill).
            builder.Register<AuctionHudState>(Lifetime.Singleton)
                .As<IReadOnlyAuctionHudState>()
                .As<IAuctionHudState>()
                .AsSelf();
            builder.Register<AuctionHudService>(Lifetime.Singleton)
                .As<IAuctionHudService>()
                .AsSelf();

            // 길드 HUD state + service — the Auction/Mail twin (focused-overlay user of the shared
            // chrome title/close; PushLocalized "길드" + Gold pill).
            builder.Register<GuildHudState>(Lifetime.Singleton)
                .As<IReadOnlyGuildHudState>()
                .As<IGuildHudState>()
                .AsSelf();
            builder.Register<GuildHudService>(Lifetime.Singleton)
                .As<IGuildHudService>()
                .AsSelf();

            // 길드 가입 안내 popup (no-guild onboarding) — parameterless PopupFactory<T> + the prefab
            // as an asset instance (Chat/Storage precedent). GuildHudService routes to it.
            builder.Register<PopupFactory<FS1.Views.Guild.GuildJoinPopupView>>(Lifetime.Singleton);
            if (guildJoinPopupViewPrefab != null)
            {
                builder.RegisterInstance(guildJoinPopupViewPrefab);
            }

            // 친구 팝업 (친구 목록/요청/추가/추천 4탭 모달) — parameterless PopupFactory<T> + the prefab as
            // an asset instance (Guild/Inn/Market precedent). Opened via PopupFactory<FriendPopupView>.
            builder.Register<PopupFactory<FS1.Views.Friend.FriendPopupView>>(Lifetime.Singleton);
            if (friendPopupViewPrefab != null)
            {
                builder.RegisterInstance(friendPopupViewPrefab);
            }

            // 팝업 "열림" 진실 (PopupViewBase 가 자기 전이점에서 기록) + 퀘스트 추적용 단일 UI-뷰
            // 가시성 파사드. 파사드는 *HudState + PopupVisibilityState 를 집계만 한다(매니저 안 읽음).
            // 구독을 Initialize 에서 하므로(DI_GUIDE Rule 3/4) RegisterEntryPoint 로 등록한다.
            builder.Register<PopupVisibilityState>(Lifetime.Singleton)
                .As<IReadOnlyPopupVisibilityState>()
                .As<IPopupVisibilityState>()
                .AsSelf();
            builder.RegisterEntryPoint<UiViewVisibilityState>(Lifetime.Singleton)
                .As<IReadOnlyUiViewState>()
                .AsSelf();

            // 항구 팝업의 열린-항구 식별자 (PortPopupView 가 단일 writer). PopupVisibilityState 의
            // EUiView.PortPopup 가 "팝업 열림"만 알려주는 반면, 이건 어느 항구인지(No)를 보유한다 —
            // MQ5 가이드가 타깃 항구 일치 판정에 사용. Singleton 이라 영속 PortPopupView(캐시) 와
            // 씬-스코프 MQ5 Ocean 스텝이 같은 인스턴스를 공유한다.
            builder.Register<PortPopupState>(Lifetime.Singleton)
                .As<IReadOnlyPortPopupState>()
                .As<IPortPopupState>()
                .AsSelf();

            // Dialogue overlay brain — pure-C# Application Service owning the advance/close
            // state machine + the "Dialogue" GameplayInputBlockState modal toggle. Ctor-injects
            // ICmsProvider (:486), IGameplayInputBlockState (:543), and the built-in
            // IObjectResolver (lazy IDialogueView resolve at Open). The console command injects
            // IDialogueService.
            builder.Register<DialogueService>(Lifetime.Singleton)
                .As<IDialogueService>()
                .AsSelf();

            // Cinematic presentation state — single ReactiveProperty<bool> gating the
            // deferred-HUD branch in OnHomesteadRevealed (Option A). Set by the scene-scoped
            // MQ1 cinematic runner; read by the App composition root at reveal. Singleton so
            // it spans the pre-reveal arm → reveal → cinematic-exit lifecycle on one instance.
            builder.Register<CinematicPresentationState>(Lifetime.Singleton)
                .As<IReadOnlyCinematicPresentationState>()
                .As<ICinematicPresentationState>()
                .AsSelf();

            // Quest-presentation pipeline — the long-term tutorial spine. Singleton holding
            // scene-scoped steps that self-register/unregister (so it never retains a dead scene
            // object). MainQuestFlowService injects it as the single presentation-agnostic hook.
            builder.Register<QuestPresentationPipeline>(Lifetime.Singleton)
                .As<IQuestPresentationPipeline>()
                .AsSelf();

            // Quest HUD section visibility lock — single ReactiveProperty<bool> hiding the
            // MainView quest section during the MQ1 No.1 pre-dialogue window. Written by
            // MainQuestFlowService (the Application Service), read by MainViewModel (delegated
            // to the View). Singleton so it spans the deferred-HUD creation; registered as a
            // sibling of CinematicPresentationState so both are available before the persistent
            // HUD (MainView/MainViewModel) is created in OnHomesteadRevealed.
            builder.Register<QuestHudSectionState>(Lifetime.Singleton)
                .As<IReadOnlyQuestHudSectionState>()
                .As<IQuestHudSectionState>()
                .AsSelf();

            // Reward-presentation gate — single ReactiveProperty<bool> that is true while the
            // 보상 획득 popup is on screen. Set true by MainViewModel BEFORE the reward claim
            // round-trip (the quest advances synchronously inside it) and cleared when the
            // popup closes; MainQuestFlowService reads it to DEFER the next quest's start
            // dialogue until the reward popup is dismissed. Singleton so the writer
            // (MainViewModel / RewardPopupView) and the reader (MainQuestFlowService) share
            // one instance across the deferred-HUD creation.
            builder.Register<RewardPresentationState>(Lifetime.Singleton)
                .As<IReadOnlyRewardPresentationState>()
                .As<IRewardPresentationState>()
                .AsSelf();

            // Guided-tutorial highlight state (CLIENT_RULE §13) — Stage + TargetFacilityNo.
            // Written by the scene-scoped MqPlaceFacilityPresentationStep (writable face),
            // rendered by the persistent TutorialGuideOverlayView (read-only face). Singleton
            // so the overlay (DontDestroyOnLoad) and per-scene steps share one instance.
            builder.Register<TutorialGuideState>(Lifetime.Singleton)
                .As<IReadOnlyTutorialGuideState>()
                .As<ITutorialGuideState>()
                .AsSelf();

            // MainQuestGuide highlight state (CLIENT_RULE §13) — the non-blocking
            // quest-tap hint, kept as its own Singleton (not folded into
            // TutorialGuideState) so the tutorial's single-writer invariant gains no
            // second writer.
            builder.Register<MainQuestGuideState>(Lifetime.Singleton)
                .As<IReadOnlyMainQuestGuideState>()
                .As<IMainQuestGuideState>()
                .AsSelf();
            // MainQuestGuideController — the guide's workflow + IMainQuestGuideService impl.
            // Entry point (IInitializable) so it subscribes to SceneManager.activeSceneChanged
            // at boot for scene-away cancel (DI_GUIDE Rule 4); IDisposable unsubscribes.
            builder.RegisterEntryPoint<MainQuestGuideController>(Lifetime.Singleton)
                .As<IMainQuestGuideService>()
                .AsSelf();

            // Idle input-activity tracker — the single per-frame reader of "seconds since last
            // deliberate input" (bare mouse-move excluded), consumed by the idle guide driver.
            // ITickable entry point (SafeAreaDriver / HudInputDriver precedent).
            builder.RegisterEntryPoint<InputActivityService>(Lifetime.Singleton)
                .As<IInputActivityService>()
                .AsSelf();
            // MainQuest guide idle auto-trigger — raises IQuestIdleTriggerNotifier.Triggered after
            // GuideTriggerIdleSec of inactivity so HudHeaderSection runs the quest-section tap;
            // x2 backoff per user dismiss. ITickable + IInitializable (subscribes GuideDismissed).
            builder.RegisterEntryPoint<MainQuestIdleGuideDriver>(Lifetime.Singleton)
                .As<IQuestIdleTriggerNotifier>()
                .AsSelf();

            // Build mode — plain (non-reactive) Application State holding the
            // active distribution variant (Dev / Mobile / Steam), mutated via
            // BuildModeService. The Login screen's build switcher applies it.
            builder.Register<BuildModeState>(Lifetime.Singleton)
                .As<IReadOnlyBuildModeState>()
                .As<IBuildModeState>()
                .AsSelf();
            builder.Register<BuildModeService>(Lifetime.Singleton)
                .As<IBuildModeService>()
                .AsSelf();

            // Backend ports (Remote vs Local per domain) + the LocalBackend infra they need,
            // extracted for readability (mirrors RegisterDebugConsole). See RegisterBackendPorts.
            RegisterBackendPorts(builder);

            // Inn freshness policy + gated crew/port_status fetch shared by the PortScene-entry
            // warmup (PortHudView) and the inn popup (InnPopupViewModel). Reads the CrewStore
            // port-inn cache; only fetches when the cached snapshot is missing/expired.
            builder.Register<PortInnService>(Lifetime.Singleton).As<IPortInnService>();

            // ViewModels — Scoped so VContainer can inject Store dependencies into
            // them when MonoBehaviour Views are wired up via [Inject].
            builder.Register<MainViewModel>(Lifetime.Scoped);
            builder.Register<TopBarViewModel>(Lifetime.Scoped);
            builder.Register<PortHudViewModel>(Lifetime.Scoped);
            builder.Register<InnPopupViewModel>(Lifetime.Scoped);
            builder.Register<MarketPopupViewModel>(Lifetime.Scoped);
            builder.Register<MailHudViewModel>(Lifetime.Scoped);
            builder.Register<AuctionHudViewModel>(Lifetime.Scoped);
            builder.Register<GuildHudViewModel>(Lifetime.Scoped);
            builder.Register<GuildJoinPopupViewModel>(Lifetime.Scoped);
            builder.Register<FS1.ViewModels.Friend.FriendPopupViewModel>(Lifetime.Scoped);

            // Persistent UI prefabs — VContainer instantiates and keeps them alive
            // across scene transitions. Registers the MonoBehaviour itself so
            // Show()/Resolve<>() callers receive the live instance.
            if (toastMsgPrefab != null)
            {
                builder.RegisterComponentInNewPrefab(toastMsgPrefab, Lifetime.Scoped)
                    .DontDestroyOnLoad();
            }
            // Loading overlay — ToastMsg pattern. Scoped + DontDestroyOnLoad so the one
            // instance survives every scene transition; As<ILoadingOverlay> so the
            // coordinator (GameSceneService) injects the interface, AsSelf for eager
            // resolve below. Eagerly instantiated (hidden) in RegisterBuildCallback so it
            // exists before the first in-game transition.
            if (loadingOverlayPrefab != null)
            {
                builder.RegisterComponentInNewPrefab(loadingOverlayPrefab, Lifetime.Scoped)
                    .DontDestroyOnLoad()
                    .As<FS1.Core.UI.ILoadingOverlay>()
                    .AsSelf();
            }
            // Input-block overlay — same ownership pattern as LoadingOverlay. Scoped +
            // DontDestroyOnLoad so the one instance survives every scene; As<IInputBlockOverlay>
            // so ServerRequestBlockService injects the interface, AsSelf for the eager hidden
            // resolve below.
            if (inputBlockOverlayPrefab != null)
            {
                builder.RegisterComponentInNewPrefab(inputBlockOverlayPrefab, Lifetime.Scoped)
                    .DontDestroyOnLoad()
                    .As<FS1.Core.UI.IInputBlockOverlay>()
                    .AsSelf();
            }
            // Prologue overlay — same ownership pattern as LoadingOverlay. Scoped +
            // DontDestroyOnLoad; As<IPrologueOverlay> for the LoginViewModel gating
            // branch, AsSelf for the eager hidden instantiation below.
            if (prologueOverlayPrefab != null)
            {
                builder.RegisterComponentInNewPrefab(prologueOverlayPrefab, Lifetime.Scoped)
                    .DontDestroyOnLoad()
                    .As<FS1.Core.UI.IPrologueOverlay>()
                    .AsSelf();
            }
            // Dialogue overlay View — same ownership pattern. AsSelf for the eager hidden
            // instantiation below; As<IDialogueView> so DialogueService can resolve the render
            // port lazily. Deliberately NOT As<IDialogueService> — a MonoBehaviour must not own
            // the gameplay-input toggle (CLIENT_RULE §3); the pure-C# DialogueService does.
            if (dialogueOverlayPrefab != null)
            {
                builder.RegisterComponentInNewPrefab(dialogueOverlayPrefab, Lifetime.Scoped)
                    .DontDestroyOnLoad()
                    .As<FS1.Views.Dialogue.IDialogueView>()
                    .AsSelf();
            }
            // Tutorial guide overlay — same ownership pattern. AsSelf only: it is a pure
            // binder-style renderer of IReadOnlyTutorialGuideState (no service port — nothing
            // calls INTO it), eagerly instantiated hidden at boot below.
            if (tutorialGuideOverlayPrefab != null)
            {
                builder.RegisterComponentInNewPrefab(tutorialGuideOverlayPrefab, Lifetime.Scoped)
                    .DontDestroyOnLoad()
                    .AsSelf();
            }
            if (popupManagerPrefab != null)
            {
                // .AsSelf() is mandatory: chaining .As<IReadOnlyPopupPresence>() alone would drop
                // the concrete self-registration that PopupViewBase / PersistentHudCoordinator /
                // HudInputDriver resolve. The idle guide driver reads the interface (all-popup
                // "any open?" signal, incl. Fleet/reward which carry no ViewKey).
                builder.RegisterComponentInNewPrefab(popupManagerPrefab, Lifetime.Scoped)
                    .DontDestroyOnLoad()
                    .As<IReadOnlyPopupPresence>()
                    .AsSelf();
            }
            if (hudManagerPrefab != null)
            {
                builder.RegisterComponentInNewPrefab(hudManagerPrefab, Lifetime.Scoped)
                    .DontDestroyOnLoad();
            }
            // Always-on consolidated chrome + the shared bottom tray, both persistent across scenes
            // like MainView was. HomesteadHud / OceanHud are the THIN scene-default root HUDs — the
            // coordinator SetRoots whichever is active and drives OnEnter/OnLeave; each declares its
            // per-scene currency + chrome base entry (the visible medals live in the always-on chrome).
            if (hudChromeViewPrefab != null)
            {
                builder.RegisterComponentInNewPrefab(hudChromeViewPrefab, Lifetime.Scoped)
                    .DontDestroyOnLoad();
            }
            if (bottomTrayViewPrefab != null)
            {
                builder.RegisterComponentInNewPrefab(bottomTrayViewPrefab, Lifetime.Scoped)
                    .DontDestroyOnLoad();
            }
            if (homesteadHudPrefab != null)
            {
                builder.RegisterComponentInNewPrefab(homesteadHudPrefab, Lifetime.Scoped)
                    .DontDestroyOnLoad();
            }
            if (oceanHudPrefab != null)
            {
                builder.RegisterComponentInNewPrefab(oceanHudPrefab, Lifetime.Scoped)
                    .DontDestroyOnLoad();
            }
            if (portHudViewPrefab != null)
            {
                builder.RegisterComponentInNewPrefab(portHudViewPrefab, Lifetime.Scoped)
                    .DontDestroyOnLoad();
            }
            // (Inn 여관 and Market 교역소 are popups, not persistent HUDs — their prefabs are
            // registered as asset instances for PopupFactory<InnPopupView> /
            // PopupFactory<MarketPopupView> to lazily Instantiate, above.)
            if (mailHudViewPrefab != null)
            {
                builder.RegisterComponentInNewPrefab(mailHudViewPrefab, Lifetime.Scoped)
                    .DontDestroyOnLoad();
            }
            if (auctionHudViewPrefab != null)
            {
                builder.RegisterComponentInNewPrefab(auctionHudViewPrefab, Lifetime.Scoped)
                    .DontDestroyOnLoad();
            }
            if (guildHudViewPrefab != null)
            {
                builder.RegisterComponentInNewPrefab(guildHudViewPrefab, Lifetime.Scoped)
                    .DontDestroyOnLoad();
            }

            // Inject into BootstrapController (found in this scene's hierarchy)
            builder.RegisterComponentInHierarchy<BootstrapController>();
            builder.RegisterComponentInHierarchy<ClientNetworkBootstrap>();

#if UNITY_EDITOR || DEVELOPMENT_BUILD
            RegisterDebugConsole(builder);
#endif

            // Eagerly instantiate stores at container build time so their
            // ClientNetwork event subscriptions are active BEFORE login.
            // Without this, VContainer's Singleton lifetime is lazy and the
            // stores are only created when first resolved (e.g. FacilitySpawner
            // in MainScene), by which time ItemStatus/FacilityStatus packets
            // have already been published to zero subscribers and lost.
            builder.RegisterBuildCallback(resolver =>
            {
                resolver.Resolve<AccountStore>();
                resolver.Resolve<ItemStore>();
                resolver.Resolve<FacilityStore>();
                resolver.Resolve<CrewStore>();
                resolver.Resolve<FleetStore>();
                resolver.Resolve<MailStore>();
                resolver.Resolve<TrackStore>();
                resolver.Resolve<TradeStore>();
                resolver.Resolve<FriendStore>();
                resolver.Resolve<ServerErrorService>();
                resolver.Resolve<ItemIconService>();
                // SessionRecoveryManager 는 RegisterEntryPoint 로 등록되어 있어
                // build 직후 Initialize 가 호출되며 거기서 OnSessionExpired 를
                // 구독한다 — 여기서 별도로 Resolve 할 필요 없음.

                // Eagerly instantiate persistent UI prefabs so static entry points
                // (e.g. ToastMsg.Show) work immediately after container build.
                // ToastMsg 만 즉시 생성 — 글로벌 알림이 일찍부터 가능해야 한다
                // (CMS 의존 없음). 나머지 HUD 는 BootstrapController 가 CMS 초기화 후 생성.
                if (toastMsgPrefab != null)
                {
                    resolver.Resolve<ToastMsg>();
                }

                // Loading overlay — eager + hidden like ToastMsg (no CMS dependency), so it
                // is alive in every scene and exists before the first in-game transition.
                // It stays hidden (LoadingOverlay starts display:none) until Show().
                if (loadingOverlayPrefab != null)
                {
                    resolver.Resolve<FS1.Core.UI.LoadingOverlay>();
                }

                // Input-block overlay — eager + hidden like LoadingOverlay (no CMS
                // dependency), so it is alive in every scene and exists before the first
                // tracked server request. It stays hidden (display:none) until SetBlocking.
                // ServerRequestBlockService is a RegisterEntryPoint, so it is constructed at
                // build and needs this IInputBlockOverlay instance available.
                if (inputBlockOverlayPrefab != null)
                {
                    resolver.Resolve<FS1.Core.UI.InputBlockOverlay>();
                }

                // Prologue overlay — eager + hidden like LoadingOverlay (no CMS
                // dependency), so it exists before the first post-login gating branch
                // can call PlayAsync. It stays hidden (display:none) until then.
                if (prologueOverlayPrefab != null)
                {
                    resolver.Resolve<FS1.Views.Prologue.PrologueOverlay>();
                }

                // Dialogue overlay — eager + hidden at BOOT (not at CreatePersistentHud, which
                // only runs at the Homestead/Ocean reveal). The overlay must exist in LoginScene
                // too, so resolving here runs the View's Start() early; the DontDestroyOnLoad
                // instance is then present in every scene. It has no CMS dependency to construct
                // (CMS is touched only at Open), so a boot resolve is safe.
                if (dialogueOverlayPrefab != null)
                {
                    resolver.Resolve<FS1.Views.Dialogue.DialogueOverlayView>();
                }

                // Tutorial guide overlay — eager + hidden at boot (root carries the "hidden"
                // class until TutorialGuideState.Stage leaves None), so the DontDestroyOnLoad
                // instance exists before the first guided stage can fire on Homestead.
                if (tutorialGuideOverlayPrefab != null)
                {
                    resolver.Resolve<FS1.Views.Tutorial.TutorialGuideOverlayView>();
                }

                // NOTE: the LocalBackend SQLite schema is NOT eager-initialized here
                // anymore. The DB is now ENCRYPTED with a SQLCipher key derived from
                // the SteamID, and the SteamID is only known asynchronously at login
                // (after this container is built). The keyed connection — and the
                // schema with it — is therefore opened lazily by
                // LocalBackend.EnsureOpenAsync(steamId), which the first save
                // operation (ListSavesAsync / CreateNewSaveAsync) invokes once the
                // user is identified. There is no boot-time SteamID to key with, so
                // there is nothing to eager-init at container build.
            });
        }

        private void RegisterBackendPorts(IContainerBuilder builder)
        {
            // LocalBackend infrastructure — SQLite connection, save CRUD, Steam ID provider,
            // and the per-frame Steamworks callback pump. All gated so Mobile builds never
            // see these types (FS1_INCLUDE_LOCALBACKEND is OFF on Android/iOS).
#if FS1_INCLUDE_LOCALBACKEND
            // LocalBackend: owns the SQLiteAsyncConnection and the active save context triple.
            // Registered both as itself (so LocalSaveBackend / LocalAuthBackend can inject the
            // concrete type for internal API access) and as IReadOnlyActiveSaveContext (for
            // HomesteadSceneEntryGuard and other read-only consumers — CLIENT_RULE §6).
            builder.Register<FS1.Backend.Local.LocalBackend>(Lifetime.Singleton)
                .As<IReadOnlyActiveSaveContext>()
                .AsSelf();

            // SteamIdProvider: single impl with real/mock branch; resolves the Steam user ID
            // or falls back to a SHA-256 device-ID mock when Steam is unavailable.
            builder.Register<SteamIdProvider>(Lifetime.Singleton)
                .As<ISteamIdProvider>()
                .AsSelf();

            // LocalSaveBackend: ISaveBackend impl backed by SQLite. Also registered AsSelf
            // so LocalAuthBackend can inject it directly to resolve the character nickname
            // from users at auth time (single-source-of-truth — no cached duplicate).
            builder.Register<LocalSaveBackend>(Lifetime.Singleton)
                .As<ISaveBackend>()
                .AsSelf();

            // Localbackend status-load pipeline: per-domain loaders (ILocalStatusLoader) +
            // their data-access databases. LocalPostLoginGameStateLoader injects the
            // loader collection and runs them in Order — no god-class accumulates the
            // five domains' logic. Add a domain = add a loader (+ its database) here.
            // LocalItemModel is a SHARED singleton (not `new`d inside LocalItemBackend): the
            // Item loader populates it AND LocalFacilityBackend.Buy validates/spends materials
            // against THIS same instance (the cross-domain spend — items have no IItemBackend,
            // so item-quantity changes live inside the Facility/Mail mutation backends). One
            // instance is the cheat-defense invariant — Buy must spend the very amounts the
            // loader filled, never a second copy. It has no dependencies (a plain Secure*
            // model), so AsSelf with no interface is sufficient.
            builder.Register<LocalItemModel>(Lifetime.Singleton).AsSelf();
            // LocalUserModel is a SHARED singleton (like LocalItemModel): the go s.Store().User
            // mirror holding the Secure* homestead_expansion_count. LocalAuthBackend seeds it at
            // login, LocalUserBackend write-through-advances it on expand, and LocalTrackWorld READS
            // it for the ExpandTile quest completion value — all the SAME instance (the cheat-defense
            // invariant: the completion check reads the very count the expand advanced). Plain
            // Secure* model, no dependencies — AsSelf only.
            builder.Register<LocalUserModel>(Lifetime.Singleton).AsSelf();
            // LocalItemWorld is the localbackend witem mirror — the shared item-economy math/model-op
            // layer the mutation backends (Mail, etc.) call for validation (ValidateOptionalDiff),
            // grant-apply (ApplyGrantedRows) and grant-diff (BuildGrantedItemDiff). It wraps the
            // SHARED LocalItemModel + ICmsProvider (both registered singletons), so one instance
            // operates on the very state the loader fills and every backend spends/grants against.
            builder.Register<LocalItemWorld>(Lifetime.Singleton).AsSelf();
            builder.Register<LocalItemDatabase>(Lifetime.Singleton).As<ILocalItemDatabase>();
            builder.Register<LocalItemBackend>(Lifetime.Singleton).As<ILocalStatusLoader>();
            // LocalCrewModel is a SHARED singleton (like LocalItemModel): the Crew loader
            // fills it AND the facility/fleet assignCrew authorities validate + mutate crew
            // assignment (crews.assigned_id) against THIS same instance — the cross-domain
            // mutation precedent of LocalItemModel/Buy. One instance is the cheat-defense
            // invariant; RunBootDiSmoke asserts the reference equality.
            builder.Register<LocalCrewModel>(Lifetime.Singleton).AsSelf();
            builder.Register<LocalCrewDatabase>(Lifetime.Singleton).As<ILocalCrewDatabase>();
            builder.Register<LocalCrewBackend>(Lifetime.Singleton).As<ILocalStatusLoader>();
            // LocalPortModel is a SHARED singleton (like LocalItemModel / LocalCrewModel): the
            // Port loader fills it AND the crew/hire authority validates the inn snapshot +
            // grants against the SHARED Secure* LocalItemModel / LocalCrewModel. The single
            // LocalPortBackend (loader + IPortBackend mutation authority) is registered ONCE in
            // the IPortBackend triad below, NOT here.
            builder.Register<LocalPortModel>(Lifetime.Singleton).AsSelf();
            builder.Register<LocalPortDatabase>(Lifetime.Singleton).As<ILocalPortDatabase>();
            // LocalFleetModel is a SHARED singleton (like LocalItemModel / LocalFacilityModel):
            // the Fleet loader/mutations populate it AND it now OWNS the ship entries (ships
            // ride the fleet domain — no standalone ship model/loader; ships ride the fleet
            // status surface FleetStatus.Ships). LocalFleetBackend is its sole loader/mutator,
            // and LocalAssignmentRebuilder READS its ship rosters (clears + refills ShipEntries
            // via the go RebuildDerivedAssignments mirror). The single-instance cheat-defense
            // invariant: the rebuilder must fill the very ship rosters the backend's
            // fleet/assignCrew validates against and ToShipStatusDtos publishes — two instances
            // would publish empty rosters and reject every assignCrew. The ships table query +
            // seed live on LocalFleetDatabase (GetActiveSaveShipRowsAsync / SeedDefaultShips).
            // Plain Secure* model, no dependencies — AsSelf only.
            builder.Register<LocalFleetModel>(Lifetime.Singleton).AsSelf();
            // The single sanctioned derived-assignment helper (the go
            // RebuildDerivedAssignments mirror): force-loads the crew model and refills the
            // facility/ship derived views; injected by the facility/fleet backends.
            builder.Register<LocalAssignmentRebuilder>(Lifetime.Singleton).AsSelf();
            // LocalFleetWorld is the localbackend wfleet mirror — the THIN fleet-domain logic
            // (FirstFleet resolution, dock gates, RoughPortDistance, DeriveShipRosters) the go
            // server's world/wfleet owns. It wraps the SHARED LocalFleetModel + ICmsProvider +
            // the LocalAssignmentRebuilder (all registered singletons), so the dock gate it
            // exposes validates the very Secure* fleet state the loader fills. Both
            // LocalFleetBackend AND LocalFacilityBackend inject it so the homestead dock gate
            // has exactly one implementation both call. AsSelf with no interface (a plain
            // math/model-op layer like LocalItemWorld).
            builder.Register<LocalFleetWorld>(Lifetime.Singleton).AsSelf();
            // LocalFacilityWorld is the localbackend wfacility mirror — the THIN facility-domain logic
            // (InitialOpt + the derived crew-assignment view) the go server's world/wfacility owns.
            // InitialOpt delegates to the shared LocalFacilityDatabase.InitialOptFor static (one
            // source of the {"level":1}-for-Storage rule, also used by the L1 grant router + the
            // New-Game seed); DeriveAssignedCrew delegates to the LocalAssignmentRebuilder (the
            // single derive authority, the same pass LocalFleetWorld.DeriveShipRosters targets).
            // LocalFacilityBackend injects it for the Buy initial-opt. AsSelf with no interface (a
            // plain delegate layer like LocalItemWorld / LocalFleetWorld).
            builder.Register<LocalFacilityWorld>(Lifetime.Singleton).AsSelf();
            builder.Register<LocalFleetDatabase>(Lifetime.Singleton).As<ILocalFleetDatabase>();
            // LocalShipyardModel is a SHARED singleton (like LocalItemModel / LocalFleetModel): the
            // Shipyard loader/mutations populate it AND LocalFleetBackend READS it to compose
            // FleetStatus.Shipyard (the F2 single-publisher model — there is no shipyard status event
            // on the go wire, so LocalFleetBackend is the sole publisher and must read the very
            // instance the Shipyard loader fills). Plain Secure* model, no dependencies — AsSelf only.
            // The single LocalShipyardBackend (loader Order 3 + IShipyardBackend mutation authority)
            // is registered ONCE in the IShipyardBackend triad below, NOT here.
            builder.Register<LocalShipyardModel>(Lifetime.Singleton).AsSelf();
            builder.Register<LocalShipyardDatabase>(Lifetime.Singleton).As<ILocalShipyardDatabase>();
            // Auction (거래소) infra — the board model (Secure*), the wauction world mirror, and
            // the two-table DB layer. The LocalAuctionBackend itself (mutation-only authority; NOT
            // a status loader — the board lazy-loads via StatusAsync, mirroring go auction/status)
            // is registered ONCE in the IAuctionBackend triad below.
            builder.Register<LocalAuctionModel>(Lifetime.Singleton).AsSelf();
            builder.Register<FS1.Backend.Local.World.LocalAuctionWorld>(Lifetime.Singleton).AsSelf();
            builder.Register<LocalAuctionDatabase>(Lifetime.Singleton).As<ILocalAuctionDatabase>();
            // Cargo move (item/loadCargo·unloadCargo·unloadAllCargo) owns its own composite
            // tx (itemstore stack +/- ABSOLUTE average_cost write + fleets.cargo UPDATE), so
            // it has a dedicated DB class registered here in the Local infra block (mirroring
            // ILocalFleetDatabase / ILocalItemDatabase). LocalCargoBackend (the localbackend
            // authority) is NOT a status loader — its sole registration lives in the
            // ICargoBackend triad below.
            builder.Register<LocalCargoDatabase>(Lifetime.Singleton).As<ILocalCargoDatabase>();
            // Trade (trade/buy·sell) owns its own composite tx (gold stack +/- amount + fleets.cargo
            // UPDATE), so it has a dedicated DB class here in the Local infra block (mirroring
            // ILocalCargoDatabase). The economy seam (buy/sell-price/percent/buyableCount) is the
            // byte-identical mirror of go genv.TradeWorldStore's per-(port, goods) math, reading the
            // in-memory Secure* 시세 model. LocalTradeBackend (the localbackend authority) is NOT a
            // status loader — its sole registration lives in the ITradeBackend triad below.
            builder.Register<LocalTradeDatabase>(Lifetime.Singleton).As<ILocalTradeDatabase>();
            builder.Register<LocalBackendTradeEconomy>(Lifetime.Singleton).As<ILocalBackendTradeEconomy>();

            // Town (town/invest) owns its own gold-debit tx (the single-table items write —
            // LocalTownDatabase, the mirror of go route/town/invest.go's wdb.SaveInventory). The
            // commerce/accum gain is applied through the economy seam (LocalBackendTradeEconomy.Invest)
            // post-commit, persisted by the town commerce/accum DBs below. LocalTownBackend (the
            // localbackend authority) is NOT a status loader — its sole registration lives in the
            // ITownBackend triad below.
            builder.Register<LocalTownDatabase>(Lifetime.Singleton).As<ILocalTownDatabase>();

            // Trade 시세 (market-price percent) authority — the in-memory Secure* model + its SQLite
            // redis(key,value) persistence + the game-load loader. SERVER-PARITY (INTENTIONAL
            // DIVERGENCE): the go server reads 시세 from persistent Redis per request (no in-memory
            // model); the localbackend keeps a Secure* model loaded at game-load + write-through. The
            // model is a SHARED singleton (the economy seam reads it; the loader fills it). The loader
            // is an ILocalStatusLoader (Order 6, last) but publishes nothing — the 시세 percent feeds
            // the price math, not a Store. See STEAM_BUILD_MODE.md § Trade 시세.
            builder.Register<LocalTradePricePercentModel>(Lifetime.Singleton).AsSelf();
            builder.Register<LocalTradePricePercentDatabase>(Lifetime.Singleton).As<ILocalTradePricePercentDatabase>();
            builder.Register<LocalTradePricePercentLoader>(Lifetime.Singleton).As<ILocalStatusLoader>();

            // Trade 총독 tax (per-port tariff, 천분율) authority — the in-memory Secure* model + its
            // SQLite redis(key,value) persistence + the game-load loader. SAME SERVER-PARITY
            // (INTENTIONAL DIVERGENCE) as the 시세 percent above (go reads persistent Redis per request,
            // no in-memory model; the localbackend keeps a Secure* model loaded at game-load +
            // write-through), and it reuses the SAME generic redis table (no new migration). The model
            // is a SHARED singleton the economy seam reads (GetBuyPrice adds it, GetSellPrice subtracts
            // a customs fraction). The loader is an ILocalStatusLoader (Order 7) but publishes nothing —
            // the tax feeds the price math, not a Store. See STEAM_BUILD_MODE.md § Trade 시세.
            builder.Register<LocalTradeTaxModel>(Lifetime.Singleton).AsSelf();
            builder.Register<LocalTradeTaxDatabase>(Lifetime.Singleton).As<ILocalTradeTaxDatabase>();
            builder.Register<LocalTradeTaxLoader>(Lifetime.Singleton).As<ILocalStatusLoader>();

            // Trade 총독 tax WRITER (SetTaxPermille + [0, MaxTaxPermille] clamp) — the byte-mirror of go
            // genv.SetTaxPermille. No in-game caller yet (no 총독 route in scope, same as go); registered
            // pre-wired so a future setter cannot store an overflow/negative tax. Mutates the shared
            // Secure* tax model + write-through to the redis table.
            builder.Register<LocalTradeTaxWriter>(Lifetime.Singleton).AsSelf();

            // Trade per-port commerce (상업 레벨 + exp) authority — the phase-2 input feeding the 시세
            // mean reversion (TradePricePercentMeanReversion.ComputeStability), the localbackend mirror of go's
            // genv.GetCommerce read seam. SAME SERVER-PARITY (INTENTIONAL DIVERGENCE) as 시세/tax (go
            // reads persistent Redis per request, no in-memory model; the localbackend keeps a Secure*
            // model loaded at game-load), reusing the SAME generic redis table (no new migration). No
            // in-game writer yet (exp-gain/decay is phase 6), so every port reads the default level=1.
            // The model is a SHARED singleton the catch-up reads; the loader (Order 8, after 시세 6 +
            // tax 7, before catch-up 9) fills it and publishes nothing.
            builder.Register<LocalTownCommerceModel>(Lifetime.Singleton).AsSelf();
            builder.Register<LocalTownCommerceDatabase>(Lifetime.Singleton).As<ILocalTownCommerceDatabase>();
            builder.Register<LocalTownCommerceLoader>(Lifetime.Singleton).As<ILocalStatusLoader>();

            // Trade per-(port, user) personal-investment accumulator (상업 투자 누적치, phase 6) authority —
            // the running invest-point total the INVEST action (LocalBackendTradeEconomy.Invest) reads +
            // clamps + writes, the localbackend mirror of go's genv per-(server,user) investAccum Redis
            // hash. SAME SERVER-PARITY (INTENTIONAL DIVERGENCE) as 시세/tax/commerce (go reads/writes
            // persistent Redis per request, no in-memory model; the localbackend keeps a Secure* model
            // loaded at game-load + write-through on each invest), reusing the SAME generic redis table
            // (no new migration). The model is a SHARED singleton the economy's Invest seam reads/mutates;
            // the loader (Order 11, after 시세 6 / tax 7 / commerce 8 / catch-up 9 / bought 10) fills it and
            // publishes nothing (the invest packet API is deferred, so there is no client-facing accum
            // surface yet — the seam ships caller-less, like the go seam).
            builder.Register<LocalTownInvestAccumModel>(Lifetime.Singleton).AsSelf();
            builder.Register<LocalTownInvestAccumDatabase>(Lifetime.Singleton).As<ILocalTownInvestAccumDatabase>();
            builder.Register<LocalTownInvestAccumLoader>(Lifetime.Singleton).As<ILocalStatusLoader>();

            // Trade per-(port, goods) 교역 이벤트(phase 5) authority — the 폭등/폭락/품귀/과잉 market event that
            // OVERRIDES the 시세 band (the mean-reversion catch-up forces an evented goods into the event
            // band) + biases the impact (품귀/과잉 비시장 매도). The localbackend mirror of go's genv.TradeWorldStore
            // event seam (genv/trade_event.go). SAME SERVER-PARITY (INTENTIONAL DIVERGENCE) as 시세/tax/
            // commerce (go reads/writes persistent Redis per request, no in-memory model; the localbackend
            // keeps a Secure* model loaded at game-load + write-through on the event pass), reusing the SAME
            // generic redis table (no new migration). The model is a SHARED singleton the economy seam +
            // the catch-up read/mutate; the loader (Order 8, beside commerce, BEFORE the catch-up 9 — the
            // catch-up's event pass mutates+persists it) fills it and publishes nothing.
            builder.Register<LocalTradeEventModel>(Lifetime.Singleton).AsSelf();
            builder.Register<LocalTradeEventDatabase>(Lifetime.Singleton).As<ILocalTradeEventDatabase>();
            builder.Register<LocalTradeEventLoader>(Lifetime.Singleton).As<ILocalStatusLoader>();

            // Trade per-(port, user) buyableCount (구매 가능 수량 / 재입고) authority — the phase-3 buy-gate
            // input (STOCK − bought this restock window) the economy seam reads and LocalTradeBackend
            // WRITES after each buy commit. SAME SERVER-PARITY (INTENTIONAL DIVERGENCE) as 시세/tax/commerce
            // (go reads/writes persistent Redis per request, no in-memory model; the localbackend keeps a
            // Secure* model loaded at game-load + write-through on each buy), reusing the SAME generic
            // redis table (no new migration). The model is a SHARED singleton the economy reads; the
            // loader (Order 10, after 시세 6 / tax 7 / commerce 8 / catch-up 9) fills it and publishes
            // nothing.
            builder.Register<LocalTradeBoughtModel>(Lifetime.Singleton).AsSelf();
            builder.Register<LocalTradeBoughtDatabase>(Lifetime.Singleton).As<ILocalTradeBoughtDatabase>();
            builder.Register<LocalTradeBoughtLoader>(Lifetime.Singleton).As<ILocalStatusLoader>();

            // Trade 시세 wall-clock CATCH-UP — advances the mean reversion over the real time elapsed
            // since the last advance. SERVER-PARITY (INTENTIONAL DIVERGENCE): go advances via a realmd
            // hourly cron; the localbackend has no cron, so it catches up on wall-clock elapsed at login
            // (the Order-9 catch-up loader, LAST so 시세+commerce are loaded first) AND lazily before
            // each trade/port_status/buy/sell (injected into LocalTradeBackend). The mean-reversion RNG is the
            // production MeanReversionRng seeded from wall-clock (the produced 시세 VALUES differ from go by
            // design — only the mean-reversion SHAPE is parity-tested). See STEAM_BUILD_MODE.md § Trade 시세.
            builder.Register<FS1.Backend.IMeanReversionRng>(
                _ => new FS1.Backend.MeanReversionRng(
                    unchecked((int)System.DateTimeOffset.UtcNow.ToUnixTimeSeconds())),
                Lifetime.Singleton);
            builder.Register<LocalTradePricePercentCatchup>(Lifetime.Singleton).AsSelf();
            builder.Register<LocalTradePricePercentCatchupLoader>(Lifetime.Singleton).As<ILocalStatusLoader>();

            // NOTE: LocalFleetBackend is NOT registered here in the loader block. Like
            // LocalFacilityBackend, it is ALSO the IFleetBackend mutation authority
            // (Target/Arrive validate the in-memory model the loader populates), so it MUST
            // be a SINGLE shared instance serving both roles. Its sole registration lives in
            // the IFleetBackend triad below (As<ILocalStatusLoader>().AsSelf()) — two
            // registrations would create two instances and the mutations would validate a
            // model the loader never filled (every mutation spuriously rejects InvalidState).
            builder.Register<LocalMailDatabase>(Lifetime.Singleton).As<ILocalMailDatabase>();
            // LocalMailModel is a SHARED singleton (like LocalItemModel / LocalCrewModel): the
            // Mail loader/mutations populate it AND LocalMailWorld reads/flips THIS same instance
            // (ApplyRead/ApplyReceive/ApplyDelete) — so the route and the world mutate one model.
            // DI-registered (not a per-backend `new`) so LocalMailBackend and LocalMailWorld share
            // exactly one instance; model still loaded per-save via LoadFrom + LoadedForSaveId.
            // Plain Secure* model, no dependencies — AsSelf only.
            builder.Register<LocalMailModel>(Lifetime.Singleton).AsSelf();
            // LocalMailWorld is the localbackend wmail mirror — the mail-DOMAIN logic
            // (ResolveAttachment/HasAttachment, the attachment fold, ComputeExpiry, NowSec/
            // MailboxCap, and the ApplyRead/ApplyReceive/ApplyDelete model state-flips) the go
            // server's world/wmail owns. It wraps the SHARED LocalMailModel + ICmsProvider (both
            // registered singletons), so the state-flips it exposes mutate the very Secure* mail
            // state the loader fills and Read/Receive/Delete validate against. LocalMailBackend
            // injects it and routes those mail-domain ops to it. AsSelf with no interface (a plain
            // domain-logic layer like LocalItemWorld/LocalTrackWorld).
            builder.Register<LocalMailWorld>(Lifetime.Singleton).AsSelf();
            // NOTE: LocalMailBackend is NOT registered here in the loader block. Like
            // LocalFacilityBackend / LocalFleetBackend, it is ALSO the IMailBackend mutation
            // authority (Read/Receive/ReceiveAll/Delete validate the in-memory model the
            // loader populates), so it MUST be a SINGLE shared instance serving both roles.
            // Its sole registration lives in the IMailBackend triad below
            // (As<ILocalStatusLoader>().AsSelf()) — two registrations would create two
            // instances and the mutations would validate a model the loader never filled
            // (every mutation spuriously rejects InvalidState).
            // LocalFacilityModel is a SHARED singleton (like LocalItemModel / LocalTrackModel):
            // the Facility loader/mutations populate it AND the localbackend storage-capacity gate
            // (LocalStorageGuard, used by the Mail/Cheat/Track Goods-grant backends) reads its
            // PlacedStorageCapacity — so the placed-storage level the gate validates against is
            // the very state LocalFacilityBackend maintains. The single-instance cheat-defense
            // invariant is unchanged: LocalFacilityBackend is the only loader/mutator; the grant
            // backends only READ capacity. Plain Secure* model, no dependencies — AsSelf only.
            builder.Register<LocalFacilityModel>(Lifetime.Singleton).AsSelf();
            builder.Register<LocalFacilityDatabase>(Lifetime.Singleton).As<ILocalFacilityDatabase>();

            // Track 도메인 데이터 레이어. LocalTrackModel 은 LocalItemModel 처럼 SHARED
            // 싱글턴 — 로더가 채우고 Mail/Cheat/Facility 의 적립과 보상 검증이 같은
            // 인스턴스를 읽는다. LocalTrackBackend 자체는 ITrackBackend mutation 포트라
            // 아래 triad 블록에서 단일 등록된다 (여기 로더 블록에 또 등록하면 두 인스턴스
            // 함정 — Facility/Mail/Fleet 의 NOTE 와 동일).
            builder.Register<LocalTrackModel>(Lifetime.Singleton).AsSelf();
            builder.Register<LocalTrackDatabase>(Lifetime.Singleton).As<ILocalTrackDatabase>();
            // LocalTrackWorld is the localbackend wtrack mirror — the quest/track DOMAIN logic
            // (IsMainQuestCompleted + GetNonAccumulatingValue, play-track judgment, GetItem
            // AccumulateToDiff/ApplyTrackDiff, the reward advance, the status RefreshMainQuest)
            // the go server's world/wtrack owns. It wraps the SHARED Secure* models (the same
            // LocalTrackModel/LocalItemModel/LocalFacilityModel/LocalFleetModel/LocalCrewModel
            // the loaders fill) + ILocalTrackDatabase + LocalBackend (for the R10 next-quest
            // upsert persistence, go-faithful to wtrack.RefreshMainQuest's DB write), so the
            // completion/refresh logic validates the very state the loaders maintain.
            // LocalTrackBackend injects it and now ROUTES completion/refresh/advance/accumulation
            // to it (the old self-contained CheckCompletion is split into the go pair). AsSelf
            // with no interface (a plain domain-logic layer like LocalItemWorld/LocalFleetWorld).
            builder.Register<LocalTrackWorld>(Lifetime.Singleton).AsSelf();

            // LocalStoreCompletion: the localbackend mirror of go's store.IsComplete latch
            // (rtutil.RevalidateStoreComplete / ValidateStoreComplete). LocalPostLoginGameStateLoader
            // latches it after the sweep loop; the model-less mutation backends (LocalPrologueBackend)
            // gate on it (a model-owning backend gates on its own model's freshness instead). Plain
            // latch state, no interface → AsSelf (like the World classes). See LocalStoreCompletion.
            builder.Register<LocalStoreCompletion>(Lifetime.Singleton).AsSelf();

            // Guild (길드) domain data layer. LocalGuildModel is a SHARED Secure* singleton loaded
            // LAZILY on the first guild call (the auction-board pattern — guild is NOT part of the
            // login sweep, so it is NOT an ILocalStatusLoader). LocalGuildWorld is the wguild mirror
            // (CalcLevel + caps + name/role/permission). LocalGuildDatabase owns the guild SQL and
            // injects ILocalItemDatabase for the create gold spend + storage deposit/withdraw item
            // moves. The single LocalGuildBackend (loader-less mutation + read authority) is
            // registered ONCE in the IGuildBackend triad below (.AsSelf()), NOT here — it validates
            // against THIS same LocalGuildModel instance the reads populate.
            builder.Register<LocalGuildModel>(Lifetime.Singleton).AsSelf();
            builder.Register<FS1.Backend.Local.World.LocalGuildWorld>(Lifetime.Singleton).AsSelf();
            builder.Register<LocalGuildDatabase>(Lifetime.Singleton).As<ILocalGuildDatabase>();

            // Friend (친구) domain data layer — guestbook (방명록) only. LocalFriendDatabase owns the
            // guestbooks SQL (MAX(entry_id)+1 mint, INSERT + ring-trim, newest-first SELECT). There is
            // NO friend model/world: the friend graph is empty in single-player and guestbook needs no
            // Secure* authority (display text, not a cheat-relevant invariant). LocalFriendBackend (the
            // stateful guestbook authority + graph no-ops) is registered ONCE in the IFriendBackend
            // triad below (.AsSelf()); it injects THIS database.
            builder.Register<LocalFriendDatabase>(Lifetime.Singleton).As<ILocalFriendDatabase>();

            // LocalSaveDatabase: the Save domain's DB half — owns all save SQL + the New-Game
            // seed COMPOSITE transaction. It injects the 5 domain DBs above so its composite can
            // run each one's conn-taking SeedDefaults primitive on a single shared tx conn
            // (the whole New-Game starter state commits atomically). Registered after the 5
            // domain DBs and before LocalSaveBackend (which injects ILocalSaveDatabase).
            builder.Register<LocalSaveDatabase>(Lifetime.Singleton)
                .As<ILocalSaveDatabase>()
                .AsSelf();
            // NOTE: LocalFacilityBackend is NOT registered here in the loader block. It is
            // also the IFacilityBackend mutation authority (Move validates the in-memory
            // model the loader populates), so it MUST be a SINGLE shared instance serving
            // both roles. Its sole registration lives in the IFacilityBackend triad below
            // (As<ILocalStatusLoader>().AsSelf()) — two registrations would create two
            // instances and Move would validate a model the loader never filled.

            // SteamCallbacksDriver: MonoBehaviour registered on a new GameObject so its
            // per-frame Update() pumps SteamAPI.RunCallbacks() on the main thread.
            // DontDestroyOnLoad keeps it alive across scene transitions.
            // Excluded from Android/iOS where Steamworks is not present.
#if !UNITY_ANDROID && !UNITY_IOS
            builder.RegisterComponentOnNewGameObject<SteamCallbacksDriver>(Lifetime.Singleton)
                .DontDestroyOnLoad();
#endif

            // PlaytimeTracker: persistent MonoBehaviour that accumulates ACTIVE gameplay time
            // for the loaded localbackend save and periodically persists it to
            // users.playtime_seconds, so the Steam Load/Save popup shows real playtime
            // instead of always 0m. A new GameObject + DontDestroyOnLoad so its Update /
            // OnApplication* hooks run across scene transitions. Deps arrive via its
            // [Inject] Construct method. It self-gates on BuildMode.Steam, so the always-on
            // instance is inert (no DB touches) in Dev/Release.
            builder.RegisterComponentOnNewGameObject<FS1.Backend.Local.PlaytimeTracker>(Lifetime.Singleton)
                .DontDestroyOnLoad();
            // Eagerly instantiate it at container build (the ToastMsg pattern): a plain
            // RegisterComponentOnNewGameObject singleton is created LAZILY on first resolve,
            // and nothing injects PlaytimeTracker, so without this it would never be created
            // and never tick. The build callback forces creation + [Inject] at boot.
            builder.RegisterBuildCallback(resolver =>
                resolver.Resolve<FS1.Backend.Local.PlaytimeTracker>());

            // NOTE: NoOpAuthCredentialStore is registered in the IAuthCredentialStore
            // block above (#else of the dev gate) — it covers Steam release AND mobile
            // release, so no FS1_STEAM_RELEASE-only registration is needed here.
#endif

            // Auth backend selection is build-gated (decided architecture):
            //   - Steam release  : fixed to LocalAuthBackend, runtime switching stripped.
            //   - Dev build      : both backends compiled; AuthBackendResolverForDev picks by BuildMode at login.
            //   - Network/mobile : LocalBackend excluded; fixed to RemoteAuthBackend.
            // Consumers depend only on IAuthBackend and never see this branching.
#if FS1_STEAM_RELEASE
            builder.Register<LocalAuthBackend>(Lifetime.Singleton).As<IAuthBackend>().AsSelf();
#elif FS1_INCLUDE_LOCALBACKEND
            builder.Register<RemoteAuthBackend>(Lifetime.Singleton).AsSelf();
            builder.Register<LocalAuthBackend>(Lifetime.Singleton).AsSelf();
            builder.Register<AuthBackendResolverForDev>(Lifetime.Singleton).As<IAuthBackend>().AsSelf();
#else
            builder.Register<RemoteAuthBackend>(Lifetime.Singleton).As<IAuthBackend>().AsSelf();
#endif

            // Domain backend ports (ports-always): gameplay injects IXBackend, never
            // ILobbyClient directly. Mail/Fleet are bound DIRECTLY to the Remote adapter —
            // they have NO #if triad / resolver yet, so in BuildMode.Steam those mutations
            // still route to lobbyd (and fail — no go server). Each gains its
            // LocalXBackend + resolver triad as that domain moves to localbackend.
            //
            // IFacilityBackend is decorated by the global server-request input blocker
            // (InputBlockingFacilityBackend; .omc/plans/server-request-input-blocker.md). The
            // decorator binds the PUBLIC IFacilityBackend and wraps the underlying backend
            // concrete — resolved .AsSelf() and passed in by a factory, so NO backend concrete
            // (and no Local* file) needs a marker interface or any change. The underlying backend
            // (Remote / Local / resolver) is registered .AsSelf() ONLY (no longer As<IFacilityBackend>),
            // so the decorator is the sole IFacilityBackend the graph resolves; the concrete stays
            // resolvable for the factory and for the internal cross-domain calls that must bypass
            // the block. LocalFacilityBackend's .As<ILocalStatusLoader>().AsSelf() is UNCHANGED, so
            // it stays the single loader + mutation-authority instance (RunBootDiSmoke 1b
            // reference-equality still holds — the decorator wraps the port via the factory, it
            // does not touch the loader/AsSelf concrete).
            //   - Steam release  : LocalFacilityBackend is the inner (loader + authority).
            //   - Dev build      : FacilityBackendResolverForDev is the inner (dispatches by BuildMode).
            //   - Network/mobile : RemoteFacilityBackend is the inner.
#if FS1_STEAM_RELEASE
            builder.Register<LocalFacilityBackend>(Lifetime.Singleton)
                .As<ILocalStatusLoader>().AsSelf();
            builder.Register(r => new FS1.Backend.Blocking.InputBlockingFacilityBackend(
                    r.Resolve<LocalFacilityBackend>(), r.Resolve<IServerRequestBlockService>()),
                Lifetime.Singleton).As<IFacilityBackend>();
#elif FS1_INCLUDE_LOCALBACKEND
            builder.Register<RemoteFacilityBackend>(Lifetime.Singleton).AsSelf();
            builder.Register<LocalFacilityBackend>(Lifetime.Singleton)
                .As<ILocalStatusLoader>().AsSelf();          // SINGLE instance: loader + (injected into) resolver
            builder.Register<FacilityBackendResolverForDev>(Lifetime.Singleton).AsSelf();
            builder.Register(r => new FS1.Backend.Blocking.InputBlockingFacilityBackend(
                    r.Resolve<FacilityBackendResolverForDev>(), r.Resolve<IServerRequestBlockService>()),
                Lifetime.Singleton).As<IFacilityBackend>();
#else
            builder.Register<RemoteFacilityBackend>(Lifetime.Singleton).AsSelf();
            builder.Register(r => new FS1.Backend.Blocking.InputBlockingFacilityBackend(
                    r.Resolve<RemoteFacilityBackend>(), r.Resolve<IServerRequestBlockService>()),
                Lifetime.Singleton).As<IFacilityBackend>();
#endif
            // IMailBackend is the THIRD mutation port to move to localbackend (build-gated like
            // IFacilityBackend / IFleetBackend):
            //   - Steam release  : fixed to LocalMailBackend (it is BOTH the
            //                       ILocalStatusLoader and the IMailBackend — one instance,
            //                       two roles).
            //   - Dev build      : Remote + Local both compiled; MailBackendResolverForDev
            //                       dispatches by BuildMode at call time. LocalMailBackend is
            //                       registered As<ILocalStatusLoader>().AsSelf() ONCE here (NOT
            //                       in the loader block above) so the SAME single instance is
            //                       the loader AND is injected into the resolver as the mutation
            //                       authority — Receive validates the model the loader populated.
            //   - Network/mobile : LocalBackend excluded; fixed to RemoteMailBackend.
            // Decorated by the global input blocker via a factory wrapping the inner concrete
            // (.AsSelf) — the inner is no longer bound As<IMailBackend>; the decorator is the port.
            // LocalMailBackend's As<ILocalStatusLoader>().AsSelf() loader role is UNCHANGED.
#if FS1_STEAM_RELEASE
            builder.Register<LocalMailBackend>(Lifetime.Singleton)
                .As<ILocalStatusLoader>().AsSelf();
            builder.Register(r => new FS1.Backend.Blocking.InputBlockingMailBackend(
                    r.Resolve<LocalMailBackend>(), r.Resolve<IServerRequestBlockService>()),
                Lifetime.Singleton).As<IMailBackend>();
#elif FS1_INCLUDE_LOCALBACKEND
            builder.Register<RemoteMailBackend>(Lifetime.Singleton).AsSelf();
            builder.Register<LocalMailBackend>(Lifetime.Singleton)
                .As<ILocalStatusLoader>().AsSelf();          // SINGLE instance: loader + (injected into) resolver
            builder.Register<MailBackendResolverForDev>(Lifetime.Singleton).AsSelf();
            builder.Register(r => new FS1.Backend.Blocking.InputBlockingMailBackend(
                    r.Resolve<MailBackendResolverForDev>(), r.Resolve<IServerRequestBlockService>()),
                Lifetime.Singleton).As<IMailBackend>();
#else
            builder.Register<RemoteMailBackend>(Lifetime.Singleton).AsSelf();
            builder.Register(r => new FS1.Backend.Blocking.InputBlockingMailBackend(
                    r.Resolve<RemoteMailBackend>(), r.Resolve<IServerRequestBlockService>()),
                Lifetime.Singleton).As<IMailBackend>();
#endif

            // IFleetBackend is the SECOND mutation port to move to localbackend (build-gated like
            // IFacilityBackend above):
            //   - Steam release  : fixed to LocalFleetBackend (it is BOTH the
            //                       ILocalStatusLoader and the IFleetBackend — one instance,
            //                       two roles).
            //   - Dev build      : Remote + Local both compiled; FleetBackendResolverForDev
            //                       dispatches by BuildMode at call time. LocalFleetBackend
            //                       is registered As<ILocalStatusLoader>().AsSelf() ONCE here
            //                       (NOT in the loader block above) so the SAME single
            //                       instance is the loader AND is injected into the resolver
            //                       as the mutation authority — Target validates the model the
            //                       loader populated.
            //   - Network/mobile : LocalBackend excluded; fixed to RemoteFleetBackend.
            // Decorated by the global input blocker via a factory wrapping the inner concrete
            // (.AsSelf) — the inner is no longer bound As<IFleetBackend>; the decorator is the port.
            // LocalFleetBackend's As<ILocalStatusLoader>().AsSelf() loader role is UNCHANGED.
#if FS1_STEAM_RELEASE
            builder.Register<LocalFleetBackend>(Lifetime.Singleton)
                .As<ILocalStatusLoader>().AsSelf();
            builder.Register(r => new FS1.Backend.Blocking.InputBlockingFleetBackend(
                    r.Resolve<LocalFleetBackend>(), r.Resolve<IServerRequestBlockService>()),
                Lifetime.Singleton).As<IFleetBackend>();
#elif FS1_INCLUDE_LOCALBACKEND
            builder.Register<RemoteFleetBackend>(Lifetime.Singleton).AsSelf();
            builder.Register<LocalFleetBackend>(Lifetime.Singleton)
                .As<ILocalStatusLoader>().AsSelf();          // SINGLE instance: loader + (injected into) resolver
            builder.Register<FleetBackendResolverForDev>(Lifetime.Singleton).AsSelf();
            builder.Register(r => new FS1.Backend.Blocking.InputBlockingFleetBackend(
                    r.Resolve<FleetBackendResolverForDev>(), r.Resolve<IServerRequestBlockService>()),
                Lifetime.Singleton).As<IFleetBackend>();
#else
            builder.Register<RemoteFleetBackend>(Lifetime.Singleton).AsSelf();
            builder.Register(r => new FS1.Backend.Blocking.InputBlockingFleetBackend(
                    r.Resolve<RemoteFleetBackend>(), r.Resolve<IServerRequestBlockService>()),
                Lifetime.Singleton).As<IFleetBackend>();
#endif

            // IShipyardBackend (fleet/buildShip + fleet/getShip) — build-gated triad exactly like
            // IFleetBackend above:
            //   - Steam release  : fixed to LocalShipyardBackend (BOTH the ILocalStatusLoader at
            //                       Order 3 AND the IShipyardBackend mutation authority — one
            //                       instance, two roles; buildShip/getShip validate the model the
            //                       loader stamped).
            //   - Dev build      : Remote + Local both compiled; ShipyardBackendResolverForDev
            //                       dispatches by BuildMode at call time. LocalShipyardBackend is
            //                       registered As<ILocalStatusLoader>().AsSelf() ONCE here so the
            //                       SAME single instance is the loader AND the injected mutation
            //                       authority (RunBootDiSmoke asserts the reference equality).
            //   - Network/mobile : LocalBackend excluded; fixed to RemoteShipyardBackend.
            // Decorated by the global input blocker via a factory wrapping the inner concrete
            // (.AsSelf) — the decorator is the public IShipyardBackend port. Shipyard load rides
            // FleetStatus.Shipyard (F2), published by LocalFleetBackend — this backend's loader half
            // publishes nothing.
#if FS1_STEAM_RELEASE
            builder.Register<LocalShipyardBackend>(Lifetime.Singleton)
                .As<ILocalStatusLoader>().AsSelf();
            builder.Register(r => new FS1.Backend.Blocking.InputBlockingShipyardBackend(
                    r.Resolve<LocalShipyardBackend>(), r.Resolve<IServerRequestBlockService>()),
                Lifetime.Singleton).As<IShipyardBackend>();
#elif FS1_INCLUDE_LOCALBACKEND
            builder.Register<RemoteShipyardBackend>(Lifetime.Singleton).AsSelf();
            builder.Register<LocalShipyardBackend>(Lifetime.Singleton)
                .As<ILocalStatusLoader>().AsSelf();          // SINGLE instance: loader + (injected into) resolver
            builder.Register<FS1.Backend.Dev.ShipyardBackendResolverForDev>(Lifetime.Singleton).AsSelf();
            builder.Register(r => new FS1.Backend.Blocking.InputBlockingShipyardBackend(
                    r.Resolve<FS1.Backend.Dev.ShipyardBackendResolverForDev>(),
                    r.Resolve<IServerRequestBlockService>()),
                Lifetime.Singleton).As<IShipyardBackend>();
#else
            builder.Register<RemoteShipyardBackend>(Lifetime.Singleton).AsSelf();
            builder.Register(r => new FS1.Backend.Blocking.InputBlockingShipyardBackend(
                    r.Resolve<RemoteShipyardBackend>(), r.Resolve<IServerRequestBlockService>()),
                Lifetime.Singleton).As<IShipyardBackend>();
#endif

            // IAuctionBackend (auction/*) — build-gated triad like IShipyardBackend above, but
            // mutation-only (NO ILocalStatusLoader: the board is NOT part of the login sweep —
            // StatusAsync lazy-loads it on demand, the go auction/status mirror). Item delivery
            // is mail-borne on both runtimes; the localbackend ALLOWS self-purchase (sanctioned
            // divergence — see LocalAuctionBackend's header). Decorated by the global input
            // blocker via a factory wrapping the inner concrete (.AsSelf) — the decorator is the
            // public IAuctionBackend port (Status/QueryProducts are exempt reads).
#if FS1_STEAM_RELEASE
            builder.Register<LocalAuctionBackend>(Lifetime.Singleton).AsSelf();
            builder.Register(r => new FS1.Backend.Blocking.InputBlockingAuctionBackend(
                    r.Resolve<LocalAuctionBackend>(), r.Resolve<IServerRequestBlockService>()),
                Lifetime.Singleton).As<IAuctionBackend>();
#elif FS1_INCLUDE_LOCALBACKEND
            builder.Register<RemoteAuctionBackend>(Lifetime.Singleton).AsSelf();
            builder.Register<LocalAuctionBackend>(Lifetime.Singleton).AsSelf();
            builder.Register<FS1.Backend.Dev.AuctionBackendResolverForDev>(Lifetime.Singleton).AsSelf();
            builder.Register(r => new FS1.Backend.Blocking.InputBlockingAuctionBackend(
                    r.Resolve<FS1.Backend.Dev.AuctionBackendResolverForDev>(),
                    r.Resolve<IServerRequestBlockService>()),
                Lifetime.Singleton).As<IAuctionBackend>();
#else
            builder.Register<RemoteAuctionBackend>(Lifetime.Singleton).AsSelf();
            builder.Register(r => new FS1.Backend.Blocking.InputBlockingAuctionBackend(
                    r.Resolve<RemoteAuctionBackend>(), r.Resolve<IServerRequestBlockService>()),
                Lifetime.Singleton).As<IAuctionBackend>();
#endif

            // ITrackBackend — 메인 퀘스트 보상 포트 (Facility/Mail/Fleet 와 동일한
            // build-gated triad). LocalTrackBackend 는 로더(ILocalStatusLoader, Order 5)
            // 이자 GetItem 적립 진입점이자 ITrackBackend 권위 — 단일 인스턴스가 세 역할을
            // 전부 맡도록 여기서 ONCE 등록한다 (로더 블록에 중복 등록 금지; 적립/보상이
            // 로더가 채운 LocalTrackModel 을 읽는다는 불변식 — RunBootDiSmoke 가드).
            // Decorated by the global input blocker via a factory wrapping the inner concrete
            // (.AsSelf) — the inner is no longer bound As<ITrackBackend>; the decorator is the port.
            // LocalTrackBackend's As<ILocalStatusLoader>().AsSelf() is UNCHANGED, so the loader,
            // the GetItem accumulation entry point injected as the .AsSelf concrete into
            // Mail/Cheat/Facility, and RunBootDiSmoke 1c reference-equality all stay intact — that
            // cross-domain injection resolves the concrete directly, bypassing this decorator.
#if FS1_STEAM_RELEASE
            builder.Register<LocalTrackBackend>(Lifetime.Singleton)
                .As<ILocalStatusLoader>().AsSelf();
            builder.Register(r => new FS1.Backend.Blocking.InputBlockingTrackBackend(
                    r.Resolve<LocalTrackBackend>(), r.Resolve<IServerRequestBlockService>()),
                Lifetime.Singleton).As<ITrackBackend>();
#elif FS1_INCLUDE_LOCALBACKEND
            builder.Register<RemoteTrackBackend>(Lifetime.Singleton).AsSelf();
            builder.Register<LocalTrackBackend>(Lifetime.Singleton)
                .As<ILocalStatusLoader>().AsSelf();          // SINGLE instance: loader + (injected into) resolver
            builder.Register<TrackBackendResolverForDev>(Lifetime.Singleton).AsSelf();
            builder.Register(r => new FS1.Backend.Blocking.InputBlockingTrackBackend(
                    r.Resolve<TrackBackendResolverForDev>(), r.Resolve<IServerRequestBlockService>()),
                Lifetime.Singleton).As<ITrackBackend>();
#else
            builder.Register<RemoteTrackBackend>(Lifetime.Singleton).AsSelf();
            builder.Register(r => new FS1.Backend.Blocking.InputBlockingTrackBackend(
                    r.Resolve<RemoteTrackBackend>(), r.Resolve<IServerRequestBlockService>()),
                Lifetime.Singleton).As<ITrackBackend>();
#endif

            // IPrologueBackend — the prologue-cutscene completion port (build-gated triad
            // like the ports above, but it is NOT a status loader and holds no in-memory
            // model: the flag is a one-way users-row boolean read at auth time, so the
            // Local impl registers AsSelf only — no As<ILocalStatusLoader>()).
            //   - Steam release  : fixed to LocalPrologueBackend (localbackend users-row UPDATE,
            //                       same idempotent logic as the server handler).
            //   - Dev build      : Remote + Local both compiled; PrologueBackendResolverForDev
            //                       dispatches by BuildMode at call time.
            //   - Network/mobile : LocalBackend excluded; fixed to RemotePrologueBackend.
            // Decorated by the global input blocker via a factory wrapping the inner concrete
            // (.AsSelf) — the inner is no longer bound As<IPrologueBackend>; the decorator is the port.
#if FS1_STEAM_RELEASE
            builder.Register<LocalPrologueBackend>(Lifetime.Singleton).AsSelf();
            builder.Register(r => new FS1.Backend.Blocking.InputBlockingPrologueBackend(
                    r.Resolve<LocalPrologueBackend>(), r.Resolve<IServerRequestBlockService>()),
                Lifetime.Singleton).As<IPrologueBackend>();
#elif FS1_INCLUDE_LOCALBACKEND
            builder.Register<RemotePrologueBackend>(Lifetime.Singleton).AsSelf();
            builder.Register<LocalPrologueBackend>(Lifetime.Singleton).AsSelf();
            builder.Register<PrologueBackendResolverForDev>(Lifetime.Singleton).AsSelf();
            builder.Register(r => new FS1.Backend.Blocking.InputBlockingPrologueBackend(
                    r.Resolve<PrologueBackendResolverForDev>(), r.Resolve<IServerRequestBlockService>()),
                Lifetime.Singleton).As<IPrologueBackend>();
#else
            builder.Register<RemotePrologueBackend>(Lifetime.Singleton).AsSelf();
            builder.Register(r => new FS1.Backend.Blocking.InputBlockingPrologueBackend(
                    r.Resolve<RemotePrologueBackend>(), r.Resolve<IServerRequestBlockService>()),
                Lifetime.Singleton).As<IPrologueBackend>();
#endif

            // IUserBackend — the user-account onboarding port (first-time nickname
            // registration). Build-gated triad like the ports above, and like
            // IPrologueBackend it is NOT a status loader and holds no in-memory model:
            // the nickname is a plain text field on the users row (character_name),
            // written once and read back at the next auth, so the Local impl registers
            // AsSelf only — no As<ILocalStatusLoader>().
            //   - Steam release  : fixed to LocalUserBackend (localbackend users-row UPDATE,
            //                       same empty/already-have logic as the server handler).
            //   - Dev build      : Remote + Local both compiled; UserBackendResolverForDev
            //                       dispatches by BuildMode at call time.
            //   - Network/mobile : LocalBackend excluded; fixed to RemoteUserBackend.
            // Decorated by the global input blocker via a factory wrapping the inner concrete
            // (.AsSelf) — the inner is no longer bound As<IUserBackend>; the decorator is the port.
#if FS1_STEAM_RELEASE
            builder.Register<LocalUserBackend>(Lifetime.Singleton).AsSelf();
            builder.Register(r => new FS1.Backend.Blocking.InputBlockingUserBackend(
                    r.Resolve<LocalUserBackend>(), r.Resolve<IServerRequestBlockService>()),
                Lifetime.Singleton).As<IUserBackend>();
#elif FS1_INCLUDE_LOCALBACKEND
            builder.Register<RemoteUserBackend>(Lifetime.Singleton).AsSelf();
            builder.Register<LocalUserBackend>(Lifetime.Singleton).AsSelf();
            builder.Register<UserBackendResolverForDev>(Lifetime.Singleton).AsSelf();
            builder.Register(r => new FS1.Backend.Blocking.InputBlockingUserBackend(
                    r.Resolve<UserBackendResolverForDev>(), r.Resolve<IServerRequestBlockService>()),
                Lifetime.Singleton).As<IUserBackend>();
#else
            builder.Register<RemoteUserBackend>(Lifetime.Singleton).AsSelf();
            builder.Register(r => new FS1.Backend.Blocking.InputBlockingUserBackend(
                    r.Resolve<RemoteUserBackend>(), r.Resolve<IServerRequestBlockService>()),
                Lifetime.Singleton).As<IUserBackend>();
#endif

            // ICargoBackend (함대 화물 적재·하역) — build-gated triad like Facility/Mail/Fleet,
            // but LocalCargoBackend is a PURE mutation backend (NOT a status loader: cargo rides
            // FleetStatus via the fleets.cargo column, so there is no second ILocalStatusLoader
            // role and no reference-equality invariant to preserve). It validates/mutates the
            // SHARED LocalItemModel (itemstore) + LocalFleetModel (cargo) the Item/Fleet loaders
            // fill, so it is .AsSelf() only.
            //   - Steam release  : fixed to LocalCargoBackend.
            //   - Dev build      : Remote + Local both compiled; CargoBackendResolverForDev
            //                       dispatches by BuildMode at call time.
            //   - Network/mobile : LocalBackend excluded; fixed to RemoteCargoBackend.
            // Decorated by the global input blocker via a factory wrapping the inner concrete
            // (.AsSelf) — the inner is no longer bound As<ICargoBackend>; the decorator is the port.
#if FS1_STEAM_RELEASE
            builder.Register<LocalCargoBackend>(Lifetime.Singleton).AsSelf();
            builder.Register(r => new FS1.Backend.Blocking.InputBlockingCargoBackend(
                    r.Resolve<LocalCargoBackend>(), r.Resolve<IServerRequestBlockService>()),
                Lifetime.Singleton).As<ICargoBackend>();
#elif FS1_INCLUDE_LOCALBACKEND
            builder.Register<RemoteCargoBackend>(Lifetime.Singleton).AsSelf();
            builder.Register<LocalCargoBackend>(Lifetime.Singleton).AsSelf();
            builder.Register<CargoBackendResolverForDev>(Lifetime.Singleton).AsSelf();
            builder.Register(r => new FS1.Backend.Blocking.InputBlockingCargoBackend(
                    r.Resolve<CargoBackendResolverForDev>(), r.Resolve<IServerRequestBlockService>()),
                Lifetime.Singleton).As<ICargoBackend>();
#else
            builder.Register<RemoteCargoBackend>(Lifetime.Singleton).AsSelf();
            builder.Register(r => new FS1.Backend.Blocking.InputBlockingCargoBackend(
                    r.Resolve<RemoteCargoBackend>(), r.Resolve<IServerRequestBlockService>()),
                Lifetime.Singleton).As<ICargoBackend>();
#endif

            // ITradeBackend (교역소) — build-gated triad like Cargo: LocalTradeBackend is a PURE
            // mutation backend (NOT a status loader — trade owns no persisted state; the bought
            // goods ride FleetStatus via fleets.cargo, the gold rides ItemStatus). It validates/
            // mutates the SHARED LocalItemModel (gold) + LocalFleetModel (cargo), so it is .AsSelf()
            // only. The client never branches on Steam-vs-server — only the binding here varies.
            //   - Steam release  : fixed to LocalTradeBackend.
            //   - Dev build      : Remote + Local both compiled; TradeBackendResolverForDev
            //                       dispatches by BuildMode at call time.
            //   - Network/mobile : LocalBackend excluded; fixed to RemoteTradeBackend.
            // Decorated by the global input blocker via a factory wrapping the inner concrete
            // (.AsSelf) — the inner is no longer bound As<ITradeBackend>; the decorator is the port.
#if FS1_STEAM_RELEASE
            builder.Register<LocalTradeBackend>(Lifetime.Singleton).AsSelf();
            builder.Register(r => new FS1.Backend.Blocking.InputBlockingTradeBackend(
                    r.Resolve<LocalTradeBackend>(), r.Resolve<IServerRequestBlockService>()),
                Lifetime.Singleton).As<ITradeBackend>();
#elif FS1_INCLUDE_LOCALBACKEND
            builder.Register<RemoteTradeBackend>(Lifetime.Singleton).AsSelf();
            builder.Register<LocalTradeBackend>(Lifetime.Singleton).AsSelf();
            builder.Register<TradeBackendResolverForDev>(Lifetime.Singleton).AsSelf();
            builder.Register(r => new FS1.Backend.Blocking.InputBlockingTradeBackend(
                    r.Resolve<TradeBackendResolverForDev>(), r.Resolve<IServerRequestBlockService>()),
                Lifetime.Singleton).As<ITradeBackend>();
#else
            builder.Register<RemoteTradeBackend>(Lifetime.Singleton).AsSelf();
            builder.Register(r => new FS1.Backend.Blocking.InputBlockingTradeBackend(
                    r.Resolve<RemoteTradeBackend>(), r.Resolve<IServerRequestBlockService>()),
                Lifetime.Singleton).As<ITradeBackend>();
#endif

            // IGuildBackend (길드) — build-gated triad like Trade: LocalGuildBackend is the
            // localbackend authority (validates against the shared Secure* LocalGuildModel + item
            // model, persists, publishes). It is a PURE mutation+read backend, NOT a status loader
            // (guild loads lazily on first call — the auction-board pattern), so it is .AsSelf() only.
            // The client never branches on Steam-vs-server — only the binding here varies. Chat + push
            // are NOT part of this port (STEAM_BUILD_MODE excluded — no LocalGuildChatBackend).
            //   - Steam release  : fixed to LocalGuildBackend.
            //   - Dev build      : Remote + Local both compiled; GuildBackendResolverForDev dispatches
            //                       by BuildMode at call time.
            //   - Network/mobile : LocalBackend excluded; fixed to RemoteGuildBackend.
            // Decorated by the global input blocker via a factory wrapping the inner concrete (.AsSelf)
            // — the inner is no longer bound As<IGuildBackend>; the decorator is the port.
#if FS1_STEAM_RELEASE
            builder.Register<LocalGuildBackend>(Lifetime.Singleton).AsSelf();
            builder.Register(r => new FS1.Backend.Blocking.InputBlockingGuildBackend(
                    r.Resolve<LocalGuildBackend>(), r.Resolve<IServerRequestBlockService>()),
                Lifetime.Singleton).As<IGuildBackend>();
#elif FS1_INCLUDE_LOCALBACKEND
            builder.Register<RemoteGuildBackend>(Lifetime.Singleton).AsSelf();
            builder.Register<LocalGuildBackend>(Lifetime.Singleton).AsSelf();
            builder.Register<GuildBackendResolverForDev>(Lifetime.Singleton).AsSelf();
            builder.Register(r => new FS1.Backend.Blocking.InputBlockingGuildBackend(
                    r.Resolve<GuildBackendResolverForDev>(), r.Resolve<IServerRequestBlockService>()),
                Lifetime.Singleton).As<IGuildBackend>();
#else
            builder.Register<RemoteGuildBackend>(Lifetime.Singleton).AsSelf();
            builder.Register(r => new FS1.Backend.Blocking.InputBlockingGuildBackend(
                    r.Resolve<RemoteGuildBackend>(), r.Resolve<IServerRequestBlockService>()),
                Lifetime.Singleton).As<IGuildBackend>();
#endif

            // IFriendBackend (친구) — build-gated triad like Guild. The friend GRAPH is an ONLINE
            // feature, so the localbackend authority LocalFriendBackend returns EMPTY reads + no-op
            // mutations for it; GUESTBOOK (방명록) is STATEFUL — it persists to the guestbooks table via
            // LocalFriendDatabase (registered above) and publishes the L2C.Guestbook* events. It is ALSO
            // an ILocalStatusLoader (Order 8): at login it publishes a FriendList so FriendStore caches the
            // incoming-request count for the friend red-dot (US-012). So — exactly like Mail/Facility — it
            // is registered ONCE As<ILocalStatusLoader>().AsSelf(): the SAME single instance is the loader
            // AND is injected into the resolver as the mutation authority (two registrations would create
            // two instances). The client never branches on Steam-vs-server — only the binding here varies.
            //   - Steam release  : fixed to LocalFriendBackend (BOTH the ILocalStatusLoader and the
            //                       IFriendBackend — one instance, two roles).
            //   - Dev build      : Remote + Local both compiled; FriendBackendResolverForDev dispatches
            //                       by BuildMode at call time.
            //   - Network/mobile : LocalBackend excluded; fixed to RemoteFriendBackend (the online login
            //                       sweep fetches friend/list via RemotePostLoginGameStateLoader instead).
            // Decorated by the global input blocker via a factory wrapping the inner concrete (.AsSelf)
            // — the inner is no longer bound As<IFriendBackend>; the decorator is the port.
#if FS1_STEAM_RELEASE
            builder.Register<LocalFriendBackend>(Lifetime.Singleton)
                .As<ILocalStatusLoader>().AsSelf();
            builder.Register(r => new FS1.Backend.Blocking.InputBlockingFriendBackend(
                    r.Resolve<LocalFriendBackend>(), r.Resolve<IServerRequestBlockService>()),
                Lifetime.Singleton).As<IFriendBackend>();
#elif FS1_INCLUDE_LOCALBACKEND
            builder.Register<RemoteFriendBackend>(Lifetime.Singleton).AsSelf();
            builder.Register<LocalFriendBackend>(Lifetime.Singleton)
                .As<ILocalStatusLoader>().AsSelf();          // SINGLE instance: loader + (injected into) resolver
            builder.Register<FriendBackendResolverForDev>(Lifetime.Singleton).AsSelf();
            builder.Register(r => new FS1.Backend.Blocking.InputBlockingFriendBackend(
                    r.Resolve<FriendBackendResolverForDev>(), r.Resolve<IServerRequestBlockService>()),
                Lifetime.Singleton).As<IFriendBackend>();
#else
            builder.Register<RemoteFriendBackend>(Lifetime.Singleton).AsSelf();
            builder.Register(r => new FS1.Backend.Blocking.InputBlockingFriendBackend(
                    r.Resolve<RemoteFriendBackend>(), r.Resolve<IServerRequestBlockService>()),
                Lifetime.Singleton).As<IFriendBackend>();
#endif

            // ITownBackend (상업 발전/투자) — build-gated triad like Trade: LocalTownBackend is a PURE
            // mutation backend (NOT a status loader — town owns no NEW persisted state; the commerce/
            // accum models are loaded by the town loaders, the gold rides ItemStatus). It validates/
            // mutates the SHARED LocalItemModel (gold) + the commerce/accum models via the economy
            // seam, so it is .AsSelf() only. The client never branches on Steam-vs-server — only the
            // binding here varies.
            //   - Steam release  : fixed to LocalTownBackend.
            //   - Dev build      : Remote + Local both compiled; TownBackendResolverForDev dispatches
            //                       by BuildMode at call time.
            //   - Network/mobile : LocalBackend excluded; fixed to RemoteTownBackend.
            // Decorated by the global input blocker via a factory wrapping the inner concrete (.AsSelf)
            // — the inner is no longer bound As<ITownBackend>; the decorator is the port.
#if FS1_STEAM_RELEASE
            builder.Register<LocalTownBackend>(Lifetime.Singleton).AsSelf();
            builder.Register(r => new FS1.Backend.Blocking.InputBlockingTownBackend(
                    r.Resolve<LocalTownBackend>(), r.Resolve<IServerRequestBlockService>()),
                Lifetime.Singleton).As<ITownBackend>();
#elif FS1_INCLUDE_LOCALBACKEND
            builder.Register<RemoteTownBackend>(Lifetime.Singleton).AsSelf();
            builder.Register<LocalTownBackend>(Lifetime.Singleton).AsSelf();
            builder.Register<TownBackendResolverForDev>(Lifetime.Singleton).AsSelf();
            builder.Register(r => new FS1.Backend.Blocking.InputBlockingTownBackend(
                    r.Resolve<TownBackendResolverForDev>(), r.Resolve<IServerRequestBlockService>()),
                Lifetime.Singleton).As<ITownBackend>();
#else
            builder.Register<RemoteTownBackend>(Lifetime.Singleton).AsSelf();
            builder.Register(r => new FS1.Backend.Blocking.InputBlockingTownBackend(
                    r.Resolve<RemoteTownBackend>(), r.Resolve<IServerRequestBlockService>()),
                Lifetime.Singleton).As<ITownBackend>();
#endif

            // IPortBackend (여관 inn/hire) — build-gated triad like Facility/Mail/Fleet:
            //   - Steam release  : fixed to LocalPortBackend (BOTH the ILocalStatusLoader and the
            //                       IPortBackend authority — one instance, registered once).
            //   - Dev build      : Remote + Local both compiled; PortBackendResolverForDev
            //                       dispatches by BuildMode at call time. LocalPortBackend is
            //                       registered As<ILocalStatusLoader>().AsSelf() ONCE here (NOT in
            //                       the loader block) and injected AsSelf into the resolver, so the
            //                       loader instance IS the mutation authority (single-instance
            //                       cheat-defense invariant).
            //   - Network/mobile : LocalBackend excluded; fixed to RemotePortBackend.
            // Decorated by the global input blocker via a factory wrapping the inner concrete
            // (.AsSelf) — the inner is no longer bound As<IPortBackend>; the decorator is the port.
            // LocalPortBackend's As<ILocalStatusLoader>().AsSelf() loader role is UNCHANGED.
#if FS1_STEAM_RELEASE
            builder.Register<LocalPortBackend>(Lifetime.Singleton)
                .As<ILocalStatusLoader>().AsSelf();
            builder.Register(r => new FS1.Backend.Blocking.InputBlockingPortBackend(
                    r.Resolve<LocalPortBackend>(), r.Resolve<IServerRequestBlockService>()),
                Lifetime.Singleton).As<IPortBackend>();
#elif FS1_INCLUDE_LOCALBACKEND
            builder.Register<RemotePortBackend>(Lifetime.Singleton).AsSelf();
            builder.Register<LocalPortBackend>(Lifetime.Singleton)
                .As<ILocalStatusLoader>().AsSelf();          // SINGLE instance: loader + (injected into) resolver
            builder.Register<PortBackendResolverForDev>(Lifetime.Singleton).AsSelf();
            builder.Register(r => new FS1.Backend.Blocking.InputBlockingPortBackend(
                    r.Resolve<PortBackendResolverForDev>(), r.Resolve<IServerRequestBlockService>()),
                Lifetime.Singleton).As<IPortBackend>();
#else
            builder.Register<RemotePortBackend>(Lifetime.Singleton).AsSelf();
            builder.Register(r => new FS1.Backend.Blocking.InputBlockingPortBackend(
                    r.Resolve<RemotePortBackend>(), r.Resolve<IServerRequestBlockService>()),
                Lifetime.Singleton).As<IPortBackend>();
#endif
        }

#if UNITY_EDITOR || DEVELOPMENT_BUILD
        // Debug console (in-game backtick-toggled overlay) registrations.
        // Whole subsystem is dev-only — guarded so release/IL2CPP player
        // builds never see these types. The console MonoBehaviour is a
        // Persistent HUD prefab (RegisterComponentInNewPrefab + DontDestroyOnLoad below).
        private void RegisterDebugConsole(IContainerBuilder builder)
        {
            // Registry: stateless aggregator over IEnumerable<IConsoleCommand>.
            // Singleton — survives across scenes, matches command lifetime.
            builder.Register<ConsoleCommandRegistry>(Lifetime.Singleton)
                .As<IConsoleCommandRegistry>().AsSelf();

            // Scene-change fan-out hub. RegisterEntryPoint guarantees
            // Initialize() fires right after container build so SceneManager
            // subscription is always live (DI_GUIDE §7 Rule 4 — the lazy-
            // singleton ctor-subscription anti-pattern is the reference
            // incident this avoids).
            builder.RegisterEntryPoint<ConsoleSceneObserver>(Lifetime.Singleton);

            // Feature services own scene-bound state for the 3 stateful
            // commands. Each implements I*Feature for command access, plus
            // IConsoleSceneObserver (so they reset on scene change) and
            // IConsoleTickable where they need per-frame work.
            builder.Register<CollisionOverlayFeature>(Lifetime.Singleton)
                .As<ICollisionOverlayFeature>()
                .As<IConsoleSceneObserver>();
            builder.Register<ColliderVisualizerFeature>(Lifetime.Singleton)
                .As<IColliderVisualizerFeature>()
                .As<IConsoleSceneObserver>()
                .As<IConsoleTickable>();
            builder.Register<PosLogFeature>(Lifetime.Singleton)
                .As<IPosLogFeature>()
                .As<IConsoleSceneObserver>()
                .As<IConsoleTickable>();
            // producingani: forces every facility visual into production idle
            // (client-side hook only). No tick — the static override flag does
            // the work; scene observer resets it so new scenes start neutral.
            builder.Register<ProducingAniFeature>(Lifetime.Singleton)
                .As<IProducingAniFeature>()
                .As<IConsoleSceneObserver>();
            // shipani ship-arrival cinematic. UniTask-driven (no per-frame
            // tick), so IConsoleSceneObserver-only — it cancels any in-flight
            // animation and drops scene-bound refs on scene change.
            builder.Register<ShipAnimationFeature>(Lifetime.Singleton)
                .As<IShipAnimationFeature>()
                .As<IConsoleSceneObserver>();

            // Cheat backend port — the cheat console commands inject ICheatBackend
            // (ports-always) instead of calling ILobbyClient directly. Dev-only,
            // matching the console's #if gating (this whole method is
            // #if UNITY_EDITOR || DEVELOPMENT_BUILD).
            //
            // In a localbackend dev build the cheat port moves to localbackend as a build-gated triad,
            // exactly like IFacilityBackend / IMailBackend / IFleetBackend: Remote + Local both
            // compiled, CheatBackendResolverForDev dispatches by BuildMode at call time (Local in
            // BuildMode.Steam, else Remote). LocalCheatBackend is NOT a status loader (cheats have
            // no login-time load), so it is registered AsSelf only — it reuses the SHARED
            // LocalItemModel + the SINGLE LocalMailBackend (the mail loader/mutation authority) to
            // land the cheated state in the very models the rest of the localbackend validates
            // against. Without FS1_INCLUDE_LOCALBACKEND (mobile dev/DEVELOPMENT_BUILD) the port is
            // fixed to the Remote adapter, the pre-existing behavior.
#if FS1_INCLUDE_LOCALBACKEND
            builder.Register<RemoteCheatBackend>(Lifetime.Singleton).AsSelf();
            builder.Register<LocalCheatBackend>(Lifetime.Singleton).AsSelf();
            builder.Register<FS1.Backend.Dev.CheatBackendResolverForDev>(Lifetime.Singleton)
                .As<ICheatBackend>().AsSelf();
#else
            builder.Register<RemoteCheatBackend>(Lifetime.Singleton).As<ICheatBackend>().AsSelf();
#endif

            // Auto-register every IConsoleCommand implementor in the FS1
            // assembly. Adding a stateless command later is "create one file
            // under Console/Commands/", with no edit needed here (Principle 2:
            // Open/Closed). IL2CPP stripping is held off via link.xml
            // (Phase 6 step 27).
            System.Reflection.Assembly asm = typeof(IConsoleCommand).Assembly;
            foreach (Type t in asm.GetTypes())
            {
                if (t.IsAbstract || t.IsInterface)
                {
                    continue;
                }
                if (!typeof(IConsoleCommand).IsAssignableFrom(t))
                {
                    continue;
                }
                builder.Register(t, Lifetime.Singleton).As<IConsoleCommand>();
            }

            // Persistent HUD prefab — ToastMsg pattern. Scoped + DontDestroyOnLoad
            // means the GO survives every scene transition without leaking
            // multiple instances. Eager Resolve below forces instantiation at
            // boot so backtick works from Bootstrap onward.
            if (consoleCommandPrefab != null)
            {
                builder.RegisterComponentInNewPrefab(consoleCommandPrefab, Lifetime.Scoped)
                    .DontDestroyOnLoad();
            }

            // Eager resolve doubles as a boot smoke test: catches (1) the
            // HelpCommand-cycle regression, (2) duplicate command name/alias,
            // (3) registry resolving empty (e.g. namespace misplaced or
            // assembly-scan miss). Throwing here surfaces the bug before any
            // user presses backtick. Also instantiates the console prefab so
            // the GO is live in Bootstrap.
            builder.RegisterBuildCallback(resolver =>
            {
                IConsoleCommandRegistry registry =
                    resolver.Resolve<IConsoleCommandRegistry>();
                if (!registry.AvailableIn(SceneScope.Any).Any())
                {
                    throw new InvalidOperationException(
                        "ConsoleCommandRegistry resolved with zero "
                        + "IConsoleCommand registrations.");
                }
                if (consoleCommandPrefab != null)
                {
                    resolver.Resolve<FS1.Game.DebugTools.ConsoleCommand>();
                }
            });
        }
#endif
    }
}
