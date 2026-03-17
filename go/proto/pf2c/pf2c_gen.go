package pf2c

import (
	"strconv"
)

var ProtocolVersion int32 = 1

type IPacket interface {
	PacketType() EPf2cType
}

type EPf2cType int32

const (
	Pf2cRead   EPf2cType = 0
	Pf2cWrite  EPf2cType = 1
	Pf2cDelete EPf2cType = 2
)

const Pf2cMax EPf2cType = 3

var gPf2cNames = [...]string{
	"Read",
	"Write",
	"Delete",
}

func (this EPf2cType) String() string {
	if this >= 0 && this < Pf2cMax {
		return gPf2cNames[this]
	}
	return "EPf2cType(" + strconv.FormatInt(int64(this), 10) + ")"
}

type FRead struct {
	Preference        string
	LastModifiedInSec int64
}

func (this *FRead) PacketType() EPf2cType {
	return Pf2cRead
}

type FWrite struct {
	LastModifiedInSec int64
}

func (this *FWrite) PacketType() EPf2cType {
	return Pf2cWrite
}

type FDelete struct {
}

func (this *FDelete) PacketType() EPf2cType {
	return Pf2cDelete
}
