package auth

// FS1: 이전 프로젝트 코드. CMS/Proto 타입 미구현으로 전체 주석 처리. 차후 복원 예정.

/*
import (
	"fs1/cms"
	"fs1/common/zapper"
	"fs1/lobbyd/gconf"
	"fs1/lobbyd/route/rtutil"
	"fs1/lobbyd/session"
	"fs1/lobbyd/social/server"
	"fs1/lobbyd/wdb"
	"fs1/proto/c2l"
	"fs1/proto/co"
	"fs1/proto/l2c"
	"fs1/serr"
	"net/http"
	"slices"

	"github.com/gin-gonic/gin"
)

func handleAuthGetUsers(c *gin.Context) {
	s := session.Default(c)

	packet := &c2l.FAuthGetUsers{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	// load from db
	users, err := wdb.GetUsers(s.AccountId())
	if err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
		return
	}

	servers := server.GetAll()
	playServers := make([]co.FPlayServer, 0, len(servers))
	for _, v := range servers {
		playServers = append(playServers, co.FPlayServer{
			ServerId:  v.ServerId,
			ClusterId: v.ClusterId,
		})
	}

	slices.SortFunc(playServers, func(a co.FPlayServer, b co.FPlayServer) int {
		return int(a.ServerId) - int(b.ServerId)
	})

	playServers = filterFirstClusterIfRestricted(playServers, users)

	lastServerId := cms.ServerIdInvalid
	lastClusterId := cms.ClusterIdInvalid

	if len(playServers) > 0 {
		lastServerId = playServers[len(playServers)-1].ServerId
		lastClusterId = playServers[len(playServers)-1].ClusterId
	}

	serverIdsToLog := make([]int, 0, len(playServers))
	for _, server := range playServers {
		serverIdsToLog = append(serverIdsToLog, int(server.ServerId))
	}

	// resp

	rtutil.Log(c, zapper.Ints("ServerIds", serverIdsToLog))

	out := &l2c.FAuthGetUsers{
		Users:       users,
		ServerId:    lastServerId,
		ClusterId:   lastClusterId,
		PlayServers: playServers,
	}
	c.JSON(http.StatusOK, out)
}

func filterFirstClusterIfRestricted(servers []co.FPlayServer, users []co.FUser) []co.FPlayServer {
	if !gconf.GameRule.RestrictChangeToFirstCluster {
		return servers
	}

	// filter playServers to include only servers in cluster 1 if the user has hero in cluster 1

	for _, user := range users {
		if user.ClusterId == 1 {
			return servers
		}
	}

	filtered := make([]co.FPlayServer, 0, len(servers))
	for _, server := range servers {
		if server.ClusterId != 1 {
			filtered = append(filtered, server)
		}
	}

	return filtered
}
*/
