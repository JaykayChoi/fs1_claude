package aws_s3

import (
	"encoding/json"
	"testing"
)

type UserSettings struct {
	Theme    string `json:"theme"`
	Language string `json:"language"`
}

func TestUploadJSON_Success(t *testing.T) {
	// AWS INTEGRATION test — without AWS credentials/region the client cannot be built.
	// Skip (environment gap, not a code defect); continuing with a nil client would
	// nil-panic at the first UploadJSON call.
	s3Client, err := newS3Client("default")
	if err != nil {
		t.Skipf("skipping: AWS S3 client unavailable in this environment (%v)", err)
	}

	s3ClientEx := &FS3ClientEx{
		Client:     s3Client,
		BucketName: "fs1-dev-player-settings",
	}

	key := "test.json"
	data := UserSettings{
		Theme:    "dark",
		Language: "en",
	}

	jsonData, err := json.Marshal(data)
	if err != nil {
		t.Errorf("failed to marshal data to JSON: %v", err)
	}

	// Call the function
	_, err = s3ClientEx.UploadJSON(key, jsonData)
	if err != nil {
		t.Errorf("UploadJson failed: %v", err)
	}

	// Define a variable to hold the unmarshaled data
	var recvData UserSettings

	bytes, _, err := s3ClientEx.DownloadJSON(key)
	if err != nil {
		t.Errorf("DownloadJSON failed: %v", err)
	}

	// Unmarshal the JSON data into the struct
	err = json.Unmarshal(bytes, &recvData)
	if err != nil {
		t.Errorf("Unmarshal failed: %v", err)
	}

	if recvData.Theme != data.Theme || recvData.Language != data.Language {
		t.Errorf("downloaded json data mismatched.")
	}

	s3ClientEx.DeleteObject(key)
	if err != nil {
		t.Errorf("DeleteObject failed: %v", err)
	}

	bytesLen := int64(0)
	_, bytesLen, err = s3ClientEx.DownloadJSON(key)
	if bytesLen != 0 || err != nil {
		t.Errorf("deleted object still alive in s3.")
	}
}
