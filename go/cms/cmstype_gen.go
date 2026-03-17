package cms

import (
	"fmt"
)

// item
type FItemNo int32

const ItemNoInvalid FItemNo = 0

func (this FItemNo) String() string {
	return fmt.Sprintf("%v", int32(this))
}

func (this FItemNo) IsInvalid() bool {
	return this == ItemNoInvalid
}

func (this FItemNo) MarshalJSON() ([]byte, error) {
	return intMarshalJSON(int64(this))
}

func (this *FItemNo) UnmarshalJSON(data []byte) error {
	n, err := intUnmarshalJSON(data, 32)
	*this = FItemNo(n)
	return err
}

// item_box
type FItemBoxNo int32

const ItemBoxNoInvalid FItemBoxNo = 0

func (this FItemBoxNo) String() string {
	return fmt.Sprintf("%v", int32(this))
}

func (this FItemBoxNo) IsInvalid() bool {
	return this == ItemBoxNoInvalid
}

func (this FItemBoxNo) MarshalJSON() ([]byte, error) {
	return intMarshalJSON(int64(this))
}

func (this *FItemBoxNo) UnmarshalJSON(data []byte) error {
	n, err := intUnmarshalJSON(data, 32)
	*this = FItemBoxNo(n)
	return err
}
