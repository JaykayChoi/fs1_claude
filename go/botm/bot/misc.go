package bot

import (
	"fmt"
	"fs1/botm/gconf"
	"fs1/botm/genv"
	"fs1/botm/kaiju"
	"fs1/cms"
	"fs1/common/num"
	"fs1/proto/botco"
	"fs1/proto/c2l"
)

type FError struct {
	err     error
	isFatal bool
}

func newFatalError(err error) *FError {
	return &FError{err: err, isFatal: true}
}

func newNonFatalError(err error) *FError {
	return &FError{err: err, isFatal: false}
}

func (this *FError) Error() string {
	if this.isFatal {
		return fmt.Sprintf("fatal: %v", this.err)
	} else {
		return fmt.Sprintf("non-fatal: %v", this.err)
	}
}

func (this *FBot) OnReqStat(req *kaiju.FReqStat) {
	if req.Packet == c2l.C2lPing {
		this.onPingStat(req)
		if this.pingReportCounter != 0 {
			this.pingReportCounter--
			return
		}
		this.pingReportCounter = gconf.PingReportSkipCount
	}

	var stat *genv.FPacketStat

	if req.Err == nil {
		stat = &genv.FPacketStat{
			Packet:     req.Packet,
			ReqTime:    req.ReqTime,
			LatencySec: req.Latency.Seconds(),
		}

	} else {
		stat = &genv.FPacketStat{
			Packet:  req.Packet,
			ReqTime: req.ReqTime,
			Err:     req.Err,
		}
	}

	genv.GMan.UpdatePacketReport(this.index, stat)
	this.packetHistory.Enqueue(stat)
}

func (this *FBot) getDetail() *genv.FBotDetail {
	myAdv := this.kj.GetAdv()
	var stageNo cms.FAdvStageNo
	if myAdv.CurrentStageRow != nil {
		stageNo = myAdv.CurrentStageRow.No
	}

	return &genv.FBotDetail{
		Index:  this.index,
		Name:   this.name,
		HeroLv: this.kj.HeroLv(),
		Adv: botco.FAdvStatus{
			Difficulty: int32(myAdv.Difficulty),
			StageNo:    stageNo,
		},
		PacketHistory: this.packetHistory.GetData(),
	}
}

func (this *FBot) onPingStat(req *kaiju.FReqStat) {
	if req.Err != nil {
		return
	}

	this.pingStats.Enqueue(req.Latency.Seconds())
	data := this.pingStats.GetData()
	median := num.Median(data)

	this.debug("Ping", "Median", median, "Time", req.ReqTime, "Latency", req.Latency)
}
