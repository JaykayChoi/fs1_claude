package aws

import (
	"context"
	"errors"
	"fmt"
	"fs1/common/zapper"
	"time"

	"github.com/aws/aws-sdk-go-v2/aws"
	"github.com/aws/aws-sdk-go-v2/config"
	"github.com/aws/aws-sdk-go-v2/service/ec2"
	"github.com/aws/aws-sdk-go-v2/service/ec2/types"
	"github.com/aws/aws-sdk-go-v2/service/route53"
	r53Types "github.com/aws/aws-sdk-go-v2/service/route53/types"
	"github.com/aws/smithy-go"
)

type fEC2StartInstancesAPI interface {
	StartInstances(ctx context.Context,
		params *ec2.StartInstancesInput,
		optFns ...func(*ec2.Options)) (*ec2.StartInstancesOutput, error)
}

type fEC2DescribeInstancesAPI interface {
	DescribeInstances(ctx context.Context,
		params *ec2.DescribeInstancesInput,
		optFns ...func(*ec2.Options)) (*ec2.DescribeInstancesOutput, error)
}

type fEC2StopInstancesAPI interface {
	StopInstances(ctx context.Context,
		params *ec2.StopInstancesInput,
		optFns ...func(*ec2.Options)) (*ec2.StopInstancesOutput, error)
}

type fEC2ModifyInstanceAttributeInputAPI interface {
	ModifyInstanceAttribute(ctx context.Context,
		params *ec2.ModifyInstanceAttributeInput,
		optFns ...func(*ec2.Options)) (*ec2.ModifyInstanceAttributeOutput, error)
}

type fRoute53ChangeResourceRecordSetsAPI interface {
	ChangeResourceRecordSets(ctx context.Context,
		params *route53.ChangeResourceRecordSetsInput,
		optFns ...func(*route53.Options)) (*route53.ChangeResourceRecordSetsOutput, error)
}

func RunCommand(cmd string, profile string, region string, ec2Id string, instType string, hostedZone string, r53Record string) {
	cfg, err := config.LoadDefaultConfig(context.TODO(),
		config.WithSharedConfigProfile(profile))
	if err != nil {
		zapper.Fatal("Cannot load aws config", "error", err)
	}

	switch cmd {
	case "start":
		StartEC2(cfg, ec2Id)
	case "stop":
		StopEC2(cfg, ec2Id)
	case "modify":
		ModifyEC2(cfg, ec2Id, instType)
	case "upsert":
		UpsertPublicIpAddress(cfg, ec2Id, hostedZone, r53Record)
	case "list":
		fallthrough
	default:
		ListAllEC2s(cfg)
	}
}

func getInstances(c context.Context,
	api fEC2DescribeInstancesAPI,
	input *ec2.DescribeInstancesInput) (*ec2.DescribeInstancesOutput, error) {

	return api.DescribeInstances(c, input)
}

func startInstance(c context.Context,
	api fEC2StartInstancesAPI,
	input *ec2.StartInstancesInput) (*ec2.StartInstancesOutput, error) {

	resp, err := api.StartInstances(c, input)

	var apiErr smithy.APIError
	if errors.As(err, &apiErr) && apiErr.ErrorCode() == "DryRunOperation" {
		zapper.Debug("User has permission to start an instance.")
		input.DryRun = aws.Bool(false)
		return api.StartInstances(c, input)
	}

	return resp, err
}

func stopInstance(c context.Context, api fEC2StopInstancesAPI, input *ec2.StopInstancesInput) (*ec2.StopInstancesOutput, error) {
	resp, err := api.StopInstances(c, input)

	var apiErr smithy.APIError
	if errors.As(err, &apiErr) && apiErr.ErrorCode() == "DryRunOperation" {
		fmt.Println("User has permission to stop instances.")
		input.DryRun = aws.Bool(false)
		return api.StopInstances(c, input)
	}

	return resp, err
}

func modifyInstance(c context.Context,
	api fEC2ModifyInstanceAttributeInputAPI,
	input *ec2.ModifyInstanceAttributeInput) (*ec2.ModifyInstanceAttributeOutput, error) {

	resp, err := api.ModifyInstanceAttribute(c, input)

	var apiErr smithy.APIError
	if errors.As(err, &apiErr) && apiErr.ErrorCode() == "DryRunOperation" {
		zapper.Debug("User has permission to start an instance.")
		input.DryRun = aws.Bool(false)
		return api.ModifyInstanceAttribute(c, input)
	}

	return resp, err
}

func changeRecordSet(c context.Context,
	api fRoute53ChangeResourceRecordSetsAPI,
	input *route53.ChangeResourceRecordSetsInput) (*route53.ChangeResourceRecordSetsOutput, error) {

	return api.ChangeResourceRecordSets(c, input)
}

func findInstance(api fEC2DescribeInstancesAPI, findStr string) (*types.Instance, error) {
	input := &ec2.DescribeInstancesInput{}

	result, err := getInstances(context.TODO(), api, input)
	if err != nil {
		zapper.Error("Got an error retrieving information about your Amazon EC2 instances:", "error", err)
		return nil, err
	}

	for _, r := range result.Reservations {
		for _, i := range r.Instances {
			if *(i.InstanceId) == findStr {
				return &i, nil
			}
			for _, t := range i.Tags {
				if *t.Key != "Name" {
					continue
				}

				if *t.Value == findStr {
					return &i, nil
				}
			}
		}
	}

	return nil, fmt.Errorf("Instance not found")
}

