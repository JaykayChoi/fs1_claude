package aws_ses

import (
	"context"
	"encoding/json"
	"fmt"
	"net/mail"
	"os"

	"github.com/aws/aws-sdk-go-v2/aws"
	"github.com/aws/aws-sdk-go-v2/config"
	"github.com/aws/aws-sdk-go-v2/service/ses"
	"github.com/aws/aws-sdk-go-v2/service/ses/types"
)

type FSesClientEx struct {
	Client *ses.Client
}

// CreateSesClient creates an AWS SES client using a named profile (for local) or environment/IAM Role (for EC2).
func CreateSesClient(profile string) *FSesClientEx {
	if sesClient, err := newSesClient(profile); err == nil {
		return &FSesClientEx{
			Client: sesClient,
		}
	}
	return nil
}

func newSesClient(profile string) (*ses.Client, error) {
	var cfg aws.Config
	var err error

	regionVarName := "AWS_REGION"

	// Try loading with shared profile (local dev)
	cfg, err = config.LoadDefaultConfig(context.TODO(), config.WithSharedConfigProfile(profile))
	if err == nil {
		return ses.NewFromConfig(cfg), nil
	}

	// Fallback to environment/IAM role (e.g. EC2)
	if _, exists := os.LookupEnv(regionVarName); !exists {
		return nil, fmt.Errorf("missing %s environment variable for SES region", regionVarName)
	}

	cfg, err = config.LoadDefaultConfig(context.TODO())
	if err != nil {
		return nil, fmt.Errorf("unable to load AWS config from env: %v", err)
	}

	return ses.NewFromConfig(cfg), nil
}

func IsValidEmailAddress(input string) error {
	_, err := mail.ParseAddress(input)
	if err != nil {
		return fmt.Errorf("invalid email address: %w", err)
	}

	return nil
}

// SendEmail sends an email with HTML and plain text parts.
func (this *FSesClientEx) SendEmail(
	sender string,
	recipient string,
	subject string,
	htmlBody string,
	textBody string,
) error {
	input := &ses.SendEmailInput{
		Source: aws.String(sender),
		Destination: &types.Destination{
			ToAddresses: []string{recipient},
		},
		Message: &types.Message{
			Subject: &types.Content{
				Data: aws.String(subject),
			},
			Body: &types.Body{
				Html: &types.Content{
					Data: aws.String(htmlBody),
				},
				Text: &types.Content{
					Data: aws.String(textBody),
				},
			},
		},
	}

	_, err := this.Client.SendEmail(context.TODO(), input)
	if err != nil {
		return fmt.Errorf("failed to send email via SES: %w", err)
	}

	return nil
}

// 템플릿 이메일 전송
func (this *FSesClientEx) SendTemplatedEmail(
	sender string,
	recipient string,
	templateName string,
	templateData map[string]string,
) error {
	// 템플릿 데이터 → JSON 변환
	jsonData, err := json.Marshal(templateData)
	if err != nil {
		return fmt.Errorf("failed to marshal template data: %w", err)
	}

	input := &ses.SendTemplatedEmailInput{
		Source:       aws.String(sender),
		Destination:  &types.Destination{ToAddresses: []string{recipient}},
		Template:     aws.String(templateName),
		TemplateData: aws.String(string(jsonData)),
	}

	_, err = this.Client.SendTemplatedEmail(context.TODO(), input)
	if err != nil {
		return fmt.Errorf("failed to send templated email: %w", err)
	}

	return nil
}
