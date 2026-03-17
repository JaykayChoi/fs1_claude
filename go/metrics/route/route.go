package route

import (
	"errors"
	"fmt"
	"fs1/cms"
	"fs1/common/websvc"
	"fs1/common/zapper"
	"fs1/metrics/es"
	"fs1/metrics/genv"
	"net/http"
	"os"
	"time"

	"github.com/gin-gonic/gin"
)

type FIndexTemplateParam struct {
	StartDate string
	EndDate   string
}

type FRetentionEntry struct {
	PerStr string
	Count  int
}

type FRetentionTemplateParam struct {
	Dates       []string
	Retentions  [][]FRetentionEntry
	ActiveUsers []int
	NewUsers    []int
}

func Init(w *websvc.FWebSvc) {
	w.Engine().Use(gin.Logger())

	w.Engine().Static("/static", "./static")

	w.Engine().LoadHTMLGlob("template/*")

	w.Engine().GET("/", handleIndex)
	w.Engine().POST("/retention", handleRetention)
}

func handleIndex(c *gin.Context) {
	param := &FIndexTemplateParam{
		StartDate: toHtmlDateStr(time.Now().AddDate(0, 0, -8)),
		EndDate:   toHtmlDateStr(time.Now().AddDate(0, 0, -1)),
	}
	c.HTML(http.StatusOK, "index.html", param)
}

func handleRetention(c *gin.Context) {
	startDateStr := c.PostForm("start_date")
	endDateStr := c.PostForm("end_date")

	startDate, err := fromHtmlDateStr(startDateStr)
	if err != nil {
		c.String(http.StatusBadRequest, "Invalid start_date")
		return
	}
	endDate, err := fromHtmlDateStr(endDateStr)
	if err != nil {
		c.String(http.StatusBadRequest, "Invalid end_date")
		return
	}

	if !endDate.After(startDate) {
		c.String(http.StatusBadRequest, "end_date must be after start_date")
		return
	}

	recordsByDate := []*genv.FDateLoginRecords{}
	param := &FRetentionTemplateParam{
		Dates:       []string{},
		Retentions:  [][]FRetentionEntry{},
		ActiveUsers: []int{},
	}

	for d := startDate; !d.After(endDate); d = d.AddDate(0, 0, 1) {
		dateStr := toHtmlDateStr(d)

		var records map[cms.FAccountId]*genv.FLoginRecord
		var err error

		records, err = genv.LoadLoginRecordsFromFile(dateStr)
		if err == nil {
			zapper.Info("Loaded login records from file", "Date", dateStr, "Count", len(records))
		} else {
			if !errors.Is(err, os.ErrNotExist) {
				c.String(http.StatusInternalServerError, "Failed to load login records from file: %v", err)
				return
			}

			records, err = es.SearchLogin(dateStr)
			if err != nil {
				c.String(http.StatusInternalServerError, "Failed to search login records: %v", err)
				return
			}

			err = genv.SaveLoginRecordsToFile(dateStr, records)
			zapper.Info("Saved login records to file", "Date", dateStr, "Count", len(records),
				"Error", err)
		}

		dateLoginRecords := &genv.FDateLoginRecords{
			DateStr:          dateStr,
			RecordsByAccount: records,
			RecordsByDate:    groupLoginRecordsByDate(records),
		}

		recordsByDate = append(recordsByDate, dateLoginRecords)
		param.Dates = append(param.Dates, dateStr)
		param.ActiveUsers = append(param.ActiveUsers, len(records))
		param.NewUsers = append(param.NewUsers, countAccountsByDate(dateLoginRecords, dateStr))
	}

	if len(recordsByDate) < 2 {
		c.String(http.StatusBadRequest, "At least two dates are required for retention analysis")
		return
	}

	for i := 0; i < len(recordsByDate); i++ {
		retEntry := make([]FRetentionEntry, 0, len(recordsByDate))
		for j := 0; j < i; j++ {
			retEntry = append(retEntry, FRetentionEntry{
				PerStr: "",
				Count:  0,
			})
		}
		retEntry = append(retEntry, FRetentionEntry{
			PerStr: "100.00",
			Count:  param.NewUsers[i],
		})
		for j := i + 1; j < len(recordsByDate); j++ {
			per, jCount := calcRetention(recordsByDate[i], recordsByDate[j])
			retEntry = append(retEntry, FRetentionEntry{
				PerStr: fmt.Sprintf("%.2f", per),
				Count:  jCount,
			})
		}
		param.Retentions = append(param.Retentions, retEntry)
	}

	c.HTML(http.StatusOK, "retention.html", param)
}

func calcRetention(baseDate, targetDate *genv.FDateLoginRecords) (float64, int) {
	baseCount := countAccountsByDate(baseDate, baseDate.DateStr)
	targetCount := countAccountsByDate(targetDate, baseDate.DateStr)

	if baseCount == 0 {
		return 0, targetCount
	}

	return float64(targetCount) / float64(baseCount) * 100, targetCount
}

func toHtmlDateStr(t time.Time) string {
	return t.Format("2006-01-02")
}

func fromHtmlDateStr(dateStr string) (time.Time, error) {
	const layout = "2006-01-02"
	return time.Parse(layout, dateStr)
}

func groupLoginRecordsByDate(
	records map[cms.FAccountId]*genv.FLoginRecord,
) map[string][]*genv.FLoginRecord {

	grouped := make(map[string][]*genv.FLoginRecord)
	for _, record := range records {
		// YYYY-MM-DD
		dateStr := record.CreatedTime[:10]
		grouped[dateStr] = append(grouped[dateStr], record)
	}

	return grouped
}

func countAccountsByDate(dateLoginRecords *genv.FDateLoginRecords, dateStr string) int {
	return len(dateLoginRecords.RecordsByDate[dateStr])
}
