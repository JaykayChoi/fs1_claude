package aws_s3

import (
	"bytes"
	"context"
	"errors"
	"fmt"
	"io"
	"os"
	"path/filepath"

	"github.com/aws/aws-sdk-go-v2/aws"
	"github.com/aws/aws-sdk-go-v2/config"
	"github.com/aws/aws-sdk-go-v2/service/s3"
	"github.com/aws/aws-sdk-go-v2/service/s3/types"
)

type FS3ClientEx struct {
	Client     *s3.Client
	BucketName string
}

func CreateS3Client(profile string, buckname string) *FS3ClientEx {
	if s3Client, err := newS3Client(profile); err == nil {
		gS3Client := &FS3ClientEx{
			Client:     s3Client,
			BucketName: buckname,
		}
		return gS3Client
	}

	return nil
}

/*
EC2 instance에서는 IAM Role을 사용하고 로컬머신에서는 profile을 사용하여 s3Client를 생성합니다.
config.LoadDefaultConfig 함수를 호출할 때, config.WithSharedConfigProfile(profile) 옵션을 사용하여
특정 프로파일을 지정하면, SDK는 다음과 같은 우선 순위로 설정을 결정합니다.
프로파일 설정:

	config.WithSharedConfigProfile(profile)로 지정한 프로파일의 설정이 사용됩니다.
	이 프로파일에 설정된 리전, 자격 증명 등이 우선적으로 적용됩니다.

환경 변수:

	프로파일에 설정이 없는 경우, 또는 프로파일이 사용되지 않는 경우에는 환경 변수에서 리전이나 자격 증명을 읽어옵니다.
	환경 변수로는 AWS_REGION, AWS_ACCESS_KEY_ID, AWS_SECRET_ACCESS_KEY 등이 있습니다.
*/
func newS3Client(profile string) (*s3.Client, error) {
	var cfg aws.Config
	var err error

	regionVarName := "AWS_REGION"

	cfg, err = config.LoadDefaultConfig(context.TODO(), config.WithSharedConfigProfile(profile))
	if err == nil {
		return s3.NewFromConfig(cfg), nil
	}

	// 환경 변수 값을 가져옵니다.
	// EC2 instance에서는 AWS_REGION만 사용하고 로컬머신에서는 AWS_ACCESS_KEY_ID, AWS_SECRET_ACCESS_KEY도 필요합니다.
	if _, exists := os.LookupEnv(regionVarName); !exists {
		return nil, fmt.Errorf("No %s in the EC2 instance.", regionVarName)
	}

	cfg, err = config.LoadDefaultConfig(context.TODO())
	if err != nil {
		return nil, fmt.Errorf("unable to load AWS configuration from profile: %v", err)
	}
	return s3.NewFromConfig(cfg), nil
}

// UploadJSON uploads a JSON object to S3
func (this *FS3ClientEx) UploadJSON(key string, data []byte) (int64, error) {
	// Upload the JSON object
	_, err := this.Client.PutObject(context.TODO(), &s3.PutObjectInput{
		Bucket:      &this.BucketName,
		Key:         &key,
		Body:        bytes.NewReader(data),
		ContentType: aws.String("application/json"),
	})
	if err != nil {
		return 0, fmt.Errorf("failed to upload file to S3: %w", err)
	}

	// 업로드된 객체의 메타데이터를 조회합니다
	headObjectInput := &s3.HeadObjectInput{
		Bucket: &this.BucketName,
		Key:    &key,
	}
	headObjectOutput, err := this.Client.HeadObject(context.TODO(), headObjectInput)
	if err != nil {
		var apiErr *types.NoSuchKey
		if errors.As(err, &apiErr) {
			return 0, fmt.Errorf("object not found: %w", err)
		}
		return 0, fmt.Errorf("failed to get object metadata from S3: %w", err)
	}

	epoch := headObjectOutput.LastModified.Unix()

	return epoch, nil
}

// DownloadJSON downloads a JSON object from S3
func (this *FS3ClientEx) DownloadJSON(key string) ([]byte, int64, error) {
	ret := make([]byte, 0)

	// Download the JSON object
	resp, err := this.Client.GetObject(context.TODO(), &s3.GetObjectInput{
		Bucket: &this.BucketName,
		Key:    &key,
	})
	if err != nil {
		var apiErr *types.NoSuchKey
		if errors.As(err, &apiErr) {
			return ret, 0, nil
		}
		return ret, 0, fmt.Errorf("failed to download file from S3: %w", err)
	}
	defer resp.Body.Close()

	// Read the downloaded data
	ret, err = io.ReadAll(resp.Body)
	if err != nil {
		return nil, 0, fmt.Errorf("failed to read downloaded file: %w", err)
	}

	lastModified := resp.LastModified
	if lastModified == nil {
		return nil, 0, fmt.Errorf("no lastmodified time")
	}

	return ret, lastModified.Unix(), nil
}

// DeleteObject deletes a file from S3
func (this *FS3ClientEx) DeleteObject(key string) error {
	_, err := this.Client.DeleteObject(context.TODO(), &s3.DeleteObjectInput{
		Bucket: &this.BucketName,
		Key:    &key,
	})
	if err != nil {
		return fmt.Errorf("failed to delete file from S3: %w", err)
	}

	return nil
}

// GenObjectKey generates a canonical object key using the bucket name, account ID, folder, and file.
func (this *FS3ClientEx) GenObjectKey(accountId string, file string) string {
	// Join the account ID, and file into a single path
	// filepath.Join handles the directory separators
	objectKey := filepath.Join(accountId, file)
	return objectKey
}
