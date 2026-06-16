package kaiju

import (
	"encoding/json"

	"fs1/cms"
	"fs1/lobbyd/genv"
	"fs1/proto/c2l"
	"fs1/proto/co"
	"fs1/proto/l2c"
)

// track handlers — walking-skeleton 의 PostLoginGameStateLoader.cs 와 1:1.
// mail.go / facility.go 패턴 동일. 봇 스토어는 genv.FTrack 을 그대로 미러링한다.

func (this *FKaiju) ReqTrackStatus() {
	this.request("/secure/track/status", &c2l.FTrackStatus{}, this.onTrackStatus)
}

func (this *FKaiju) onTrackStatus() (l2c.IPacket, error) {
	packet := &l2c.FTrackStatus{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
	}

	if this.store.Track == nil {
		this.store.Track = genv.NewTrack()
	}

	// clear old data — status 응답은 전체 스냅샷
	this.store.Track.PlayTracks = make(map[string]int32)

	fromProtoPlayTracks(packet.PlayTracks, this.store.Track)
	fromProtoMainQuest(packet.MainQuest, this.store.Track)

	return packet, nil
}

func (this *FKaiju) ReqCheatMainQuestGoTo(mainQuestNo cms.FMainQuestNo) {
	packet := &c2l.FCheatMainQuestGoTo{
		MainQuestNo: mainQuestNo,
	}
	this.request("/secure/cheat/mainQuestGoTo", packet, this.onCheatMainQuestGoTo)
}

func (this *FKaiju) onCheatMainQuestGoTo() (l2c.IPacket, error) {
	packet := &l2c.FCheatMainQuestGoTo{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
	}

	// 서버 cheat 핸들러의 메모리 갱신과 동일하게 미러링 (rewarded=false 점프 + state 파생)
	if this.store.Track != nil {
		this.store.Track.MainQuest.Row = cms.MainQuest[packet.NewMainQuestNo]
		this.store.Track.MainQuest.Count = 0
		this.store.Track.MainQuest.Rewarded = false
		this.store.Track.MainQuest.State = genv.DeriveMainQuestState(
			this.store.Track.MainQuest.Row)
	}

	return packet, nil
}

// 메인 퀘스트 수락(ready → in_progress). 멱등 — 서버는 이미 in_progress 면 no-op 성공.
func (this *FKaiju) ReqTrackMainQuestAccept() {
	this.request("/secure/track/mainquest/accept", &c2l.FTrackMainQuestAccept{},
		this.onTrackMainQuestAccept)
}

func (this *FKaiju) onTrackMainQuestAccept() (l2c.IPacket, error) {
	packet := &l2c.FTrackMainQuestAccept{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
	}

	// 응답은 accept 후 메인 퀘스트 전체 스냅샷 — 그대로 미러링
	if this.store.Track != nil {
		fromProtoMainQuest(packet.MainQuest, this.store.Track)
	}

	return packet, nil
}

func (this *FKaiju) ReqTrackMainQuestReward() {
	this.request("/secure/track/mainquest/reward", &c2l.FTrackMainQuestReward{},
		this.onTrackMainQuestReward)
}

func (this *FKaiju) onTrackMainQuestReward() (l2c.IPacket, error) {
	packet := &l2c.FTrackMainQuestReward{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
	}

	// 서버 RewardMainQuest 메모리 갱신 미러: rewarded=true 는 마지막 퀘스트(머무름),
	// false 는 다음 퀘스트로 진행(+ 응답 State 로 새 퀘스트의 연출 게이트 미러)
	if this.store.Track != nil {
		if packet.Rewarded {
			this.store.Track.MainQuest.Rewarded = true
		} else {
			this.store.Track.MainQuest.Row = cms.MainQuest[packet.NewMainQuestNo]
			this.store.Track.MainQuest.Count = 0
			this.store.Track.MainQuest.State = packet.State
		}
	}

	// 보상 아이템은 응답의 ItemDiff 로 전달되지만 봇 인벤토리 반영은 다음
	// item/status 호출로 갱신한다 (테스트는 상태 재조회로 검증)

	return packet, nil
}

// 메인 퀘스트 완료(auto-finish) — 보상 없이 다음 퀘스트로 전진(reward 의 대체).
func (this *FKaiju) ReqTrackMainQuestComplete() {
	this.request("/secure/track/mainquest/complete", &c2l.FTrackMainQuestComplete{},
		this.onTrackMainQuestComplete)
}

func (this *FKaiju) onTrackMainQuestComplete() (l2c.IPacket, error) {
	packet := &l2c.FTrackMainQuestComplete{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
	}

	// 서버 complete 메모리 갱신 미러 (reward 와 동일, 보상 아이템만 없음):
	// rewarded=true 는 마지막 퀘스트(머무름), false 는 다음 퀘스트로 진행.
	if this.store.Track != nil {
		if packet.Rewarded {
			this.store.Track.MainQuest.Rewarded = true
		} else {
			this.store.Track.MainQuest.Row = cms.MainQuest[packet.NewMainQuestNo]
			this.store.Track.MainQuest.Count = 0
			this.store.Track.MainQuest.State = packet.State
		}
	}

	return packet, nil
}

func fromProtoPlayTracks(src []co.FPlayTrack, myTrack *genv.FTrack) {
	for i := range src {
		myTrack.PlayTracks[src[i].Key] = src[i].Value
	}
}

func fromProtoMainQuest(src co.FMainQuest, myTrack *genv.FTrack) {
	myTrack.MainQuest.Row = cms.MainQuest[src.No]
	myTrack.MainQuest.Count = int(src.Count)
	myTrack.MainQuest.Rewarded = src.Rewarded
	myTrack.MainQuest.State = src.State
}
