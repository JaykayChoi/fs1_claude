package cms

import (
	"fmt"
)

// account
type FAccountId uint32

const AccountIdInvalid FAccountId = 0

func (this FAccountId) String() string {
	return fmt.Sprintf("%v", uint32(this))
}

func (this FAccountId) IsInvalid() bool {
	return this == AccountIdInvalid
}

func (this FAccountId) MarshalJSON() ([]byte, error) {
	return uintMarshalJSON(uint64(this))
}

func (this *FAccountId) UnmarshalJSON(data []byte) error {
	n, err := uintUnmarshalJSON(data, 32)
	*this = FAccountId(n)
	return err
}

// user
type FUserId uint32

const UserIdInvalid FUserId = 0

func (this FUserId) String() string {
	return fmt.Sprintf("%v", uint32(this))
}

func (this FUserId) IsInvalid() bool {
	return this == UserIdInvalid
}

func (this FUserId) MarshalJSON() ([]byte, error) {
	return uintMarshalJSON(uint64(this))
}

func (this *FUserId) UnmarshalJSON(data []byte) error {
	n, err := uintUnmarshalJSON(data, 32)
	*this = FUserId(n)
	return err
}

// item
type FItemId uint64

const ItemIdInvalid FItemId = 0

func (this FItemId) String() string {
	return fmt.Sprintf("%v", uint64(this))
}

func (this FItemId) IsInvalid() bool {
	return this == ItemIdInvalid
}

func (this FItemId) MarshalJSON() ([]byte, error) {
	return uintMarshalJSON(uint64(this))
}

func (this *FItemId) UnmarshalJSON(data []byte) error {
	n, err := uintUnmarshalJSON(data, 64)
	*this = FItemId(n)
	return err
}

// hero
type FHeroId uint32

const HeroIdInvalid FHeroId = 0

func (this FHeroId) String() string {
	return fmt.Sprintf("%v", uint32(this))
}

func (this FHeroId) IsInvalid() bool {
	return this == HeroIdInvalid
}

func (this FHeroId) MarshalJSON() ([]byte, error) {
	return uintMarshalJSON(uint64(this))
}

func (this *FHeroId) UnmarshalJSON(data []byte) error {
	n, err := uintUnmarshalJSON(data, 32)
	*this = FHeroId(n)
	return err
}

// channel
type FChannelId uint64

const ChannelIdInvalid FChannelId = 0

func (this FChannelId) String() string {
	return fmt.Sprintf("%v", uint64(this))
}

func (this FChannelId) IsInvalid() bool {
	return this == ChannelIdInvalid
}

func (this FChannelId) MarshalJSON() ([]byte, error) {
	return uintMarshalJSON(uint64(this))
}

func (this *FChannelId) UnmarshalJSON(data []byte) error {
	n, err := uintUnmarshalJSON(data, 64)
	*this = FChannelId(n)
	return err
}

// server
type FServerId uint32

const ServerIdInvalid FServerId = 0

func (this FServerId) String() string {
	return fmt.Sprintf("%v", uint32(this))
}

func (this FServerId) IsInvalid() bool {
	return this == ServerIdInvalid
}

func (this FServerId) MarshalJSON() ([]byte, error) {
	return uintMarshalJSON(uint64(this))
}

func (this *FServerId) UnmarshalJSON(data []byte) error {
	n, err := uintUnmarshalJSON(data, 32)
	*this = FServerId(n)
	return err
}

// cluster
type FClusterId uint32

const ClusterIdInvalid FClusterId = 0

func (this FClusterId) String() string {
	return fmt.Sprintf("%v", uint32(this))
}

func (this FClusterId) IsInvalid() bool {
	return this == ClusterIdInvalid
}

func (this FClusterId) MarshalJSON() ([]byte, error) {
	return uintMarshalJSON(uint64(this))
}

func (this *FClusterId) UnmarshalJSON(data []byte) error {
	n, err := uintUnmarshalJSON(data, 32)
	*this = FClusterId(n)
	return err
}

// i64
type FI64Id int64

const I64IdInvalid FI64Id = 0

func (this FI64Id) String() string {
	return fmt.Sprintf("%v", int64(this))
}

func (this FI64Id) IsInvalid() bool {
	return this == I64IdInvalid
}

func (this FI64Id) MarshalJSON() ([]byte, error) {
	return intMarshalJSON(int64(this))
}

func (this *FI64Id) UnmarshalJSON(data []byte) error {
	n, err := intUnmarshalJSON(data, 64)
	*this = FI64Id(n)
	return err
}

// ui64
type FUi64Id uint64

const Ui64IdInvalid FUi64Id = 0

func (this FUi64Id) String() string {
	return fmt.Sprintf("%v", uint64(this))
}

func (this FUi64Id) IsInvalid() bool {
	return this == Ui64IdInvalid
}

func (this FUi64Id) MarshalJSON() ([]byte, error) {
	return uintMarshalJSON(uint64(this))
}

func (this *FUi64Id) UnmarshalJSON(data []byte) error {
	n, err := uintUnmarshalJSON(data, 64)
	*this = FUi64Id(n)
	return err
}

// mail
type FMailId uint64

const MailIdInvalid FMailId = 0

func (this FMailId) String() string {
	return fmt.Sprintf("%v", uint64(this))
}

func (this FMailId) IsInvalid() bool {
	return this == MailIdInvalid
}

func (this FMailId) MarshalJSON() ([]byte, error) {
	return uintMarshalJSON(uint64(this))
}

func (this *FMailId) UnmarshalJSON(data []byte) error {
	n, err := uintUnmarshalJSON(data, 64)
	*this = FMailId(n)
	return err
}

// pvp_info
type FPvpInfoId uint32

const PvpInfoIdInvalid FPvpInfoId = 0

func (this FPvpInfoId) String() string {
	return fmt.Sprintf("%v", uint32(this))
}

func (this FPvpInfoId) IsInvalid() bool {
	return this == PvpInfoIdInvalid
}

func (this FPvpInfoId) MarshalJSON() ([]byte, error) {
	return uintMarshalJSON(uint64(this))
}

func (this *FPvpInfoId) UnmarshalJSON(data []byte) error {
	n, err := uintUnmarshalJSON(data, 32)
	*this = FPvpInfoId(n)
	return err
}

// guild
type FGuildId uint32

const GuildIdInvalid FGuildId = 0

func (this FGuildId) String() string {
	return fmt.Sprintf("%v", uint32(this))
}

func (this FGuildId) IsInvalid() bool {
	return this == GuildIdInvalid
}

func (this FGuildId) MarshalJSON() ([]byte, error) {
	return uintMarshalJSON(uint64(this))
}

func (this *FGuildId) UnmarshalJSON(data []byte) error {
	n, err := uintUnmarshalJSON(data, 32)
	*this = FGuildId(n)
	return err
}
