package kaiju

import (
	"encoding/json"
	"fmt"
	"fs1/common/container"
	"fs1/common/timeop"
	"fs1/lobbyd/genv"
	"fs1/lobbyd/wdb"
	"fs1/lobbyd/world/witem"
	"fs1/proto/co"
	"fs1/proto/l2c"
	"slices"
	"strconv"
	"time"
)

func (this *FKaiju) onLogin() (l2c.IPacket, error) {
	packet := &l2c.FLogin{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
	}

	if sessionId, err := strconv.ParseUint(packet.SessionId, 10, 64); err != nil {
		return nil, err
	} else {
		this.sessionId = sessionId
	}

	this.header[gHeaderSessionIdKey] = packet.SessionId

	this.accountId = packet.AccountId
	this.userId = packet.UserId
	this.email = packet.Email
	this.accessToken = packet.AccessToken
	this.isAccountCreated = packet.Created

	this.store = genv.NewStore()
	this.store.User = &genv.FUser{
		Name:                    packet.Nickname,
		NameChangeCount:         int(packet.NicknameChangeCount),
		HomesteadExpansionCount: int(packet.HomesteadExpansionCount),
		IsPrologueSeen:          packet.IsPrologueSeen,
	}

	this.cfgSessionTimeout = time.Duration(packet.SessionTimeoutSec) * time.Second
	this.loginTime = timeop.UnixSecNow()

	if packet.TimeZoneUtcOffsetInSec != gTimeZoneUtcOffsetInSec {
		return nil, fmt.Errorf("TimeZoneUtcOffset mismatch: %d != %d",
			packet.TimeZoneUtcOffsetInSec, gTimeZoneUtcOffsetInSec)
	}

	return packet, nil
}

func (this *FKaiju) onPong() (l2c.IPacket, error) {
	packet := &l2c.FPong{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
	}

	// Use the locally-recorded send time stamped by Ping() instead of the
	// removed Pong.ClientUnixSec echo. Latency is precise to the local
	// monotonic-ish clock (time.Now resolution), unaffected by the
	// server-side second-precision ServerUnixSec.
	pingTime := this.lastPingSentTime

	this.lastPingStat = &FPingStat{
		PingTime:       pingTime,
		Latency:        time.Since(pingTime),
		ServerPongTime: time.Unix(int64(packet.ServerUnixSec), 0),
	}

	return packet, nil
}

func (this *FKaiju) onVerifySession() (l2c.IPacket, error) {
	packet := &l2c.FVerify{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
	}

	this.lastVerified = packet

	return packet, nil
}

func (this *FKaiju) onLogout() (l2c.IPacket, error) {
	packet := &l2c.FLogout{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
	}

	delete(this.header, gHeaderSessionIdKey)

	this.store = nil
	this.lastVerified = nil

	return packet, nil
}

func (this *FKaiju) onDeleteAccount() (l2c.IPacket, error) {
	packet := &l2c.FDeleteAccount{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
	}

	delete(this.header, gHeaderSessionIdKey)

	this.store = nil
	this.lastVerified = nil

	return packet, nil
}

func (this *FKaiju) onRegisterNickname() (l2c.IPacket, error) {
	packet := &l2c.FRegisterNickname{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
	}

	this.store.User.Name = packet.Nickname

	return packet, nil
}

func (this *FKaiju) onItemStatus() (l2c.IPacket, error) {
	packet := &l2c.FItemStatus{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
	}

	dbItems := container.TransformSlice(packet.Items, func(v1 co.FItem) *wdb.FItem {
		return &wdb.FItem{
			Id:     v1.Id,
			No:     v1.No,
			Amount: int(v1.Amount),
			Lv:     int(v1.Lv),
			Opt:    v1.Opt,
		}
	})

	slices.SortFunc(dbItems, func(a, b *wdb.FItem) int {
		return int(a.No - b.No)
	})

	this.store.Inven = witem.LoadInventoryFromDbItems(this.userId, dbItems)

	for _, itemNo := range packet.DpTransformedItems {
		this.store.Inven.DpTransformedItems[itemNo] = true
	}

	return packet, nil
}

