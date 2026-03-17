package session

import (
	"fmt"
	"fs1/botm/gconf"
	"fs1/common/random"
	"fs1/proto/botco"
	"net/http"
	"strconv"
	"sync"
	"sync/atomic"

	"github.com/gin-gonic/gin"
)

type FSession struct {
	id     uint64
	client *botco.FClient
}

type FManager struct {
	mutex    sync.RWMutex
	sessions map[uint64]*FSession
	nextSeq  atomic.Uint64
}

var gManager *FManager

func Init() {
	gManager = &FManager{
		sessions: make(map[uint64]*FSession),
	}
}

func Handler(c *gin.Context) {
	session := gManager.getByReq(c)

	c.Set(gconf.AppShortName, session)
	c.Next()
}

func AuthRequired(c *gin.Context) {
	session := Default(c)

	if session.id == 0 {
		c.Error(fmt.Errorf("invalid session"))
		c.AbortWithStatus(http.StatusUnauthorized)
		return
	}

	c.Next()
}

func Default(c *gin.Context) *FSession {
	return c.MustGet(gconf.AppShortName).(*FSession)
}

func (this *FSession) Id() uint64 {
	return this.id
}

func (this *FSession) Login(client *botco.FClient) {
	this.client = client
	this.id = gManager.genId()

	gManager.add(this)
}

func (this *FSession) Logout() {
	gManager.remove(this)
}

func (this *FManager) get(id uint64) (*FSession, bool) {
	this.mutex.RLock()
	defer this.mutex.RUnlock()

	session, ok := this.sessions[id]
	return session, ok
}

func (this *FManager) getByReq(c *gin.Context) *FSession {
	idStr, ok := getSessionIdByHeader(c)
	if !ok {
		return &FSession{}
	}

	id, err := strconv.ParseUint(idStr, 10, 64)
	if err != nil {
		return &FSession{}
	}

	if session, ok := this.get(id); !ok {
		return &FSession{}
	} else {
		return session
	}
}

func (this *FManager) add(session *FSession) {
	this.mutex.Lock()
	defer this.mutex.Unlock()

	this.sessions[session.id] = session
}

func (this *FManager) remove(session *FSession) bool {
	this.mutex.Lock()
	defer this.mutex.Unlock()

	if _, ok := this.sessions[session.id]; !ok {
		return false
	}

	delete(this.sessions, session.id)
	return true
}

func (this *FManager) genId() uint64 {
	seq := this.nextSeq.Add(1)
	salt := uint64(random.Uint32())
	return (salt << 32) | seq
}

func getSessionIdByHeader(c *gin.Context) (string, bool) {
	sessionId := c.Request.Header.Get(gconf.HeaderSessionIdKey)
	if len(sessionId) == 0 {
		return "", false
	}
	return sessionId, true
}
