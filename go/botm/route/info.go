package route

import (
	"fmt"
	"fs1/botm/genv"
	"fs1/botm/man"
	"fs1/common/container"
	"fs1/common/num"
	"fs1/proto/botco"
	"fs1/proto/botm2v"
	"fs1/proto/botv2m"
	"fs1/proto/c2l"
	"math"
	"net/http"

	"github.com/gin-gonic/gin"
)

func handleGetStartFlags(c *gin.Context) {
	packet := &botv2m.FGetStartFlags{}
	if err := c.ShouldBindJSON(packet); err != nil {
		sendErr(c, fmt.Errorf("cannot bind json: %w", err))
		return
	}

	out := &botm2v.FGetStartFlags{
		Flags: *genv.NewStartFlags(),
	}

	c.JSON(http.StatusOK, out)
}

func handleListBots(c *gin.Context) {
	packet := &botv2m.FListBots{}
	if err := c.ShouldBindJSON(packet); err != nil {
		sendErr(c, fmt.Errorf("cannot bind json: %w", err))
		return
	}

	bots := gBotMan.ListBots()
	states := make([]botco.FBotStateCount, genv.MaxState)
	for i := range states {
		states[i].State = genv.EBotState(i).String()
	}

	for i := range bots {
		states[bots[i].State].Count++
	}

	protoBots := container.TransformSlice(bots, func(v1 *man.FBotListEntry) botco.FBotSummary {
		var state string
		if v1.State == genv.StateError {
			state = fmt.Sprintf("%v: %v", v1.State, v1.Err)
		} else {
			state = v1.State.String()
		}
		var lastPacketError string
		if v1.LastPacket.Err != nil {
			lastPacketError = v1.LastPacket.Err.Error()
		}

		return botco.FBotSummary{
			Name:      v1.Name,
			AccountId: v1.AccountId,
			SessionId: v1.SessionId,
			State:     state,
			LastPacket: botco.FPacket{
				Name:       v1.LastPacket.Packet.String(),
				TimeUs:     v1.LastPacket.ReqTime.Unix(),
				LatencySec: v1.LastPacket.LatencySec,
				Error:      lastPacketError,
			},
		}
	})

	out := &botm2v.FListBots{
		Bots:   protoBots,
		States: states,
	}

	c.JSON(http.StatusOK, out)
}

func handleListPackets(c *gin.Context) {
	packet := &botv2m.FListPackets{}
	if err := c.ShouldBindJSON(packet); err != nil {
		sendErr(c, fmt.Errorf("cannot bind json: %w", err))
		return
	}

	srcPackets := gBotMan.ListPackets()
	dstPackets := make([]botco.FPacketStat, len(srcPackets))

	for i := range srcPackets {
		src := srcPackets[i]
		dst := &dstPackets[i]
		dst.Name = c2l.EC2lType(i).String()
		calcStats(src, dst)
	}

	out := &botm2v.FListPackets{
		Packets: dstPackets,
	}

	c.JSON(http.StatusOK, out)
}

func handleGetBot(c *gin.Context) {
	packet := &botv2m.FGetBot{}
	if err := c.ShouldBindJSON(packet); err != nil {
		sendErr(c, fmt.Errorf("cannot bind json: %w", err))
		return
	}

	bot := gBotMan.GetBot(int(packet.Index))
	if bot == nil {
		sendErr(c, fmt.Errorf("bot not found"))
		return
	}

	protoHistory := container.TransformSlice(bot.PacketHistory,
		func(v1 *genv.FPacketStat) botco.FPacket {
			errStr := ""
			if v1.Err != nil {
				errStr = v1.Err.Error()
			}
			return botco.FPacket{
				Name:       v1.Packet.String(),
				TimeUs:     v1.ReqTime.Unix(),
				LatencySec: v1.LatencySec,
				Error:      errStr,
			}
		})

	out := &botm2v.FGetBot{
		Index:         packet.Index,
		Name:          bot.Name,
		HeroLv:        int32(bot.HeroLv),
		Adv:           bot.Adv,
		PacketHistory: protoHistory,
	}

	c.JSON(http.StatusOK, out)
}

func calcStats(src []float64, dst *botco.FPacketStat) {
	count := 0
	sum := 0.0
	minV := math.MaxFloat64
	minIndex := -1
	maxV := -1.0
	maxIndex := -1

	validNums := make([]float64, 0, len(src))

	for i, v := range src {
		if v == 0 {
			continue
		}

		if v < minV {
			minV = v
			minIndex = i
		}

		if v > maxV {
			maxV = v
			maxIndex = i
		}

		validNums = append(validNums, v)
		sum += v
		count++
	}

	dst.Count = int32(count)

	if count != 0 {
		dst.AvgSec = sum / float64(count)
		dst.MedSec = num.Median(validNums)
		dst.MinSec = minV
		dst.MinBot = int32(minIndex)
		dst.MaxSec = maxV
		dst.MaxBot = int32(maxIndex)
	}
}