func ListAllEC2s(cfg aws.Config) {

	client := ec2.NewFromConfig(cfg)

	input := &ec2.DescribeInstancesInput{}
	result, err := getInstances(context.TODO(), client, input)
	if err != nil {
		fmt.Println("Got an error retrieving information about your Amazon EC2 instances:")
		fmt.Println(err)
		return
	}

	fmt.Println(fmt.Sprintf(
		"%20s %20s %10s %15s %15s %15s", "Id", "Name", "State", "Type", "PublicIP", "PrivateIP"))
	for _, r := range result.Reservations {
		for _, i := range r.Instances {
			iName := *i.InstanceId
			for _, t := range i.Tags {
				if *t.Key == "Name" {
					iName = *t.Value
				}
			}
			PrivateIp := "(Not Decided)"
			if i.PrivateIpAddress != nil {
				PrivateIp = *i.PrivateIpAddress
			}
			PublicIp := "(Not Decided)"
			if i.PublicIpAddress != nil {
				PublicIp = *i.PublicIpAddress
			}

			fmt.Println(
				fmt.Sprintf("%20s %20s %10s %15s %15s %15s",
					*i.InstanceId, iName, i.State.Name,
					types.InstanceStateName(i.InstanceType), PrivateIp, PublicIp))
		}
	}

}

func StopEC2(cfg aws.Config, target string) {

	client := ec2.NewFromConfig(cfg)

	i, err := findInstance(client, target)
	if err != nil {
		fmt.Println("Find instance error: " + err.Error())
		return
	}

	if i.State.Name != types.InstanceStateNameRunning {
		fmt.Println("Instance is not stoppable: " + i.State.Name)
		return
	}

	stopInput := &ec2.StopInstancesInput{
		InstanceIds: []string{
			*i.InstanceId,
		},
		DryRun: aws.Bool(true),
	}

	_, err = stopInstance(context.TODO(), client, stopInput)
	if err != nil {
		fmt.Println("Got an error stopping the instance")
		fmt.Println(err)
		return
	}

	WaitUntilState(cfg, target, types.InstanceStateNameStopped)
}

func StartEC2(cfg aws.Config, target string) {
	client := ec2.NewFromConfig(cfg)

	i, err := findInstance(client, target)
	if err != nil {
		fmt.Println("Find instance error: " + err.Error())
		return
	}

	if i.State.Name != types.InstanceStateNameStopped {
		fmt.Println("Instance is not runnable: " + i.State.Name)
		return
	}

	input := &ec2.StartInstancesInput{
		InstanceIds: []string{
			*i.InstanceId,
		},
		DryRun: aws.Bool(true),
	}

	_, err = startInstance(context.TODO(), client, input)
	if err != nil {
		fmt.Println("Got an error starting the instance")
		fmt.Println(err)
		return
	}

	WaitUntilState(cfg, target, types.InstanceStateNameRunning)
}

func ModifyEC2(cfg aws.Config, target string, instanceType string) {
	client := ec2.NewFromConfig(cfg)

	i, err := findInstance(client, target)
	if err != nil {
		fmt.Println("Find instance error: " + err.Error())
		return
	}

	if i.State.Name != types.InstanceStateNameStopped {
		fmt.Println("InstanceType cannot modify while running")
		return
	}

	input := &ec2.ModifyInstanceAttributeInput{
		InstanceId: i.InstanceId,
		InstanceType: &types.AttributeValue{
			Value: aws.String(instanceType),
		},
	}

	_, err = modifyInstance(context.TODO(), client, input)
	if err != nil {
		fmt.Println("Got an error modifying the instance")
		fmt.Println(err)
		return
	}
}

func UpsertPublicIpAddress(cfg aws.Config, target string, hostedZoneId string, recordName string) {
	client := ec2.NewFromConfig(cfg)

	i, err := findInstance(client, target)
	if err != nil {
		fmt.Println("Find instance error: " + err.Error())
		return
	}

	if i.State.Name == types.InstanceStateNameStopped {
		fmt.Println("Instance public ip doesn't exist while stopped")
		return
	}

	usTTL := int64(300)

	r53Input := &route53.ChangeResourceRecordSetsInput{
		ChangeBatch: &r53Types.ChangeBatch{
			Changes: []r53Types.Change{
				{
					Action: "UPSERT",
					ResourceRecordSet: &r53Types.ResourceRecordSet{
						Name: &recordName,
						Type: "A",
						TTL:  &usTTL,
						ResourceRecords: []r53Types.ResourceRecord{
							{
								Value: i.PublicIpAddress,
							},
						},
					},
				},
			},
		},
		HostedZoneId: &hostedZoneId,
	}

	cliR53 := route53.NewFromConfig(cfg)
	_, err = changeRecordSet(context.TODO(), cliR53, r53Input)
	if err != nil {
		fmt.Println("Got an error changing route53 records")
		fmt.Println(err)
		return
	}
}

func WaitUntilState(cfg aws.Config, target string, state types.InstanceStateName) {
	client := ec2.NewFromConfig(cfg)

	for i := 1; i < 100; i++ {
		time.Sleep(time.Second)
		inst, err := findInstance(client, target)
		if err != nil {
			fmt.Println("Find instance error: " + err.Error())
			break
		}

		fmt.Println(fmt.Sprintf("Current: %s / Wait: %s", inst.State.Name, state))
		if inst.State.Name == state {
			return
		}
	}

	fmt.Println(fmt.Sprintf("Failed to wait %s instance %s state", target, state))
}
