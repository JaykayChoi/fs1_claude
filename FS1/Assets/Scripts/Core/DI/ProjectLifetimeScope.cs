using System;
using FS1.Cms;
using FS1.Core;
using FS1.Core.Assets;
using FS1.Core.Config;
using FS1.Core.Navigation;
using FS1.Core.Popup;
using FS1.Core.Toast;
using FS1.Factories;
using FS1.Models;
using FS1.Models.Application;
using FS1.Game.Ocean;
using FS1.Game.World.Homestead;
using FS1.Network;
using FS1.Network.Clients;
using FS1.Network.Core;
using FS1.ViewModels.Common;
using FS1.ViewModels.Main;
using FS1.ViewModels.Ocean;
using FS1.Views.Common;
using FS1.Views.Main;
using FS1.Views.Ocean;
using UnityEngine;
using UnityEngine.SceneManagement;
using VContainer;
using VContainer.Unity;

namespace FS1.Core.DI
{
    public class ProjectLifetimeScope : LifetimeScope
    {
        [Header("Persistent UI Prefabs")]
        [SerializeField] private ToastMsg toastMsgPrefab;
        [SerializeField] private TopBarView topBarViewPrefab;
        [SerializeField] private MainView mainViewPrefab;
        [SerializeField] private PopupManager popupManagerPrefab;
        [SerializeField] private HudManager hudManagerPrefab;

        [Header("Popup Prefabs")]
        [SerializeField] private ProductionPopupView productionPopupViewPrefab;
        [SerializeField] private PortPopupView portPopupViewPrefab;

        [Header("Network")]
        [SerializeField] private NetworkConfig networkConfigOverride;

        // GameConfig는 PushClient ctor 주입용 — 같은 .asset 인스턴스가
        // ClientNetworkBootstrap의 [SerializeField] gameConfig 와 동일하게 Inspector 할당돼야 함.
        // (RegisterInstance(gameConfig)로 컨테이너 노출하면 PushClient는 ctor로 받음.)
        [Header("Config")]
        [SerializeField] private GameConfig gameConfig;

        private bool persistentHudCreated;

        // ProjectLifetimeScope lives in BootstrapScene but owns stores
        // (AccountStore, ItemStore, FacilityStore) that must survive scene
        // transitions. Without DontDestroyOnLoad, the scope is destroyed when
        // BootstrapScene unloads (SingleMode LoadScene), disposing the container
        // and losing the store instances. Downstream scenes (MainScene) then
        // fail to resolve these stores via fallback lookup.
        protected override void Awake()
        {
            base.Awake();
            DontDestroyOnLoad(gameObject);
            SceneManager.sceneLoaded += OnSceneLoaded;
        }

        protected override void OnDestroy()
        {
            SceneManager.sceneLoaded -= OnSceneLoaded;
            base.OnDestroy();
        }

        // Persistent HUD is created lazily on the first gameplay-scene load
        // (HomesteadScene / OceanScene), not at game start. This keeps BootstrapScene
        // and LoginScene free of HUD overlay artifacts. Subsequent scene loads
        // are ignored — the HUD GameObjects already live across scenes via
        // .DontDestroyOnLoad() applied at registration.
        private void OnSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            if (persistentHudCreated)
            {
                return;
            }
            if (scene.name != "OceanScene"
                && scene.name != "HomesteadScene")
            {
                return;
            }

            // Resolve dependencies first (PopupManager / HudManager are injected
            // into MainView), then the views that depend on them.
            Container.Resolve<PopupManager>();
            Container.Resolve<HudManager>();
            Container.Resolve<TopBarView>();
            Container.Resolve<MainView>();
            persistentHudCreated = true;
        }

