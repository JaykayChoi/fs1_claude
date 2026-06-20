package wfleet

// IsFleetDockedAtPort 순수 판정 단위 테스트 — DB/세션 없이 fake fleet/port 로
// 정박 게이트(정지 AND 정박거리)를 검증한다. trade/buy 와 ArrivePort 트래킹이
// 공유하는 게이트이므로 회귀가 두 곳을 동시에 깨뜨릴 수 있어 직접 가드한다.

import (
	"fs1/cms"
	"fs1/lobbyd/genv"
	"testing"
	"time"
)

func dockPort(posX, posY int32) *cms.FPortRow {
	return &cms.FPortRow{No: 1, PosX: posX, PosY: posY}
}

func TestIsFleetDockedAtPort(t *testing.T) {
	now := time.Now()
	port := dockPort(100, 100)

	cases := []struct {
		name  string
		fleet *genv.FFleetItem
		port  *cms.FPortRow
		want  bool
	}{
		{
			// 정지(MoveStartTime zero) + 마커와 동일 위치 → 정박.
			name:  "stationary at marker",
			fleet: &genv.FFleetItem{PosX: 100, PosY: 100, TargetPosX: 100, TargetPosY: 100},
			port:  port,
			want:  true,
		},
		{
			// 정지 + 정박거리(<=4.0 타일) 경계 안쪽(3,4 → 5? no). dx=3,dy=0 → 3 <= 4.
			name:  "stationary within enter distance",
			fleet: &genv.FFleetItem{PosX: 103, PosY: 100, TargetPosX: 103, TargetPosY: 100},
			port:  port,
			want:  true,
		},
		{
			// 정지지만 정박거리 밖(dx=5 > 4.0) → 미정박.
			name:  "stationary but too far",
			fleet: &genv.FFleetItem{PosX: 105, PosY: 100, TargetPosX: 105, TargetPosY: 100},
			port:  port,
			want:  false,
		},
		{
			// 이동 중(MoveStartTime set AND pos!=target) + 근접 → 미정박.
			// leg-start 가 우연히 마커 근처여도 항해 중이면 정박 아님.
			name:  "moving near marker is not docked",
			fleet: &genv.FFleetItem{PosX: 100, PosY: 100, TargetPosX: 200, TargetPosY: 200, MoveStartTime: now},
			port:  port,
			want:  false,
		},
		{
			// /fleet/arrive 가 pos=target 으로 snap 하지만 MoveStartTime 은 남김 →
			// pos==target arm 으로 "정지(도착)"로 읽혀 정박.
			name:  "just-arrived snap (pos==target, MoveStartTime set) is docked",
			fleet: &genv.FFleetItem{PosX: 100, PosY: 100, TargetPosX: 100, TargetPosY: 100, MoveStartTime: now},
			port:  port,
			want:  true,
		},
		{
			// X 랩 인접: 그리드 폭 2160 에서 col 1 과 col 2159 는 ~2 타일 (랩) → 정박.
			name:  "wrap-aware horizontal proximity",
			fleet: &genv.FFleetItem{PosX: 1, PosY: 50, TargetPosX: 1, TargetPosY: 50},
			port:  dockPort(int32(genv.OceanTilemapCols)-1, 50),
			want:  true,
		},
		{
			name:  "nil fleet",
			fleet: nil,
			port:  port,
			want:  false,
		},
		{
			name:  "nil port",
			fleet: &genv.FFleetItem{PosX: 100, PosY: 100, TargetPosX: 100, TargetPosY: 100},
			port:  nil,
			want:  false,
		},
	}

	for _, c := range cases {
		t.Run(c.name, func(t *testing.T) {
			if got := IsFleetDockedAtPort(c.fleet, c.port); got != c.want {
				t.Fatalf("IsFleetDockedAtPort = %v, want %v", got, c.want)
			}
		})
	}
}

// TestIsFleetDockedAtPortBoundary — 정박거리 경계(FLEET_PORT_ENTER_MAX_TILES)를 직접 가드한다.
// 정확히 경계값은 정박(<=), 경계 밖은 미정박.
func TestIsFleetDockedAtPortBoundary(t *testing.T) {
	port := dockPort(0, 0)

	// dx=4, dy=0 → 거리 4.0 == FLEET_PORT_ENTER_MAX_TILES → 정박(<=).
	atBoundary := &genv.FFleetItem{PosX: int32(FLEET_PORT_ENTER_MAX_TILES), PosY: 0,
		TargetPosX: int32(FLEET_PORT_ENTER_MAX_TILES), TargetPosY: 0}
	if !IsFleetDockedAtPort(atBoundary, port) {
		t.Fatalf("distance exactly FLEET_PORT_ENTER_MAX_TILES (%v) must be docked (<=)", FLEET_PORT_ENTER_MAX_TILES)
	}

	// dx=5 > 4.0 → 미정박.
	beyond := &genv.FFleetItem{PosX: int32(FLEET_PORT_ENTER_MAX_TILES) + 1, PosY: 0,
		TargetPosX: int32(FLEET_PORT_ENTER_MAX_TILES) + 1, TargetPosY: 0}
	if IsFleetDockedAtPort(beyond, port) {
		t.Fatal("distance beyond FLEET_PORT_ENTER_MAX_TILES must not be docked")
	}

	// 대각선 경계 밖: dx=3, dy=3 → 거리 sqrt(18)≈4.24 > 4.0 → 미정박. 축별 거리(3,3)는
	// 각각 4.0 이하지만 유클리드 거리는 경계를 넘으므로, 축별 비교가 아닌 진짜 거리 판정인지 가드.
	diagonalBeyond := &genv.FFleetItem{PosX: 3, PosY: 3, TargetPosX: 3, TargetPosY: 3}
	if IsFleetDockedAtPort(diagonalBeyond, port) {
		t.Fatal("diagonal distance sqrt(18)≈4.24 > 4.0 must not be docked (euclidean, not per-axis)")
	}

	// 대각선 경계 안: dx=2, dy=2 → 거리 sqrt(8)≈2.83 <= 4.0 → 정박.
	diagonalWithin := &genv.FFleetItem{PosX: 2, PosY: 2, TargetPosX: 2, TargetPosY: 2}
	if !IsFleetDockedAtPort(diagonalWithin, port) {
		t.Fatal("diagonal distance sqrt(8)≈2.83 <= 4.0 must be docked")
	}
}
