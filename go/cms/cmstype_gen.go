package cms

import (
	"fmt"
)

// default_facility
type FDefaultFacilityNo int32

const DefaultFacilityNoInvalid FDefaultFacilityNo = 0

func (this FDefaultFacilityNo) String() string {
	return fmt.Sprintf("%v", int32(this))
}

func (this FDefaultFacilityNo) IsInvalid() bool {
	return this == DefaultFacilityNoInvalid
}

func (this FDefaultFacilityNo) MarshalJSON() ([]byte, error) {
	return intMarshalJSON(int64(this))
}

func (this *FDefaultFacilityNo) UnmarshalJSON(data []byte) error {
	n, err := intUnmarshalJSON(data, 32)
	*this = FDefaultFacilityNo(n)
	return err
}

// default_item
type FDefaultItemNo int32

const DefaultItemNoInvalid FDefaultItemNo = 0

func (this FDefaultItemNo) String() string {
	return fmt.Sprintf("%v", int32(this))
}

func (this FDefaultItemNo) IsInvalid() bool {
	return this == DefaultItemNoInvalid
}

func (this FDefaultItemNo) MarshalJSON() ([]byte, error) {
	return intMarshalJSON(int64(this))
}

func (this *FDefaultItemNo) UnmarshalJSON(data []byte) error {
	n, err := intUnmarshalJSON(data, 32)
	*this = FDefaultItemNo(n)
	return err
}

// facility
type FFacilityNo int32

const FacilityNoInvalid FFacilityNo = 0

func (this FFacilityNo) String() string {
	return fmt.Sprintf("%v", int32(this))
}

func (this FFacilityNo) IsInvalid() bool {
	return this == FacilityNoInvalid
}

func (this FFacilityNo) MarshalJSON() ([]byte, error) {
	return intMarshalJSON(int64(this))
}

func (this *FFacilityNo) UnmarshalJSON(data []byte) error {
	n, err := intUnmarshalJSON(data, 32)
	*this = FFacilityNo(n)
	return err
}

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
