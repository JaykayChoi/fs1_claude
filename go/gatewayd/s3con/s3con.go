package s3con

import (
	aws_s3 "fs1/common/aws/s3"
	"fs1/gatewayd/gconf"
)

var gS3ClientEx *aws_s3.FS3ClientEx

func GetS3Connection() *aws_s3.FS3ClientEx {
	if gS3ClientEx == nil {
		gS3ClientEx = aws_s3.CreateS3Client(gconf.S3Config.Profile, gconf.S3Config.BucketName)
	}
	return gS3ClientEx
}