        private void ValidateRequiredPrefabs()
        {
            if (toastMsgPrefab == null)
            {
                Debug.LogError("[ProjectLifetimeScope] ToastMsg prefab is not assigned.");
            }
            if (topBarViewPrefab == null)
            {
                Debug.LogError("[ProjectLifetimeScope] TopBarView prefab is not assigned.");
            }
            if (mainViewPrefab == null)
            {
                Debug.LogError("[ProjectLifetimeScope] MainView prefab is not assigned.");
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

            // GameConfig 의 모든 designer 값은 좁은 read-only 인터페이스 6개로만 노출한다
            // (IInputConfig / IHomesteadMapConfig / IOceanConfig / IPingConfig / IPushdConfig /
            //  IGatewayConfig).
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
                .As<IHomesteadMapConfig>()
                .As<IOceanConfig>()
                .As<IPingConfig>()
                .As<IPushdConfig>()
                .As<IGatewayConfig>()
                .AsSelf();

            builder.Register<NetworkSession>(Lifetime.Singleton);
            builder.Register<NetworkEventBus>(Lifetime.Singleton);

            // Phase I: IStatusClient — gatewayd 의 /endpoint/status 호출.
            // EnableGateway 분기는 SessionRecoveryManager 내부에서 (호출 여부 조절).
            // 항상 등록해야 SessionRecoveryManager 의 ctor 가 안전하게 inject 받음
            // — 이전엔 EnableGateway 조건부 등록 + ctor 의 = null default 가 VContainer
            // 버전 의존성으로 fragile (code review MEDIUM #2 fix).
            builder.Register<StatusClient>(Lifetime.Singleton).As<IStatusClient>().AsSelf();

            // IPostLoginGameStateLoader — LoginViewModel 의 manual login 과
            // SessionRecoveryManager 의 자동 re-login 이 동일한 status fetch 단계를
            // 거치도록 추출 (HIGH #1 회귀 방지).
            builder.Register<PostLoginGameStateLoader>(Lifetime.Singleton)
                .As<IPostLoginGameStateLoader>().AsSelf();

            // IAuthCredentialStore — 자동 re-login 용 credential 저장소.
            // Walking-skeleton: 메모리 기반 (process lifetime). production 은
            // EncryptedPlayerPrefs 또는 platform-native secure storage 로 교체
            // (SESSION_TODO Phase I follow-up).
            //
            // MemoryAuthCredentialStore 는 `#if UNITY_EDITOR || DEVELOPMENT_BUILD`
            // 가드 (평문 password 보관, production 금지). release 빌드에서는
            // 클래스가 컴파일에서 제외되므로 본 등록도 같은 가드. release 빌드의
            // SessionRecoveryManager 가 IAuthCredentialStore 를 resolve 못 하면
            // VContainerException — production credential store 가 land 되기 전
            // 까지 release 빌드에서는 자동 re-login 미동작 (LoginScene fallback).
#if UNITY_EDITOR || DEVELOPMENT_BUILD
            builder.Register<MemoryAuthCredentialStore>(Lifetime.Singleton)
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
            // + Pong responses; business logic comparing against server _us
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

            // Scene navigation
            builder.Register<GameSceneService>(Lifetime.Singleton).As<IGameSceneService>().AsSelf();

            // Stores — registered as both their concrete type (legacy callers) and
            // their domain interface (preferred for ViewModel injection).
            builder.Register<AccountStore>(Lifetime.Singleton).As<IAccountStore>().AsSelf();
            builder.Register<ItemStore>(Lifetime.Singleton).As<IItemStore>().AsSelf();
            builder.Register<FacilityStore>(Lifetime.Singleton).As<IFacilityStore>().AsSelf();
            builder.Register<CrewStore>(Lifetime.Singleton).As<ICrewStore>().AsSelf();
            builder.Register<FleetStore>(Lifetime.Singleton).As<IFleetStore>().AsSelf();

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
            if (portPopupViewPrefab != null)
            {
                builder.RegisterInstance(portPopupViewPrefab);
            }
            builder.Register<PortPopupViewModelFactory>(Lifetime.Singleton);
            builder.Register<PortPopupFactory>(Lifetime.Singleton);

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
            builder.Register<ServerErrorService>(Lifetime.Singleton);

            builder.Register<BottomTrayService>(Lifetime.Singleton)
                .As<IBottomTrayService>().AsSelf();
            builder.Register<FacilityEditState>(Lifetime.Singleton)
                .As<IReadOnlyFacilityEditState>()
                .As<IFacilityEditState>()
                .AsSelf();
            builder.Register<FacilityEditService>(Lifetime.Singleton)
                .As<IFacilityEditService>().AsSelf();
            builder.Register<InteractionState>(Lifetime.Singleton)
                .As<IReadOnlyInteractionState>()
                .As<IInteractionState>()
                .AsSelf();
            builder.Register<PortNavigationService>(Lifetime.Singleton)
                .As<IPortNavigationService>()
                .AsSelf();
            builder.Register<CameraFollowService>(Lifetime.Singleton)
                .As<ICameraFollowService>()
                .AsSelf();

            // ViewModels — Scoped so VContainer can inject Store dependencies into
            // them when MonoBehaviour Views are wired up via [Inject].
            builder.Register<MainViewModel>(Lifetime.Scoped);
            builder.Register<TopBarViewModel>(Lifetime.Scoped);

            // Persistent UI prefabs — VContainer instantiates and keeps them alive
            // across scene transitions. Registers the MonoBehaviour itself so
            // Show()/Resolve<>() callers receive the live instance.
            if (toastMsgPrefab != null)
            {
                builder.RegisterComponentInNewPrefab(toastMsgPrefab, Lifetime.Scoped)
                    .DontDestroyOnLoad();
            }
            if (topBarViewPrefab != null)
            {
                builder.RegisterComponentInNewPrefab(topBarViewPrefab, Lifetime.Scoped)
                    .DontDestroyOnLoad();
            }
            if (popupManagerPrefab != null)
            {
                builder.RegisterComponentInNewPrefab(popupManagerPrefab, Lifetime.Scoped)
                    .DontDestroyOnLoad();
            }
            if (hudManagerPrefab != null)
            {
                builder.RegisterComponentInNewPrefab(hudManagerPrefab, Lifetime.Scoped)
                    .DontDestroyOnLoad();
            }
            if (mainViewPrefab != null)
            {
                builder.RegisterComponentInNewPrefab(mainViewPrefab, Lifetime.Scoped)
                    .DontDestroyOnLoad();
            }

            // Inject into BootstrapController (found in this scene's hierarchy)
            builder.RegisterComponentInHierarchy<BootstrapController>();
            builder.RegisterComponentInHierarchy<ClientNetworkBootstrap>();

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
                resolver.Resolve<ServerErrorService>();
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
            });
        }
    }
}
