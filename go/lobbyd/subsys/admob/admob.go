package admob

import (
	"bytes"
	"encoding/json"
	"fmt"
	"io"
	"fs1/lobbyd/gconf"
	"net/http"
)

var gClient *http.Client = &http.Client{}

var gCommonHeader map[string]string = map[string]string{
	"Content-Type": "application/json",
}

type FAdMobTransactionResp struct {
	AccountId     string                `json:"account_id"`
	TransactionId string                `json:"transaction_id"`
	Data          FAdMobTransactionInfo `json:"data"`
}

type FAdMobTransactionInfo struct {
	Timestamp    string `json:"timestamp"`
	RewardItem   string `json:"reward_item"`
	RewardAmount string `json:"reward_amount"`
}

type fReq struct {
	AccountId string `json:"account_id"`
}

func Init() error {
	gClient = &http.Client{
		Timeout: gconf.AdMob.ReqTimeout,
	}

	return nil
}

func FetchAdMobTransactionInfo(accountId string) (*FAdMobTransactionResp, error) {
	reqParam := fReq{
		AccountId: accountId,
	}

	out, err := json.Marshal(reqParam)
	if err != nil {
		return nil, err
	}

	req, err := http.NewRequest("POST", gconf.AdMob.Url, bytes.NewBuffer(out))
	if err != nil {
		return nil, err
	}

	for k, v := range gCommonHeader {
		req.Header.Set(k, v)
	}

	res, err := gClient.Do(req)
	if err != nil {
		return nil, err
	}

	defer res.Body.Close()

	if res == nil {
		return nil, fmt.Errorf("no response but no error")
	}

	if res.StatusCode != http.StatusOK {
		return nil, fmt.Errorf("status %d", res.StatusCode)
	}

	if res.ContentLength == 0 {
		return nil, fmt.Errorf("status %d, zero length", res.StatusCode)
	}

	body, err := io.ReadAll(res.Body)
	if err != nil {
		return nil, err
	}

	adMobTransactionResp := &FAdMobTransactionResp{}
	if err = json.Unmarshal(body, adMobTransactionResp); err != nil {
		return nil, fmt.Errorf("cannot unmarshal %s: %v", accountId, err)
	}

	return adMobTransactionResp, nil
}
