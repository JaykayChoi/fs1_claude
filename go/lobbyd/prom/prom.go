package prom

// FS1: 이전 프로젝트 코드. CMS/Proto 타입 미구현으로 전체 주석 처리. 차후 복원 예정.

/*
import (
	"fs1/common/zapper"
	"fs1/lobbyd/gconf"
	"fs1/lobbyd/session"
	"net/http"
	"strconv"
	"time"

	"github.com/prometheus/client_golang/prometheus"
	"github.com/prometheus/client_golang/prometheus/collectors"
	"github.com/prometheus/client_golang/prometheus/promhttp"
)

// 안전한 float64 변환을 위한 상수들
const (
	// 메트릭에서 허용할 최대 응답 크기 (바이트) - 100MB
	maxResponseSize = 100 * 1024 * 1024
)

type fCustomCollector struct {
}

type fMetrics struct {
	ReqCount   *prometheus.CounterVec
	ReqLatency *prometheus.CounterVec
	ResSize    *prometheus.CounterVec
}

var gMetrics *fMetrics

var (
	gCcuDesc = prometheus.NewDesc(
		"lobbyd_ccu",
		"Current Concurrent Users",
		nil, nil,
	)

	gStoreCacheSizeDesc = prometheus.NewDesc(
		"lobbyd_store_cache_size",
		"Number of players in store cache",
		nil, nil,
	)

	gStoreCacheReqCountDesc = prometheus.NewDesc(
		"lobbyd_store_cache_request_count",
		"Number of requests to player store cache",
		nil, nil,
	)

	gStoreCacheHitRatioDesc = prometheus.NewDesc(
		"lobbyd_store_cache_hit_ratio",
		"Hit ratio of player store cache",
		nil, nil,
	)
)

func Start() {
	if !gconf.IsMetricsEnabled {
		zapper.Debug("Metrics is disabled")
		return
	}

	zapper.Info(
		"Metrics is enabled",
		"Address", gconf.MetricsBindAddr,
		"WithProcessCollector", gconf.MetricsWithProcessCollector,
		"WithGoCollector", gconf.MetricsWithGoCollector,
	)

	reg := prometheus.NewPedanticRegistry()
	registerMetrics(reg)

	mux := http.NewServeMux()
	handler := promhttp.HandlerFor(reg, promhttp.HandlerOpts{Registry: reg})
	mux.Handle("/metrics", handler)

	go func() {
		err := http.ListenAndServe(gconf.MetricsBindAddr, mux)
		if err != nil {
			zapper.Error("Metrics server failed", "Error", err)
		}
	}()
}

func ObservePlayerRequest(path string, status int, latency time.Duration, size int) {
	if gMetrics == nil {
		return
	}

	statusStr := strconv.Itoa(status)

	gMetrics.ReqCount.WithLabelValues(statusStr, path).Inc()
	gMetrics.ReqLatency.WithLabelValues(statusStr, path).Add(float64(latency.Milliseconds()))

	responseSize := safeIntToFloat64(size, maxResponseSize, 1)
	gMetrics.ResSize.WithLabelValues(statusStr, path).Add(responseSize)
}

func registerMetrics(reg *prometheus.Registry) {
	cc := &fCustomCollector{}

	reg.MustRegister(cc)

	if gconf.MetricsWithProcessCollector {
		reg.MustRegister(
			collectors.NewProcessCollector(collectors.ProcessCollectorOpts{Namespace: "lobbyd"}),
		)
	}

	if gconf.MetricsWithGoCollector {
		reg.MustRegister(collectors.NewGoCollector())
	}

	gMetrics = &fMetrics{
		ReqCount: prometheus.NewCounterVec(
			prometheus.CounterOpts{
				Namespace: "lobbyd",
				Name:      "request_count",
				Help:      "Number of requests to player service",
			},
			[]string{"status", "path"},
		),
		ReqLatency: prometheus.NewCounterVec(
			prometheus.CounterOpts{
				Namespace: "lobbyd",
				Name:      "request_latency_ms",
				Help:      "Latency of requests to player service in milliseconds",
			},
			[]string{"status", "path"},
		),
		ResSize: prometheus.NewCounterVec(
			prometheus.CounterOpts{
				Namespace: "lobbyd",
				Name:      "response_size_bytes",
				Help:      "Size of responses from player service in bytes",
			},
			[]string{"status", "path"},
		),
	}
	reg.MustRegister(gMetrics.ReqCount)
	reg.MustRegister(gMetrics.ReqLatency)
	reg.MustRegister(gMetrics.ResSize)
}

func (this *fCustomCollector) Describe(ch chan<- *prometheus.Desc) {
	prometheus.DescribeByCollect(this, ch)
}

func (this *fCustomCollector) Collect(ch chan<- prometheus.Metric) {
	cacheStat := session.CacheStat()

	ch <- prometheus.MustNewConstMetric(gCcuDesc, prometheus.GaugeValue, float64(session.Ccu()))
	ch <- prometheus.MustNewConstMetric(gStoreCacheSizeDesc, prometheus.GaugeValue,
		float64(cacheStat.Size))
	ch <- prometheus.MustNewConstMetric(gStoreCacheReqCountDesc, prometheus.CounterValue,
		float64(cacheStat.ReqCount))
	ch <- prometheus.MustNewConstMetric(gStoreCacheHitRatioDesc, prometheus.GaugeValue,
		float64(cacheStat.HitRatio))
}

// 안전한 int를 float64로 변환하는 함수
func safeIntToFloat64(value int, maxValue int, defaultValue float64) float64 {
	if value <= 0 {
		return defaultValue
	}
	if value > maxValue {
		zapper.Warn("Value too large for safe float64 conversion", "value", value, "Max", maxValue)
		return float64(maxValue)
	}
	return float64(value)
}
*/
