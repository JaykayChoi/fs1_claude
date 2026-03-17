package ps

import (
	"fs1/proto/botco"

	"github.com/shirou/gopsutil/v4/cpu"
	"github.com/shirou/gopsutil/v4/host"
)

func GetServerInfo() *botco.FServer {
	cinfo, _ := cpu.Info()
	hinfo, _ := host.Info()

	return &botco.FServer{
		Hostname: hinfo.Hostname,
		Platform: hinfo.Platform,
		Arch:     hinfo.KernelArch,
		CpuInfo: botco.FCpuInfo{
			Vender:        cinfo[0].VendorID,
			Family:        cinfo[0].Family,
			Model:         cinfo[0].Model,
			PhysicalCores: CountPhysicalCores(),
			LogicalCores:  CountLogicalCores(),
			Mhz:           float32(cinfo[0].Mhz),
		},
	}
}

func CountLogicalCores() int32 {
	count, _ := cpu.Counts(true)
	return int32(count)
}

func CountPhysicalCores() int32 {
	count, _ := cpu.Counts(false)
	return int32(count)
}
