package es

import (
	"context"
	"crypto/tls"
	"encoding/json"
	"fmt"
	"fs1/cms"
	"fs1/common/zapper"
	"fs1/metrics/gconf"
	"fs1/metrics/genv"
	"net/http"
	"strings"

	"github.com/elastic/go-elasticsearch/v8"
)

var gClient *elasticsearch.Client

type FResVersion struct {
	Number string `json:"number"`
}

type FResInfo struct {
	Name    string      `json:"name"`
	Version FResVersion `json:"version"`
}

type FResUserFields struct {
	AccountId   int32  `json:"AccountId"`
	Nickname    string `json:"Nickname"`
	CreatedTime string `json:"CreatedTime"`
}

type FResLoginFields struct {
	FResUserFields
	Timestamp string `json:"@timestamp"`
}

type FResSearchLogin struct {
	ScrollId string `json:"_scroll_id"`
	Hits     struct {
		Total struct {
			Value int `json:"value"`
		} `json:"total"`
		Hits []struct {
			Source *FResLoginFields `json:"_source"`
		} `json:"hits"`
	} `json:"hits"`
}

func Init() error {
	cfg := elasticsearch.Config{
		Addresses: []string{
			gconf.EsUrl,
		},
		APIKey: gconf.EsApiKey,
		Transport: &http.Transport{
			TLSClientConfig: &tls.Config{
				InsecureSkipVerify: true, // Self-Signed 인증서 검증 비활성화
			},
		},
	}

	var err error
	gClient, err = elasticsearch.NewClient(cfg)
	if err != nil {
		return err
	}

	ctx, cancel := context.WithTimeout(context.Background(), gconf.EsConnectTimeout)
	defer cancel()
	res, err := gClient.Info(gClient.Info.WithContext(ctx))
	if err != nil {
		return fmt.Errorf("cannot connect: %w", err)
	}

	defer res.Body.Close()

	if res.StatusCode != http.StatusOK {
		return fmt.Errorf("unexpected status code: %d", res.StatusCode)
	}

	var resInfo FResInfo
	if json.NewDecoder(res.Body).Decode(&resInfo) != nil {
		return fmt.Errorf("failed to parse Elasticsearch info response: %w", err)
	}

	zapper.Info("Elasticsearch connected", "Name", resInfo.Name, "Version", resInfo.Version.Number)

	return nil
}

func SearchLogin(date string) (map[cms.FAccountId]*genv.FLoginRecord, error) {
	const bodyFmt = `
	{
		"query": {
			"bool": {
				"must": [
					{ "match": { "msg": "Login" }},
					{ "range": { "@timestamp": { "gte": "%s", "lte": "%s" }}}
				]
			}
		}
	}
	`

	bodyStr := fmt.Sprintf(bodyFmt, date, date)

	fields := []string{"AccountId", "Nickname", "CreatedTime", "@timestamp"}
	records := make(map[cms.FAccountId]*genv.FLoginRecord)

	var resSearch FResSearchLogin
	if err := search(bodyStr, fields, &resSearch); err != nil {
		return nil, fmt.Errorf("cannot search login: %w", err)
	}

	zapper.Debug(
		"SearchLogin",
		"Date", date,
		"ScrollIdLen", len(resSearch.ScrollId),
		"TotalHits", resSearch.Hits.Total.Value,
		"HitsCount", len(resSearch.Hits.Hits),
	)

	if len(resSearch.Hits.Hits) == 0 {
		clearScroll(resSearch.ScrollId)
		return records, nil
	}

	resToLoginRecords(&resSearch, records)

	scrollId := resSearch.ScrollId

	for {
		var resScroll FResSearchLogin
		if err := scroll(scrollId, &resScroll); err != nil {
			return nil, fmt.Errorf("cannot scroll login: %w", err)
		}

		sameScrollId := scrollId == resScroll.ScrollId
		scrollId = resScroll.ScrollId

		zapper.Debug(
			"ScrollLogin",
			"SameScrollId", sameScrollId,
			"ScrollIdLen", len(resScroll.ScrollId),
			"TotalHits", resScroll.Hits.Total.Value,
			"HitsCount", len(resScroll.Hits.Hits),
		)

		if len(resScroll.Hits.Hits) == 0 {
			break
		}

		resToLoginRecords(&resScroll, records)
	}

	clearScroll(scrollId)

	return records, nil
}

func search[T any](bodyStr string, fields []string, resStruct *T) error {
	res, err := gClient.Search(
		gClient.Search.WithIndex(gconf.EsIndexGlob),
		gClient.Search.WithBody(strings.NewReader(bodyStr)),
		gClient.Search.WithSource(fields...),
		gClient.Search.WithPretty(),
		gClient.Search.WithScroll(gconf.EsScrollContextDuration),
		gClient.Search.WithSize(gconf.EsHitsSize),
	)

	if err != nil {
		return fmt.Errorf("failed to execute search: %w", err)
	}

	if res.StatusCode != http.StatusOK {
		return fmt.Errorf("unexpected status code: %d", res.StatusCode)
	}

	defer res.Body.Close()

	if err := json.NewDecoder(res.Body).Decode(resStruct); err != nil {
		return fmt.Errorf("failed to parse search response: %w", err)
	}

	return nil
}

func scroll[T any](scrollId string, resStruct *T) error {
	scrollIdBody := fmt.Sprintf(`{"scroll_id": "%s"}`, scrollId)

	res, err := gClient.Scroll(
		gClient.Scroll.WithBody(strings.NewReader(scrollIdBody)),
		gClient.Scroll.WithScroll(gconf.EsScrollContextDuration),
	)

	if err != nil {
		return fmt.Errorf("failed to execute scroll: %w", err)
	}

	if res.StatusCode != http.StatusOK {
		return fmt.Errorf("unexpected status code: %d", res.StatusCode)
	}

	defer res.Body.Close()

	if err := json.NewDecoder(res.Body).Decode(resStruct); err != nil {
		return fmt.Errorf("failed to parse scroll response: %w", err)
	}

	return nil
}

func clearScroll(scrollId string) {
	if scrollId == "" {
		return
	}

	scrollIdBody := fmt.Sprintf(`{"scroll_id": "%s"}`, scrollId)

	res, err := gClient.ClearScroll(gClient.ClearScroll.WithBody(strings.NewReader(scrollIdBody)))
	if err != nil {
		zapper.Error("Failed to clear scroll", "Error", err)
		return
	}

	defer res.Body.Close()

	if res.StatusCode != http.StatusOK {
		zapper.Error("Unexpected status code when clearing scroll", "StatusCode", res.StatusCode)
	}
}

func resToLoginRecords(src *FResSearchLogin, dst map[cms.FAccountId]*genv.FLoginRecord) {
	for _, hit := range src.Hits.Hits {
		accountId, err := getAccountIdFromSource(hit.Source)
		if err != nil {
			continue
		}

		if _, exists := dst[accountId]; !exists {
			dst[accountId] = &genv.FLoginRecord{
				AccountId:   accountId,
				Nickname:    hit.Source.Nickname,
				CreatedTime: hit.Source.CreatedTime,
				Timestamp:   hit.Source.Timestamp,
			}
		}
	}
}

func getAccountIdFromSource(src *FResLoginFields) (cms.FAccountId, error) {
	if src == nil || src.AccountId == 0 {
		return cms.AccountIdInvalid, fmt.Errorf("missing account id")
	}

	return cms.FAccountId(src.AccountId), nil
}
