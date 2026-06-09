using FS1.Core.Ocean;
using FS1.Game.Ocean;
using FS1.Game.World.Homestead;
using FS1.Network;
using FS1.Network.Clients;
using UnityEngine;
using UnityEngine.Serialization;

namespace FS1.Core.Config
{
    public enum ControlMode { Manual, Auto }

    // ─────────────────────────────────────────────────────────────────────────
    // GameConfig — single ScriptableObject backing all designer-tunable
    // runtime knobs. Lives at Content/Shared/Config/GameConfig.asset
    // (Addressables address "GameConfig").
    //
    //                            ⚠ CONVENTION ⚠
    // Every value MUST be exposed to runtime code through a narrow read-only
    // interface — never as a `public` field and never as a public property on
    // this class. Consumers depend on the interface, not the concrete type.
    //
    // Why this is non-negotiable:
    //   1. `public` field = anyone can WRITE at runtime. ScriptableObject
    //      mutations PERSIST IN THE EDITOR (the .asset YAML is rewritten on
    //      exit Play Mode), so a stray assignment silently rewrites the
    //      designer-authored value. In a built player the write is in-memory
    //      only and disappears at next launch — i.e. the bug shows up in the
    //      Editor but never in QA's build. That asymmetry has burned us.
    //   2. A concrete-typed dependency lets a subsystem read fields that
    //      have nothing to do with it (Ocean code reaching into Homestead
    //      map dims, etc.), defeating the layer boundary documented in
    //      CLIENT_RULE.md §3.
    //   3. Tests/mocks become trivial when the dependency is a 1–5 method
    //      interface; impossible when it's a ScriptableObject with 14
    //      fields.
    //
    // How to add a new value:
    //   a. Add a `[SerializeField] private` field (camelCase). Use
    //      `[FormerlySerializedAs(...)]` if you ever rename a serialized
    //      field — the .asset YAML key must stay matchable or designers
    //      lose their values.
    //   b. Pick the matching narrow interface (IInputConfig,
    //      IHomesteadMapConfig, IHomesteadShipArrivalConfig, IPingConfig,
    //      IPushdConfig, IGatewayConfig, IOceanConfig).
    //      If none fits, create a new one alongside its primary consumer.
    //      DO NOT widen an existing interface to cover an unrelated concern.
    //   c. Add an explicit interface implementation at the bottom of this
    //      file: `T IXxxConfig.PropertyName => fieldName;`
    //   d. Register the new interface in ProjectLifetimeScope.Configure
    //      (look for the `.As<IOceanConfig>()` chain on the GameConfig
    //      registration).
    //   e. Consumers inject the interface via `[Inject]` (MonoBehaviour) or
    //      constructor (pure C#). They MUST NOT reference GameConfig
    //      directly — that's a code-review block.
    //
    // The only legitimate place to reference the concrete GameConfig type is:
    //   • This file.
    //   • Composition roots (ProjectLifetimeScope / HomesteadLifetimeScope /
    //     OceanSceneManager asset load) that hand the instance to the DI
    //     container as its interfaces.
    //   • Editor-only tooling (GameConfigSetup, HomesteadBakeMenu) where
    //     writing to the asset is the explicit intent — and even there,
    //     prefer SerializedObject so the field can stay private.
    // ─────────────────────────────────────────────────────────────────────────
    [CreateAssetMenu(fileName = "GameConfig", menuName = "FS1/GameConfig")]
    public sealed class GameConfig : ScriptableObject,
        IInputConfig,
        IHomesteadMapConfig,
        IHomesteadShipArrivalConfig,
        IPingConfig,
        IPushdConfig,
        IGatewayConfig,
        IOceanConfig
    {
        // ── Input / Camera ──────────────────────────────────────────────────
        [Header("Input / Camera")]
        [SerializeField] private ControlMode controlMode = ControlMode.Manual;

        [Tooltip(
            "카메라 드래그 판정 임계값 (delta.sqrMagnitude 기준, 단위: 픽셀²).\n" +
            "마우스·터치 공통 적용. 기본값 9 ≈ 이동거리 3px.\n" +
            "시설물 탭이 안 될 때(터치 떨림 → 카메라 이동 오인식): 값을 낮추세요.\n" +
            "드래그 후 시설물 팝업이 열릴 때: 값을 높이세요.")]
        [Range(1f, 400f)]
        [SerializeField] private float cameraDragThreshold = 9f;

        // ── Homestead map ───────────────────────────────────────────────────
        // expansionCount: temporary dev toggle — will move to server data
        // (AccountStore.HomesteadExpansionCount). Owned-area math reads this
        // through IHomesteadMapConfig.ExpansionCount; once server-driven,
        // delete this field and back the interface property with the store.
        [Header("Homestead Expansion (temporary; will move to server data)")]
        [Tooltip("Number of times the homestead area has been expanded. 0 = initial HomesteadInitialOwnedAreaSideLengthInTiles.")]
        [SerializeField] private int expansionCount;

        // [FormerlySerializedAs] preserves the existing .asset YAML keys so
        // the rename from PascalCase public fields to camelCase private
        // fields does not lose designer-authored values. Do not remove these
        // attributes — Unity's serializer matches by the YAML key, and the
        // committed asset still holds the old "HomesteadXxx" names.
        [Header("Homestead Map Settings")]
        [FormerlySerializedAs("HomesteadMapSideLengthInTiles")]
        [SerializeField] private int homesteadMapSideLengthInTiles = 200;
        [FormerlySerializedAs("HomesteadSeaBandWidth")]
        [SerializeField] private int homesteadSeaBandWidth = 49;
        [FormerlySerializedAs("HomesteadSandSeaBandWidth")]
        [SerializeField] private int homesteadSandSeaBandWidth = 1;
        [FormerlySerializedAs("HomesteadSandBandWidth")]
        [SerializeField] private int homesteadSandBandWidth = 1;
        [FormerlySerializedAs("HomesteadGrassSandBandWidth")]
        [SerializeField] private int homesteadGrassSandBandWidth = 1;

        // ── Homestead ship arrival / departure ──────────────────────────────
        // Duration of the dock slide cinematic: the moving ship is shown for this many
        // seconds while sliding between the off-screen start cell and the dock. Default 20s
        // matches the shipani-20 test speed over the fixed +60-tile lane. Reused for the
        // departure slide-out (the symmetric counterpart of the approach).
        [Header("Homestead Ship Arrival")]
        [Tooltip("입항 연출 길이(초). 함대 도착 시각 N초 전부터 부두로 다가오는 연출 재생. 기본 20. 출항 연출(부두에서 빠져나가는 슬라이드) 길이로도 재사용.")]
        [Range(1f, 120f)]
        [SerializeField] private float homesteadShipArrivalSeconds = 20f;

        // Dock settle-hold, applied symmetrically to both transitions: arrival holds the
        // moving ship at the dock for this long before swapping to the static docked sprite;
        // departure holds the static dock for this long before sliding out. Bridges the
        // moving↔static sprite swap so it is not an abrupt pop. Default 1s.
        [Tooltip("부두 정박 연출의 정지(hold) 시간(초). 입항·출항 양쪽에서 이동 스프라이트↔정적 스프라이트 교체를 부드럽게 잇는다. 기본 1.")]
        [Range(0f, 10f)]
        [SerializeField] private float homesteadShipDockHoldSeconds = 1f;

        // 부두 입항 선박의 '순항' 속도(셀/초). OceanScene 의 실제 선단 이동 속도와 무관한 고정값.
        // 입항 애니메이션은 cruise-then-decelerate: 이 속도로 등속 순항하다가 마지막
        // HomesteadShipDecelerationSeconds 구간에서 0까지 감속해 정박한다. 시작 거리(부두로부터
        // 떨어진 셀 수)는 speed × (슬라이드 길이 − 감속시간/2) 로 파생된다. 평시 입항(20초)·MQ1
        // 튜토리얼(3초) 모두 이 동일한 순항 속도 + 동일한 감속 구간을 쓰므로 화면에 보이는 정박
        // 연출이 동일하고, 슬라이드 길이만 다르면 순항 거리만 달라진다(속도는 절대 빨라지지 않음).
        // 기본 3 = 기존 평시 입항(60셀 ÷ 20초)과 동일하므로 평시 입항 거리가 보존된다.
        [Tooltip("부두 입항 선박의 순항 속도(셀/초, 고정). 오션 선단 속도와 무관. 시작 거리 = 속도×(슬라이드길이−감속시간/2). 기본 3 = 기존 평시 입항 보존.")]
        [Range(0.5f, 20f)]
        [SerializeField] private float homesteadShipSpeed = 3f;

        // 입항 마지막 감속 구간의 길이(초). 선박이 순항 속도에서 0까지 (선형) 감속해 부두에 멈추는
        // 시간. 평시 입항·MQ1 튜토리얼 모두 같은 절대값을 써서 정박 직전 감속 모습이 동일하게 보인다
        // (같은 순항 속도 + 같은 감속 시간 ⇒ 같은 감속 거리/속도 프로파일). 값이 클수록 더 길게,
        // 더 멀리서부터 감속한다. 슬라이드 길이보다 크면 전체가 감속이 되므로 내부에서 클램프된다.
        // 기본 1.5초.
        [Tooltip("입항 마지막 감속 구간 길이(초). 순항→0 선형 감속. 평시·튜토리얼 공통이라 정박 직전 연출이 동일. 기본 1.5.")]
        [Range(0f, 10f)]
        [SerializeField] private float homesteadShipDecelerationSeconds = 1.5f;

        // ── Homestead facility chimney smoke ────────────────────────────────
        // Frame rate of the 4-frame chimney smoke loop (frames/sec); 4 = one
        // puff cycle per second. Consumed by EDITOR tooling only — the
        // FS1 > Build Chimney Smoke Assets menu bakes it into
        // Facility_SmokeClip.anim, so changing this value does nothing until
        // that menu is re-run. No runtime interface on purpose: runtime code
        // never reads it (the Animator plays whatever the baked clip says),
        // and the builder reads the private field via SerializedObject per
        // the editor-tooling exception documented above.
        [Header("Homestead Facility Smoke")]
        [Tooltip(
            "굴뚝 연기 4프레임 루프의 재생 속도(프레임/초). 4 = 1초에 한 사이클(낮출수록 느려짐).\n" +
            "변경 후 FS1 > Build Chimney Smoke Assets 메뉴를 다시 실행해야 .anim에 반영됩니다.")]
        [Range(1f, 12f)]
        [SerializeField] private float facilitySmokeFrameRate = 4f;

        // ── Homestead sea-wave tiles ────────────────────────────────────────
        // Frame rate of the Homestead sea-wave AnimatedTiles (frames/sec). Read
        // by the sea wave tile builder at bake time and written into each
        // AnimatedTile's m_MinSpeed/m_MaxSpeed. Consumed by EDITOR tooling only —
        // the FS1 > Homestead Sea Wave Tiles... menu bakes it into the
        // tile_{11..18}.asset AnimatedTiles, so changing this value does nothing
        // until that menu is re-run. No runtime interface on purpose: runtime
        // code never reads it (the Tilemap plays whatever the baked tile speed
        // says), and the builder reads the private field via SerializedObject per
        // the editor-tooling exception documented above.
        [Header("Homestead Sea Wave")]
        [Tooltip(
            "Homestead 바다 물결 AnimatedTile 의 재생 속도(프레임/초). 4 = 1초에 한 사이클(낮출수록 느려짐).\n" +
            "변경 후 FS1 > Homestead Sea Wave Tiles... 메뉴를 다시 실행해야 .asset 타일에 반영됩니다.")]
        [Range(1f, 12f)]
        [SerializeField] private float homesteadSeaWaveFrameRate = 4f;

        // ── Ocean ───────────────────────────────────────────────────────────
        [Header("Ocean Settings")]
        [SerializeField] private OceanSpeedMode oceanSpeedMode = OceanSpeedMode.Fixed;

        // 선박 이동 속도. 단위: tile/sec.
        //
        // 기준 정의: "리스본(840, 358) → 캘리컷(1348, 552) 을 희망봉 경유로 2시간(=7200초)에
        // 도착하는 속도" 를 20 노트로 둔다. 대륙 우회 실제 항해 경로는 약 990 타일이므로
        //   20 노트 = 990 / 7200 ≈ 0.1375 tile/sec
        //   1 노트  ≈ 0.006875 tile/sec
        //
        // FixedSpeedStrategy.GetSpeed() 와 FleetMovementCalculator(서버 스냅샷 재계산) 양쪽이
        // 같은 값을 사용하므로 여기만 바꾸면 일관 적용됨. 추후 정식 로직 도입 시 단위를 노트로
        // 바꾸고 내부 변환 상수(0.006875)로 곱하는 구조로 교체 예정.
        [Range(0.01f, 10f)]
        [SerializeField] private float oceanFixedSpeed = 0.1375f;

        [SerializeField] private bool oceanOnlyCanMoveToPort;

        [Range(0.05f, 1f)]
        [SerializeField] private float minZoom = 0.05f;

        [Range(1f, 16f)]
        [SerializeField] private float maxZoom = 4f;

        // ── Network (ping) ──────────────────────────────────────────────────
        // Interval (in seconds) between client-driven /ping requests.
        // Two purposes:
        //   1. Session keepalive — must remain comfortably below the
        //      server's SessionTimeoutSec (typically 120-180s).
        //   2. GameClock diff refresh — each Pong response re-anchors the
        //      client's server-time diff, so a shorter interval bounds the
        //      maximum local-clock drift the GameClock can accumulate.
        // 60s default leaves a healthy keepalive margin while limiting
        // worst-case drift to ~60s of local-clock skew.
        [Header("Network Settings")]
        [Range(10f, 600f)]
        [SerializeField] private float pingIntervalSec = 60f;

        // ── Gateway (dynamic URL resolution) ────────────────────────────────
        // gatewayd 의 /endpoint/status 로 동적 lobbyd / pushd URL 받기 활성화.
        // false 면 NetworkConfig.ServerAddress 의 hardcoded URL 만 사용 (dev /
        // 단일 노드). true 일 때 multi-lobbyd / multi-pushd 운영에서 클라가
        // P2C 선택 / 재할당 흐름을 거친다. Phase I 의 IStatusClient wiring 시
        // 사용. 기본 false 유지 (단일 노드 dev 환경 호환).
        //
        // 서버 측 gatewayd 자체는 항상 떠 있을 수 있음 — 이 토글은 *클라*
        // 측의 사용 여부.
        [Header("Gateway (Dynamic URL Resolution)")]
        [Tooltip(
            "gatewayd 의 /endpoint/status 호출로 동적 URL 받기. false면 NetworkConfig 의 " +
            "hardcoded ServerAddress 만 사용. multi-node 운영 시 true. 기본 false.")]
        [SerializeField] private bool enableGateway;

        // ── Pushd (chat / notifications) ────────────────────────────────────
        // pushd long-polling 연결 활성화. false면 PushClient가 VContainer에 등록되지 않아
        // 인스턴스 자체가 존재하지 않음 (Container.Resolve<IPushClient> 실패).
        // 프로덕션에서 채팅 서비스를 시작할 때만 true. 기본 false.
        // 서버 측 lobbyd 의 gconf.IsPushdEnabled 와는 별개 토글 — 클라 단독으로 끄거나 켤 수 있음.
        [Header("Pushd (Chat / Notifications)")]
        [Tooltip(
            "pushd long-polling 연결 활성화. false면 PushClient 가 VContainer 에 등록되지 않아 인스턴스 자체가 존재하지 않음. " +
            "프로덕션에서 채팅 서비스를 시작할 때만 true로 변경. 기본 false 유지.")]
        [SerializeField] private bool enablePushd;

        // /chat/msg 송신 전 클라가 거부하는 최대 문자열 길이.
        // 서버 측 정책은 pushd /chat/msg 핸들러에서 cms.FChatCategoryRow.TextLimit + chatMsgLengthMargin 로 enforce.
        // 서버 핸들러가 현재 일부 코멘트 처리되어 있어 본 작업 범위에서는 클라 측 보수적 기본값 200 사용.
        // 서버가 진실의 원천이므로 동기화 어긋나면 클라는 통과시키지만 서버에서 차단되어 토스트가 표시됨.
        [Tooltip(
            "/chat/msg 송신 전 클라 거부 max 길이. 서버 측 enforce(cms.FChatCategoryRow.TextLimit)와 동기화 권장. " +
            "기본 200.")]
        [Range(1, 4096)]
        [SerializeField] private int maxChatMessageLength = 200;

        // ── Interface implementations ───────────────────────────────────────
        // Explicit implementations on purpose: consumers cannot accidentally
        // call them by holding a concrete GameConfig reference. The only way
        // to read a value is via the interface — which is what DI hands them.

        // IInputConfig
        ControlMode IInputConfig.ControlMode => controlMode;
        float IInputConfig.CameraDragThreshold => cameraDragThreshold;

        // IHomesteadMapConfig
        int IHomesteadMapConfig.MapSideLengthInTiles => homesteadMapSideLengthInTiles;
        int IHomesteadMapConfig.SeaBandWidth => homesteadSeaBandWidth;
        int IHomesteadMapConfig.SandSeaBandWidth => homesteadSandSeaBandWidth;
        int IHomesteadMapConfig.SandBandWidth => homesteadSandBandWidth;
        int IHomesteadMapConfig.GrassSandBandWidth => homesteadGrassSandBandWidth;
        int IHomesteadMapConfig.ExpansionCount => expansionCount;

        // IHomesteadShipArrivalConfig
        float IHomesteadShipArrivalConfig.ShipArrivalSeconds => homesteadShipArrivalSeconds;
        float IHomesteadShipArrivalConfig.ShipDockHoldSeconds => homesteadShipDockHoldSeconds;
        float IHomesteadShipArrivalConfig.ShipSpeed => homesteadShipSpeed;
        float IHomesteadShipArrivalConfig.ShipDecelerationSeconds => homesteadShipDecelerationSeconds;

        // IOceanConfig
        OceanSpeedMode IOceanConfig.OceanSpeedMode => oceanSpeedMode;
        float IOceanConfig.OceanFixedSpeed => oceanFixedSpeed;
        bool IOceanConfig.OceanOnlyCanMoveToPort => oceanOnlyCanMoveToPort;
        float IOceanConfig.MinZoom => minZoom;
        float IOceanConfig.MaxZoom => maxZoom;

        // IPingConfig
        float IPingConfig.PingIntervalSec => pingIntervalSec;

        // IPushdConfig
        bool IPushdConfig.EnablePushd => enablePushd;
        int IPushdConfig.MaxChatMessageLength => maxChatMessageLength;

        // IGatewayConfig
        bool IGatewayConfig.EnableGateway => enableGateway;
    }
}
