package selector

import (
	"fmt"
	"strconv"
	"strings"
)

type FAppVersion struct {
	Major int
	Minor int
	Tiny  int
}

func NewAppVersion(major int, minor int, tiny int) *FAppVersion {
	return &FAppVersion{
		Major: major,
		Minor: minor,
		Tiny:  tiny,
	}
}

// 인코딩 함수: FAppVersion을 문자열로 변환
func (v FAppVersion) Encode() string {
	return fmt.Sprintf("%d.%d.%d", v.Major, v.Minor, v.Tiny)
}

// 디코딩 함수: 문자열을 FAppVersion으로 변환
func DecodeAppVersion(s string) (FAppVersion, error) {
	parts := strings.Split(s, ".")
	if len(parts) != 3 {
		return FAppVersion{}, fmt.Errorf("invalid version format")
	}

	major, err := strconv.Atoi(parts[0])
	if err != nil {
		return FAppVersion{}, err
	}

	minor, err := strconv.Atoi(parts[1])
	if err != nil {
		return FAppVersion{}, err
	}

	tiny, err := strconv.Atoi(parts[2])
	if err != nil {
		return FAppVersion{}, err
	}

	return FAppVersion{Major: major, Minor: minor, Tiny: tiny}, nil
}

// 버전 비교 함수
func (v1 FAppVersion) LessThan(v2 FAppVersion) bool {
	if v1.Major < v2.Major {
		return true
	}
	if v1.Major > v2.Major {
		return false
	}
	if v1.Minor < v2.Minor {
		return true
	}
	if v1.Minor > v2.Minor {
		return false
	}

	return v1.Tiny < v2.Tiny
}

func (v1 FAppVersion) IsMatchingVersion(v2 FAppVersion) bool {
	if v1.Major != v2.Major {
		return false
	}
	if v1.Minor != v2.Minor {
		return false
	}
	return v1.Tiny == v2.Tiny
}
