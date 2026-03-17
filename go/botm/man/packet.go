package man

import (
	"fs1/botm/genv"
	"fs1/proto/c2l"
	"slices"
	"time"
)

type fLastPacket struct {
	packet c2l.EC2lType
	err    error
}

type fPacketReport struct {
	entries     []*fPacketReportEntry // for every packet
	lastPackets []*fLastPacket        // for every bot
}

type fPacketReportEntry struct {
	reqTimes  []time.Time
	latencies []float64
}

func (this *FManager) UpdatePacketReport(index int, stat *genv.FPacketStat) {
	this.mu.Lock()
	defer this.mu.Unlock()
	this.packetReport.update(index, stat)
}

// [packet][bot]
func (this *FManager) ListPackets() [][]float64 {
	this.mu.RLock()
	defer this.mu.RUnlock()

	if this.bots == nil {
		return nil
	}

	return this.packetReport.getLatencies()
}

func (this *fPacketReport) update(index int, stat *genv.FPacketStat) {
	dst := this.entries[stat.Packet]
	dst.reqTimes[index] = stat.ReqTime
	dst.latencies[index] = stat.LatencySec
	this.lastPackets[index].packet = stat.Packet
	this.lastPackets[index].err = stat.Err
}

func (this *fPacketReport) loadLastPacket(index int, last *genv.FPacketStat) {
	packet := this.lastPackets[index].packet
	entry := this.entries[packet]
	last.Packet = packet
	last.ReqTime = entry.reqTimes[index]
	last.LatencySec = entry.latencies[index]
	last.Err = this.lastPackets[index].err
}

func (this *fPacketReport) getLatencies() [][]float64 {
	out := make([][]float64, int(c2l.C2lMax))
	for i := 0; i < int(c2l.C2lMax); i++ {
		out[i] = slices.Clone(this.entries[i].latencies)
	}

	return out
}

func newPacketReport(count int) *fPacketReport {
	report := &fPacketReport{
		entries:     make([]*fPacketReportEntry, c2l.C2lMax),
		lastPackets: make([]*fLastPacket, count),
	}

	for i := 0; i < int(c2l.C2lMax); i++ {
		report.entries[i] = &fPacketReportEntry{
			reqTimes:  make([]time.Time, count),
			latencies: make([]float64, count),
		}
	}

	for i := 0; i < count; i++ {
		report.lastPackets[i] = &fLastPacket{}
	}

	return report
}
