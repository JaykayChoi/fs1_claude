package gconf

import (
	"reflect"
	"testing"
)

// pushd 의 serverIds 해석은 운영 silent-drop 의 첫 번째 방어선이므로
// 개별 분기를 모두 가드한다.

func TestResolveServerIds_DevMissing_FallbackOne(t *testing.T) {
	got := resolveServerIds(nil, false, true)
	if !reflect.DeepEqual(got, []int{1}) {
		t.Fatalf("dev missing → %v, want [1]", got)
	}
}

func TestResolveServerIds_DevEmptyList_FallbackOne(t *testing.T) {
	// yml 에 `serverIds: []` 처럼 IsSet=true 이나 빈 리스트인 경우.
	got := resolveServerIds([]int{}, true, true)
	if !reflect.DeepEqual(got, []int{1}) {
		t.Fatalf("dev empty list → %v, want [1]", got)
	}
}

func TestResolveServerIds_DevExplicit_PassThrough(t *testing.T) {
	got := resolveServerIds([]int{2, 3}, true, true)
	if !reflect.DeepEqual(got, []int{2, 3}) {
		t.Fatalf("dev explicit → %v, want [2 3]", got)
	}
}

func TestResolveServerIds_ProdExplicit_PassThrough(t *testing.T) {
	got := resolveServerIds([]int{5, 6, 7}, true, false)
	if !reflect.DeepEqual(got, []int{5, 6, 7}) {
		t.Fatalf("prod explicit → %v, want [5 6 7]", got)
	}
}

func TestResolveServerIds_ProdMissing_Panic(t *testing.T) {
	defer func() {
		if r := recover(); r == nil {
			t.Fatal("prod missing must panic — silent broadcast drop")
		}
	}()
	_ = resolveServerIds(nil, false, false)
}

func TestResolveServerIds_ProdEmptyList_Panic(t *testing.T) {
	// `serverIds: []` 도 prod 에서 panic — operator 가 의도적으로 빈 리스트를
	// 설정하는 합법적 경우 없음 (broadcast 안 받는 pushd 는 운영상 무의미).
	defer func() {
		if r := recover(); r == nil {
			t.Fatal("prod empty list must panic — silent broadcast drop")
		}
	}()
	_ = resolveServerIds([]int{}, true, false)
}
