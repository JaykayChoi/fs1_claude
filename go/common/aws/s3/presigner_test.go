package aws_s3

import (
	"testing"
	"time"

	"github.com/stretchr/testify/assert"
)

func TestPresignedURL(t *testing.T) {
	// Create an S3 client. This is an AWS INTEGRATION test — on a machine without AWS
	// credentials/region (a dev box, CI without AWS env) client creation fails, which is
	// an environment gap, not a code defect: skip instead of failing the suite.
	s3Client, err := newS3Client("default")
	if err != nil {
		t.Skipf("skipping: AWS S3 client unavailable in this environment (%v)", err)
	}

	presigner := newPresigner(s3Client)
	if presigner == nil {
		t.Fatalf("unable to create presigner")
	}

	bucket := "fs1-dev-player-settings"
	objectKey := "test-object"
	lifetimeSecs := int64(15 * time.Minute / time.Second)

	// read url
	url, err := presigner.GetObject(bucket, objectKey, lifetimeSecs)
	if err != nil {
		t.Fatalf("failed to get presigned URL: %v", err)
	}
	assert.NotEmpty(t, url, "presigned URL should not be empty")
	t.Logf("Presigned URL: %s", url)

	// write url
	url, err = presigner.PutObject(bucket, objectKey, lifetimeSecs)
	if err != nil {
		t.Fatalf("failed to get presigned URL: %v", err)
	}
	assert.NotEmpty(t, url, "presigned URL should not be empty")
	t.Logf("Presigned URL: %s", url)

	// delete url
	url, err = presigner.DeleteObject(bucket, objectKey, lifetimeSecs)
	if err != nil {
		t.Fatalf("failed to get presigned URL: %v", err)
	}
	assert.NotEmpty(t, url, "presigned URL should not be empty")
	t.Logf("Presigned URL: %s", url)
}
