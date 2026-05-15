using FS1.Game.Ocean;
using UnityEngine;

namespace FS1.Core.Config
{
    public enum ControlMode { Manual, Auto }

    [CreateAssetMenu(fileName = "GameConfig", menuName = "FS1/GameConfig")]
    public sealed class GameConfig : ScriptableObject, IOceanConfig
    {
        public ControlMode controlMode = ControlMode.Manual;

        [Header("Homestead Expansion (temporary; will move to server data)")]
        [Tooltip("Number of times the homestead area has been expanded. 0 = initial HomesteadInitialOwnedAreaSideLengthInTiles.")]
        public int expansionCount;

        [Header("Homestead Map Settings")]
        public int HomesteadMapSideLengthInTiles = 200;
        public int HomesteadSeaBandWidth = 49;
        public int HomesteadSandSeaBandWidth = 1;
        public int HomesteadSandBandWidth = 1;
        public int HomesteadGrassSandBandWidth = 1;

        [Header("Input Settings")]
        [Tooltip(
            "카메라 드래그 판정 임계값 (delta.sqrMagnitude 기준, 단위: 픽셀²).\n" +
            "마우스·터치 공통 적용. 기본값 9 ≈ 이동거리 3px.\n" +
            "시설물 탭이 안 될 때(터치 떨림 → 카메라 이동 오인식): 값을 낮추세요.\n" +
            "드래그 후 시설물 팝업이 열릴 때: 값을 높이세요.")]
        [Range(1f, 400f)]
        public float cameraDragThreshold = 9f;

        [Header("Ocean Settings")]
        public OceanSpeedMode oceanSpeedMode = OceanSpeedMode.Fixed;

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
        public float oceanFixedSpeed = 0.1375f;

        public bool oceanOnlyCanMoveToPort;

        [Range(0.05f, 1f)]
        public float minZoom = 0.05f;

        [Range(1f, 16f)]
        public float maxZoom = 4f;

        [Header("Network Settings")]
        // Interval (in seconds) between client-driven /ping requests.
        // Two purposes:
        //   1. Session keepalive — must remain comfortably below the
        //      server's SessionTimeoutSec (typically 120-180s).
        //   2. GameClock diff refresh — each Pong response re-anchors the
        //      client's server-time diff, so a shorter interval bounds the
        //      maximum local-clock drift the GameClock can accumulate.
        // 60s default leaves a healthy keepalive margin while limiting
        // worst-case drift to ~60s of local-clock skew.
        [Range(10f, 600f)]
        public float pingIntervalSec = 60f;

        OceanSpeedMode IOceanConfig.OceanSpeedMode => oceanSpeedMode;
        float IOceanConfig.OceanFixedSpeed => oceanFixedSpeed;
        bool IOceanConfig.OceanOnlyCanMoveToPort => oceanOnlyCanMoveToPort;
        float IOceanConfig.MinZoom => minZoom;
        float IOceanConfig.MaxZoom => maxZoom;
    }
}
