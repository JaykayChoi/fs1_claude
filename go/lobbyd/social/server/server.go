package server

// FS1: 이전 프로젝트 코드. CMS/Proto 타입 미구현으로 전체 주석 처리. 차후 복원 예정.

/*
import (
	"fmt"
	"fs1/cms"
	"fs1/common/num"
	"fs1/common/timeop"
	"fs1/common/zapper"
	"fs1/lobbyd/gconf"
	"fs1/lobbyd/genv"
	"fs1/lobbyd/wdb"
	"fs1/proto/co"
	"sync"
	"sync/atomic"
	"time"
)

type FServerExpose struct {
	ServerId   cms.FServerId
	ClusterId  cms.FClusterId
	Population int
	CreatedDt  time.Time
}

type FClusterExpose struct {
	ClusterId cms.FClusterId
	Servers   map[cms.FServerId]*FServerExpose
}

type fServer struct {
	serverId   cms.FServerId
	clusterId  cms.FClusterId
	population int
	cluster    *fCluster
	createdDt  time.Time
}

type fCluster struct {
	clusterId cms.FClusterId
	servers   map[cms.FServerId]*fServer
}

type fExpose struct {
	servers  map[cms.FServerId]*FServerExpose
	clusters map[cms.FClusterId]*FClusterExpose
}

var gExpose atomic.Pointer[fExpose]
var gClusters = make(map[cms.FClusterId]*fCluster)
var gServers = make(map[cms.FServerId]*fServer)
var gLastServer *fServer
var gMaxServerId atomic.Int32
var gMutex sync.Mutex

var gCcuByServer []atomic.Int32 // index 0 is unused

func Init() error {
	genv.GGetProtoRegServerFn = GetProtoRegServer
	genv.GLogMetrics = LogMetrics
	genv.GIncCcu = IncCcu
	genv.GDecCcu = DecCcu

	dbServers, err := wdb.GetServers()
	if err != nil {
		return fmt.Errorf("cannot get servers: %w", err)
	}

	for _, dbServer := range dbServers {
		addServer(dbServer)
	}

	// pre-create the first server
	if gLastServer == nil {
		if err := createNextServer(); err != nil {
			return fmt.Errorf("cannot create first server: %w", err)
		}
	}

	expose()

	cvar := gconf.Var()
	ccuLen := num.Max(cvar.AllocServerCcuMultParam*len(gServers), cvar.AllocServerCcuMinParam)
	gCcuByServer = make([]atomic.Int32, ccuLen)

	zapper.Info("Loaded servers", "ClusterCount", len(gClusters), "ServerCount", len(gServers),
		"LastCluster", gLastServer.clusterId, "LastServer", gLastServer.serverId,
		"Population", gLastServer.population)

	return nil
}

func GetProtoRegServer(serverId cms.FServerId, out *co.FRegServer) error {
	extern := gExpose.Load()
	server, ok := extern.servers[serverId]
	if !ok {
		return fmt.Errorf("server not found: %d", serverId)
	}

	out.ServerId = server.ServerId
	out.ClusterId = server.ClusterId

	return nil
}

func GetLast() *FServerExpose {
	gMutex.Lock()
	defer gMutex.Unlock()

	return toServerExpose(gLastServer)
}

func GetAll() map[cms.FServerId]*FServerExpose {
	expose := gExpose.Load()
	return expose.servers
}

func GetAllClusters() map[cms.FClusterId]*FClusterExpose {
	expose := gExpose.Load()
	return expose.clusters
}

func GetOrAddServer(accountId cms.FAccountId) (cms.FServerId, error) {
	gMutex.Lock()
	defer gMutex.Unlock()

	if gLastServer.population >= gconf.Var().AllocPlayersPerServer {
		if err := createNextServer(); err != nil {
			return 0, err
		}

		expose()
	}

	return gLastServer.serverId, nil
}

func IncPopulation(serverId cms.FServerId) error {
	gMutex.Lock()
	defer gMutex.Unlock()

	server, ok := gServers[serverId]
	if !ok {
		return fmt.Errorf("server not found: %d", serverId)
	}
	dbServer := &wdb.FServer{
		ServerId:   server.serverId,
		ClusterId:  server.clusterId,
		Population: server.population + 1,
	}

	if err := wdb.UpdateServerPopulation(dbServer); err != nil {
		return err
	}

	server.population++

	expose()

	return nil
}

func IncCcu(serverId cms.FServerId) {
	if serverId.IsInvalid() {
		return
	}
	if int(serverId) >= len(gCcuByServer) {
		return
	}

	gCcuByServer[serverId].Add(1)
}

func DecCcu(serverId cms.FServerId) {
	if serverId.IsInvalid() {
		return
	}
	if int(serverId) >= len(gCcuByServer) {
		return
	}

	gCcuByServer[serverId].Add(-1)
}

func GetCcu(serverId cms.FServerId) int {
	if int(serverId) >= len(gCcuByServer) {
		return 0
	}

	return int(gCcuByServer[serverId].Load())
}

func LogMetrics() {
	numServers := num.Min(int(gMaxServerId.Load()), len(gCcuByServer)-1)

	for serverId := cms.FServerId(1); serverId <= cms.FServerId(numServers); serverId++ {
		ccu := GetCcu(serverId)
		zapper.Info("Server metrics", "ServerId", int(serverId), "CCU", ccu)
	}
}

func addServer(server *wdb.FServer) {
	gLastServer = &fServer{
		serverId:   server.ServerId,
		clusterId:  server.ClusterId,
		population: server.Population,
		createdDt:  server.CreatedDt,
	}
	gServers[server.ServerId] = gLastServer
	addServerToCluster(gLastServer)

	gMaxServerId.Store(int32(gLastServer.serverId))
}

func addServerToCluster(server *fServer) {
	cluster, ok := gClusters[server.clusterId]
	if !ok {
		cluster = &fCluster{
			clusterId: server.clusterId,
			servers:   make(map[cms.FServerId]*fServer),
		}
		gClusters[server.clusterId] = cluster
	}

	server.cluster = cluster
	cluster.servers[server.serverId] = server
}

func createNextServer() error {
	dbServer := prepareNextDbServer()

	err := wdb.CreateServer(dbServer)
	if err != nil {
		return fmt.Errorf("cannot create next server: %v", err)
	}

	addServer(dbServer)
	return nil
}

func prepareNextDbServer() *wdb.FServer {
	serverId := cms.FServerId(1)
	clusterId := cms.FClusterId(1)

	if gLastServer != nil {
		serverId = gLastServer.serverId + 1
		serverCount := len(gLastServer.cluster.servers)
		if serverCount >= gconf.Var().AllocServersPerCluster {
			clusterId = gLastServer.cluster.clusterId + 1
		} else {
			clusterId = gLastServer.cluster.clusterId
		}
	}

	return &wdb.FServer{
		ServerId:  serverId,
		ClusterId: clusterId,
		CreatedDt: time.Now(),
	}
}

func expose() {
	clusters := make(map[cms.FClusterId]*FClusterExpose, len(gClusters))

	for _, cluster := range gClusters {
		clusters[cluster.clusterId] = toClusterExpose(cluster)
	}

	servers := make(map[cms.FServerId]*FServerExpose, len(gServers))

	for _, server := range gServers {
		copy := toServerExpose(server)
		servers[server.serverId] = copy
		clusters[server.clusterId].Servers[server.serverId] = copy
	}

	gExpose.Store(&fExpose{servers: servers, clusters: clusters})
}

func toServerExpose(server *fServer) *FServerExpose {
	return &FServerExpose{
		ServerId:   server.serverId,
		ClusterId:  server.clusterId,
		Population: server.population,
		CreatedDt:  server.createdDt,
	}
}

func toClusterExpose(cluster *fCluster) *FClusterExpose {
	return &FClusterExpose{
		ClusterId: cluster.clusterId,
		Servers:   make(map[cms.FServerId]*FServerExpose, len(cluster.servers)),
	}
}

func GetServerCreatedDt(serverId cms.FServerId) time.Time {
	extern := gExpose.Load()
	server, ok := extern.servers[serverId]
	if !ok {
		zapper.Error("GetServerCreatedDt: Server not found", "ServerId", serverId)
		return time.Time{}
	}
	return server.CreatedDt
}

func GetAge(serverId cms.FServerId, now time.Time) int {
	extern := gExpose.Load()
	server, ok := extern.servers[serverId]
	if !ok {
		zapper.Error("GetAge: Server not found", "ServerId", serverId)
		return 0
	}

	return CalcAge(server.CreatedDt, now)
}

func CalcAge(createdDt time.Time, now time.Time) int {
	resetCycleHour := gconf.ResetCycleHour

	getResetTime := func(t time.Time) time.Time {
		reset := timeop.TimeAtHour(t, resetCycleHour)
		if t.Before(reset) {
			reset = timeop.TimeAtHour(t.AddDate(0, 0, -1), resetCycleHour)
		}
		return reset
	}

	createResetTime := getResetTime(createdDt)
	nowResetTime := getResetTime(now)
	daysPassed := int(nowResetTime.Sub(createResetTime).Hours() / 24)

	if daysPassed < 0 {
		zapper.Info("CalcAge: Negative days passed", "CreatedDt", createdDt, "Now", now)
		return 1
	}
	return daysPassed + 1
}

func SetServerAgeForCheat(serverId cms.FServerId, targetAge int) {
	gMutex.Lock()
	defer gMutex.Unlock()

	server, ok := gServers[serverId]
	if !ok {
		zapper.Error("SetCreatedDtForCheat: Server not found", "ServerId", serverId)
		return
	}

	oldAge := CalcAge(server.createdDt, time.Now())
	if oldAge == targetAge {
		return
	}
	ageDiff := targetAge - oldAge

	newCreatedDt := server.createdDt.AddDate(0, 0, -ageDiff)
	server.createdDt = newCreatedDt

	expose()
}

func GetServer(serverId cms.FServerId) *FServerExpose {
	extern := gExpose.Load()
	server := extern.servers[serverId]
	return server
}

func GetLastServer() (cms.FServerId, cms.FClusterId) {
	gMutex.Lock()
	defer gMutex.Unlock()
	if gLastServer == nil {
		return cms.ServerIdInvalid, cms.ClusterIdInvalid
	}
	return gLastServer.serverId, gLastServer.clusterId
}
*/
