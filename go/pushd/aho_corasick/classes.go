package aho_corasick

import (
	"math"
)

type byteClassRepresentatives struct {
	classes   *byteClasses // 바이트 클래스 정보입니다.
	bbyte     int          // 현재 바이트 인덱스를 추적합니다.
	lastClass *byte        // 마지막으로 반환된 클래스입니다.
}

// 현재 바이트 인덱스에서 시작하여, 클래스가 변경될 때마다 새로운 바이트를 반환합니다.
// 클래스가 변경되지 않으면 계속 진행합니다. 더 이상 클래스가 없으면 nil을 반환합니다.
func (b *byteClassRepresentatives) next() *byte {
	for b.bbyte < 256 {
		bbyte := byte(b.bbyte)
		class := b.classes.bytes[bbyte]
		b.bbyte += 1

		if b.lastClass == nil || *b.lastClass != class {
			c := class
			b.lastClass = &c
			return &bbyte
		}
	}
	return nil
}

// 이 슬라이스는 각 바이트 값(0-255)이 특정 클래스에 속하는지를 나타내는 데 사용됩니다.
type byteClassBuilder []bool

func (b byteClassBuilder) setRange(start, end byte) {
	if start > 0 {
		b[int(start)-1] = true
	}
	b[int(end)] = true
}

func (b byteClassBuilder) build() byteClasses {
	var classes byteClasses
	var class byte // 초기값 0x00
	i := 0
	for {
		classes.bytes[byte(i)] = class
		if i >= 255 {
			break
		}
		if b[i] {
			if class+1 > math.MaxUint8 {
				panic("shit happens")
			}
			class += 1
		}
		i += 1
	}
	return classes
}

func newByteClassBuilder() byteClassBuilder {
	return make([]bool, 256)
}

// 256개의 byte 값을 가지는 배열 bytes를 포함합니다.
type byteClasses struct {
	bytes [256]byte
}

// 모든 바이트 값(0에서 255까지)을 각각 자신의 값으로 설정한 byteClasses 구조체를 생성합니다.
func singletons() byteClasses {
	var bc byteClasses
	for i := range bc.bytes {
		bc.bytes[i] = byte(i)
	}
	return bc
}

// singleton일 경우:
//
//	배열의 마지막 요소(b.bytes[255])는 최대값(255)을 포함하므로, 여기에 +1을 해서 실제 알파벳의 길이를 구합니다.
//
// 아닐 경우:
//
//	build() 함수에서 설정한 마지막 슬롯의 값에 1을 더해 반환.
//	모는 알파벳이 사용되지 않은 경우에는 실제로 사용된 알파벳수보다 큰 값을 반환한다.
func (b byteClasses) alphabetLen() int {
	return int(b.bytes[255]) + 1
}

// Checks if all bytes are in their individual classes.
func (b byteClasses) isSingleton() bool {
	return b.alphabetLen() == 256
}
