package e2g

import (
	"fs1/proto/co"
)

var ProtocolVersion int32 = 1

type FVersionStatus struct {
	BucketName  string
	ObjectKey   string
	VersionInfo co.FVersionInfo
}

type FMaintenanceStatus struct {
	BucketName             string
	ObjectKey              string
	ScheduledOn            bool
	ScheduledStartCron     string
	ScheduledDurationInMin int32
	TemporaryStart         int64
	TemporaryEnd           int64
}
