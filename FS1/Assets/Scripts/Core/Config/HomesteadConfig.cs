using FS1.Game.World.Homestead;
using UnityEngine;

namespace FS1.Core.Config
{
    // Homestead tuning asset (Assets/Content/Shared/Config/HomesteadConfig.asset) — every
    // designer knob whose concern is the Homestead scene: map band layout, owned-area
    // expansion, the dock ship arrival/departure animation, and the two editor-bake frame
    // rates (chimney smoke / sea wave). Split out of GameConfig so homestead concerns stop
    // accumulating on the global asset.
    //
    // Same convention as GameConfig (see GameConfig.cs header for the full rationale):
    // every value is exposed to runtime ONLY through a narrow read-only interface
    // (IHomesteadMapConfig / IHomesteadShipArrivalConfig) — never as a public field or
    // property. Registered in ProjectLifetimeScope with a CreateInstance fallback so an
    // unwired slot still carries the serialized defaults. The two editor-bake frame rates
    // have NO runtime interface on purpose — editor tooling reads the private fields via
    // SerializedObject (the editor-tooling exception documented in GameConfig.cs).
    [CreateAssetMenu(fileName = "HomesteadConfig", menuName = "FS1/Config/Homestead Config")]
    public sealed class HomesteadConfig : ScriptableObject,
        IHomesteadMapConfig,
        IHomesteadShipArrivalConfig
    {
        // expansionCount: temporary dev toggle — will move to server data
        // (AccountStore.HomesteadExpansionCount). Owned-area math reads this
        // through IHomesteadMapConfig.ExpansionCount; once server-driven,
        // delete this field and back the interface property with the store.
        [Header("Expansion (temporary; will move to server data)")]
        [Tooltip("Number of times the homestead area has been expanded. 0 = initial HomesteadInitialOwnedAreaSideLengthInTiles.")]
        [SerializeField] private int expansionCount;

        [Header("Map Settings")]
        [SerializeField] private int mapSideLengthInTiles = 200;
        [SerializeField] private int seaBandWidth = 49;
        [SerializeField] private int sandSeaBandWidth = 1;
        [SerializeField] private int sandBandWidth = 1;
        [SerializeField] private int grassSandBandWidth = 1;

        // ── Ship arrival / departure ────────────────────────────────────────
        // Duration of the dock slide cinematic: the moving ship is shown for this many
        // seconds while sliding between the off-screen start cell and the dock. Default 20s
        // matches the shipani-20 test speed over the fixed +60-tile lane. Reused for the
        // departure slide-out (the symmetric counterpart of the approach).
        [Header("Ship Arrival")]
        [Tooltip("입항 연출 길이(초). 함대 도착 시각 N초 전부터 부두로 다가오는 연출 재생. 기본 20. 출항 연출(부두에서 빠져나가는 슬라이드) 길이로도 재사용.")]
        [Range(1f, 120f)]
        [SerializeField] private float shipArrivalSeconds = 20f;

        // Dock settle-hold, applied symmetrically to both transitions: arrival holds the
        // moving ship at the dock for this long before swapping to the static docked sprite;
        // departure holds the static dock for this long before sliding out. Bridges the
        // moving↔static sprite swap so it is not an abrupt pop. Default 1s.
        [Tooltip("부두 정박 연출의 정지(hold) 시간(초). 입항·출항 양쪽에서 이동 스프라이트↔정적 스프라이트 교체를 부드럽게 잇는다. 기본 1.")]
        [Range(0f, 10f)]
        [SerializeField] private float shipDockHoldSeconds = 1f;

        // 부두 입항 선박의 '순항' 속도(셀/초). OceanScene 의 실제 선단 이동 속도와 무관한 고정값.
        // 입항 애니메이션은 cruise-then-decelerate: 이 속도로 등속 순항하다가 마지막
        // shipDecelerationSeconds 구간에서 0까지 감속해 정박한다. 시작 거리(부두로부터
        // 떨어진 셀 수)는 speed × (슬라이드 길이 − 감속시간/2) 로 파생된다. 평시 입항(20초)·MQ1
        // 튜토리얼(3초) 모두 이 동일한 순항 속도 + 동일한 감속 구간을 쓰므로 화면에 보이는 정박
        // 연출이 동일하고, 슬라이드 길이만 다르면 순항 거리만 달라진다(속도는 절대 빨라지지 않음).
        // 기본 3 = 기존 평시 입항(60셀 ÷ 20초)과 동일하므로 평시 입항 거리가 보존된다.
        [Tooltip("부두 입항 선박의 순항 속도(셀/초, 고정). 오션 선단 속도와 무관. 시작 거리 = 속도×(슬라이드길이−감속시간/2). 기본 3 = 기존 평시 입항 보존.")]
        [Range(0.5f, 20f)]
        [SerializeField] private float shipSpeed = 3f;

        // 입항 마지막 감속 구간의 길이(초). 선박이 순항 속도에서 0까지 (선형) 감속해 부두에 멈추는
        // 시간. 평시 입항·MQ1 튜토리얼 모두 같은 절대값을 써서 정박 직전 감속 모습이 동일하게 보인다
        // (같은 순항 속도 + 같은 감속 시간 ⇒ 같은 감속 거리/속도 프로파일). 값이 클수록 더 길게,
        // 더 멀리서부터 감속한다. 슬라이드 길이보다 크면 전체가 감속이 되므로 내부에서 클램프된다.
        // 기본 1.5초.
        [Tooltip("입항 마지막 감속 구간 길이(초). 순항→0 선형 감속. 평시·튜토리얼 공통이라 정박 직전 연출이 동일. 기본 1.5.")]
        [Range(0f, 10f)]
        [SerializeField] private float shipDecelerationSeconds = 1.5f;

        // ── Facility chimney smoke (editor bake only) ───────────────────────
        // Frame rate of the 4-frame chimney smoke loop (frames/sec); 4 = one
        // puff cycle per second. Consumed by EDITOR tooling only — the
        // FS1 > Build Chimney Smoke Assets menu bakes it into
        // Facility_SmokeClip.anim, so changing this value does nothing until
        // that menu is re-run. No runtime interface on purpose: runtime code
        // never reads it (the Animator plays whatever the baked clip says),
        // and the builder reads the private field via SerializedObject per
        // the editor-tooling exception documented in GameConfig.cs.
        [Header("Facility Smoke")]
        [Tooltip(
            "굴뚝 연기 4프레임 루프의 재생 속도(프레임/초). 4 = 1초에 한 사이클(낮출수록 느려짐).\n" +
            "변경 후 FS1 > Build Chimney Smoke Assets 메뉴를 다시 실행해야 .anim에 반영됩니다.")]
        [Range(1f, 12f)]
        [SerializeField] private float facilitySmokeFrameRate = 4f;

        // ── Sea-wave tiles (editor bake only) ───────────────────────────────
        // Frame rate of the Homestead sea-wave AnimatedTiles (frames/sec). Read
        // by the sea wave tile builder at bake time and written into each
        // AnimatedTile's m_MinSpeed/m_MaxSpeed. Consumed by EDITOR tooling only —
        // the FS1 > Homestead Sea Wave Tiles... menu bakes it into the
        // tile_{11..18}.asset AnimatedTiles, so changing this value does nothing
        // until that menu is re-run. No runtime interface on purpose (same
        // rationale as facilitySmokeFrameRate above).
        [Header("Sea Wave")]
        [Tooltip(
            "Homestead 바다 물결 AnimatedTile 의 재생 속도(프레임/초). 4 = 1초에 한 사이클(낮출수록 느려짐).\n" +
            "변경 후 FS1 > Homestead Sea Wave Tiles... 메뉴를 다시 실행해야 .asset 타일에 반영됩니다.")]
        [Range(1f, 12f)]
        [SerializeField] private float seaWaveFrameRate = 4f;

        // ── Interface implementations ───────────────────────────────────────
        // Explicit implementations on purpose (the GameConfig convention): the only way to
        // read a value is via the narrow interface DI hands the consumer.

        // IHomesteadMapConfig
        int IHomesteadMapConfig.MapSideLengthInTiles => mapSideLengthInTiles;
        int IHomesteadMapConfig.SeaBandWidth => seaBandWidth;
        int IHomesteadMapConfig.SandSeaBandWidth => sandSeaBandWidth;
        int IHomesteadMapConfig.SandBandWidth => sandBandWidth;
        int IHomesteadMapConfig.GrassSandBandWidth => grassSandBandWidth;
        int IHomesteadMapConfig.ExpansionCount => expansionCount;

        // IHomesteadShipArrivalConfig
        float IHomesteadShipArrivalConfig.ShipArrivalSeconds => shipArrivalSeconds;
        float IHomesteadShipArrivalConfig.ShipDockHoldSeconds => shipDockHoldSeconds;
        float IHomesteadShipArrivalConfig.ShipSpeed => shipSpeed;
        float IHomesteadShipArrivalConfig.ShipDecelerationSeconds => shipDecelerationSeconds;
    }
}
