package aws_ses

import (
	"context"
	"encoding/json"
	"fmt"
	"net/mail"
	"os"
	"strings"
	"time"

	"github.com/aws/aws-sdk-go-v2/aws"
	"github.com/aws/aws-sdk-go-v2/config"
	"github.com/aws/aws-sdk-go-v2/service/ses"
	"github.com/aws/aws-sdk-go-v2/service/ses/types"
)

// sesCtxTimeout bounds each SES API call so a slow endpoint can't hang the caller.
const sesCtxTimeout = 10 * time.Second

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
	// net/mail.ParseAddress accepts CR/LF inside a display name, so reject those
	// explicitly first — a value like "Foo\r\nBcc: x@y" would otherwise pass and
	// carry an SMTP header-injection payload downstream.
	if strings.ContainsAny(input, "\r\n") {
		return fmt.Errorf("invalid email address: contains newline")
	}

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
	// Validate addresses before handing them to SES: a malformed Source/To can
	// carry header-injection payloads (newlines) and otherwise wastes a round-trip
	// on a guaranteed API rejection.
	if err := IsValidEmailAddress(sender); err != nil {
		return fmt.Errorf("invalid sender: %w", err)
	}
	if err := IsValidEmailAddress(recipient); err != nil {
		return fmt.Errorf("invalid recipient: %w", err)
	}

	ctx, cancel := context.WithTimeout(context.Background(), sesCtxTimeout)
	defer cancel()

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

	_, err := this.Client.SendEmail(ctx, input)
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
	if err := IsValidEmailAddress(sender); err != nil {
		return fmt.Errorf("invalid sender: %w", err)
	}
	if err := IsValidEmailAddress(recipient); err != nil {
		return fmt.Errorf("invalid recipient: %w", err)
	}

	ctx, cancel := context.WithTimeout(context.Background(), sesCtxTimeout)
	defer cancel()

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

	_, err = this.Client.SendTemplatedEmail(ctx, input)
	if err != nil {
		return fmt.Errorf("failed to send templated email: %w", err)
	}

	return nil
}
