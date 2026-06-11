package aws_s3

import (
	"context"
	"fmt"
	"fs1/common/zapper"
	"time"

	"github.com/aws/aws-sdk-go-v2/aws"
	"github.com/aws/aws-sdk-go-v2/service/s3"
)

const (
	// AWS caps SigV4 presigned-URL lifetime at 7 days, but for our use (short-lived
	// client up/download links) 15 minutes is the policy ceiling. A non-positive
	// lifetime is meaningless, and the old `lifetimeSecs * int64(time.Second)` math
	// could overflow int64; clamping kills both.
	maxPresignLifetimeSecs = 900

	// presignCtxTimeout bounds the (network-free, but credential-resolving) presign
	// call so it can't hang on a slow credential provider.
	presignCtxTimeout = 10 * time.Second
)

func validatePresignLifetime(lifetimeSecs int64) error {
	if lifetimeSecs <= 0 || lifetimeSecs > maxPresignLifetimeSecs {
		return fmt.Errorf("presign lifetime must be in (0, %d] seconds, got %d",
			maxPresignLifetimeSecs, lifetimeSecs)
	}
	return nil
}

// Presigner encapsulates the Amazon Simple Storage Service (Amazon S3) presign actions
// It contains PresignClient, a client that is used to presign requests to Amazon S3.
// Presigned requests contain temporary credentials and can be made from any HTTP client.
type FPresigner struct {
	PresignClient *s3.PresignClient
}

// NewPresigner creates a new Presigner with the given S3 presign client.
func newPresigner(s3Client *s3.Client) *FPresigner {
	return &FPresigner{
		PresignClient: s3.NewPresignClient(s3Client),
	}
}

// GetObject makes a presigned request that can be used to get an object from a bucket.
// The presigned request is valid for the specified number of seconds.
func (presigner *FPresigner) GetObject(
	bucketName string, objectKey string, lifetimeSecs int64) (string, error) {

	if err := validatePresignLifetime(lifetimeSecs); err != nil {
		return "", err
	}

	ctx, cancel := context.WithTimeout(context.Background(), presignCtxTimeout)
	defer cancel()

	// Create a GetObjectInput request
	req := &s3.GetObjectInput{
		Bucket: aws.String(bucketName),
		Key:    aws.String(objectKey),
	}

	// Presign the request
	presignedURL, err := presigner.PresignClient.PresignGetObject(ctx, req, func(opts *s3.PresignOptions) {
		opts.Expires = time.Duration(lifetimeSecs) * time.Second
	})

	if err != nil {
		zapper.Error("couldn't get a presigned URL to get", "bucketName", bucketName, "objectKey", objectKey, "error", err)
		return "", err
	}

	return presignedURL.URL, nil
}

// PutObject makes a presigned request that can be used to put an object in a bucket.
// The presigned request is valid for the specified number of seconds.
func (presigner *FPresigner) PutObject(
	bucketName string, objectKey string, lifetimeSecs int64) (string, error) {

	if err := validatePresignLifetime(lifetimeSecs); err != nil {
		return "", err
	}

	ctx, cancel := context.WithTimeout(context.Background(), presignCtxTimeout)
	defer cancel()

	// Create a PutObjectInput request
	req := &s3.PutObjectInput{
		Bucket: aws.String(bucketName),
		Key:    aws.String(objectKey),
	}

	// Presign the request
	presignedURL, err := presigner.PresignClient.PresignPutObject(ctx, req, func(opts *s3.PresignOptions) {
		opts.Expires = time.Duration(lifetimeSecs) * time.Second
	})

	if err != nil {
		zapper.Error("couldn't get a presigned URL to put", "bucketName", bucketName, "objectKey", objectKey, "error", err)
		return "", err
	}

	return presignedURL.URL, nil
}

// DeleteObject makes a presigned request that can be used to delete an object from a bucket.
// The presigned request is valid for the specified number of seconds.
func (presigner *FPresigner) DeleteObject(
	bucketName string, objectKey string, lifetimeSecs int64) (string, error) {

	if err := validatePresignLifetime(lifetimeSecs); err != nil {
		return "", err
	}

	ctx, cancel := context.WithTimeout(context.Background(), presignCtxTimeout)
	defer cancel()

	// Create a DeleteObjectInput request
	req := &s3.DeleteObjectInput{
		Bucket: aws.String(bucketName),
		Key:    aws.String(objectKey),
	}

	// Presign the request
	presignedURL, err := presigner.PresignClient.PresignDeleteObject(ctx, req, func(opts *s3.PresignOptions) {
		opts.Expires = time.Duration(lifetimeSecs) * time.Second
	})

	if err != nil {
		zapper.Error("couldn't get a presigned URL to delete.", "bucketName", bucketName, "objectKey", objectKey, "error", err)
		return "", err
	}

	return presignedURL.URL, nil
}
