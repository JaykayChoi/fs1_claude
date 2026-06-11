package websvc

import (
	"context"
	"fmt"
	"fs1/common/zapper"
	"net"
	"net/http"
	"os"
	"os/signal"
	"runtime"
	"sync/atomic"
	"syscall"
	"time"

	"github.com/gin-gonic/gin"
)

type FDesc struct {
	Name              string
	BindAddr          string
	ShutdownTimeout   time.Duration
	ReadTimeout       time.Duration
	IdleTimeout       time.Duration
	ReadHeaderTimeout time.Duration
	MaxHeaderBytes    int
	PreAcceptQueue    int
	RecoveryHandler   gin.HandlerFunc
	MiddleWareCb      func(*gin.Engine)
	RouterCb          func(*gin.Engine)
}

type FWebSvc struct {
	FDesc
	srv      *http.Server
	engine   *gin.Engine
	listener *FParallelListener
}

type FAcceptRes struct {
	conn net.Conn
	err  error
}

type FParallelListener struct {
	net.Listener
	quitCh      chan struct{}
	acceptCh    chan *FAcceptRes
	isShutdown  atomic.Bool
	workerCount atomic.Int32
}

func Init(desc *FDesc) *FWebSvc {
	gin.SetMode(gin.ReleaseMode)

	r := gin.New()

	// pre-set top level handler of recovery
	if desc.RecoveryHandler != nil {
		r.Use(desc.RecoveryHandler)
	} else {
		r.Use(gin.Recovery())
	}

	return &FWebSvc{
		FDesc:  *desc,
		engine: r,
	}
}

func (this *FWebSvc) Engine() *gin.Engine {
	return this.engine
}

func (w *FWebSvc) Configure() {
	if w.MiddleWareCb != nil {
		w.MiddleWareCb(w.Engine())
	}
	if w.RouterCb != nil {
		w.RouterCb(w.Engine())
	}
}

// run endlessely until error happens
func (this *FWebSvc) Run() {
	server := &http.Server{
		Addr:              this.BindAddr,
		Handler:           this.engine,
		IdleTimeout:       this.IdleTimeout,
		ReadTimeout:       this.ReadTimeout,
		ReadHeaderTimeout: this.ReadHeaderTimeout,
		MaxHeaderBytes:    this.MaxHeaderBytes,
	}

	if err := server.ListenAndServe(); err != nil {
		zapper.Fatal("Web service failed", "Name", this.Name, "Error", err)
	}
}

// run until signal(usually Ctrl-C) is received
func (this *FWebSvc) RunUntilSiganl() {
	if err := this.goRun(); err != nil {
		zapper.Fatal("Cannot listen", "Service", this.Name, "Address", this.BindAddr, "Error", err)
	}

	zapper.Info("Ready", "Service", this.Name, "Address", this.BindAddr)

	this.waitAndShutdown(this.ShutdownTimeout)
}

func RunUntilSignal(svcs []*FWebSvc, preShutdownCb func()) {
	for _, svc := range svcs {
		if err := svc.goRun(); err != nil {
			zapper.Fatal("Cannot listen", "Service", svc.Name, "Address", svc.BindAddr)
		}
		zapper.Info("Ready", "Service", svc.Name, "Address", svc.BindAddr)
	}

	quit := make(chan os.Signal, 1)
	signal.Notify(quit, syscall.SIGINT, syscall.SIGTERM)
	s := <-quit

	if preShutdownCb != nil {
		preShutdownCb()
	}

	for _, svc := range svcs {
		timeout := svc.ShutdownTimeout

		zapper.Info("Shutting down", "Signal", s, "Timeout", timeout)

		// The context is used to inform the server it has 5 seconds to finish
		// the request it is currently handling
		ctx, cancel := context.WithTimeout(context.Background(), timeout)
		defer cancel()

		svc.shutdown(ctx)
		zapper.Info("Exit gracefully", "Name", svc.Name)
	}
}

// run asyncronously in go loop
// if error happens, the program is terminated
func (this *FWebSvc) goRun() error {
	this.srv = &http.Server{
		Addr:              this.BindAddr,
		Handler:           this.engine,
		IdleTimeout:       this.IdleTimeout,
		ReadTimeout:       this.ReadTimeout,
		ReadHeaderTimeout: this.ReadHeaderTimeout,
		MaxHeaderBytes:    this.MaxHeaderBytes,
	}

	ln, err := net.Listen("tcp", this.BindAddr)
	if err != nil {
		return err
	}

	this.listener = newParallelListener(ln, this.PreAcceptQueue)

	go func() {
		this.listener.goRun()
		if err := this.srv.Serve(this.listener); err != nil && err != http.ErrServerClosed {
			zapper.Fatal("Web service failed", "Name", this.Name, "Error", err)
		}
	}()

	return nil
}

func (this *FWebSvc) waitAndShutdown(timeout time.Duration) {
	// Wait for interrupt signal to gracefully shutdown the server with
	// a timeout of 5 seconds.
	quit := make(chan os.Signal, 1)
	// kill (no param) default send syscall.SIGTERM
	// kill -2 is syscall.SIGINT
	// kill -9 is syscall.SIGKILL but can't be catch, so don't need add it
	signal.Notify(quit, syscall.SIGINT, syscall.SIGTERM)
	s := <-quit

	zapper.Info("Shutting down", "Signal", s, "Timeout", timeout)

	// The context is used to inform the server it has 5 seconds to finish
	// the request it is currently handling
	ctx, cancel := context.WithTimeout(context.Background(), timeout)
	defer cancel()

	this.shutdown(ctx)

	zapper.Info("Exit gracefully")
}

// try shutdown gracefully, it returns after graceful shutdown
// it it cannnot, the program is terminated
func (this *FWebSvc) shutdown(ctx context.Context) {
	// A service whose goRun never ran has a nil srv (and nil listener); shutting
	// it down in the multi-service RunUntilSignal loop must not panic.
	if this.srv == nil {
		zapper.Warn("Bad shutdown request", "Name", this.Name)
		return
	}

	if this.listener != nil {
		this.listener.shutdown()
	}

	if err := this.srv.Shutdown(ctx); err != nil {
		zapper.Warn("Forced to shutdown", "Name", this.Name, "Error", err)
	}
}

func newParallelListener(l net.Listener, queueLen int) *FParallelListener {
	return &FParallelListener{
		Listener: l,
		acceptCh: make(chan *FAcceptRes, queueLen),
	}
}

func (this *FParallelListener) Accept() (net.Conn, error) {
	res, ok := <-this.acceptCh
	if !ok {
		// shutdown
		zapper.Debug("Accept channel is closed")
		return nil, fmt.Errorf("shutdown")
	}

	return res.conn, res.err
}

func (this *FParallelListener) goRun() {
	parallel := 1
	if cap(this.acceptCh) != 0 {
		parallel = runtime.GOMAXPROCS(0) / 2
		if parallel == 0 {
			parallel = 1
		}
	}

	for i := 0; i < parallel; i++ {
		go this.run()
	}
	zapper.Debug("Accept workers are started", "Count", parallel)
}

func (this *FParallelListener) run() {
	this.workerCount.Add(1)

	for {
		conn, err := this.Listener.Accept()

		if this.isShutdown.Load() {
			if conn != nil {
				conn.Close()
			}
			break
		}

		this.acceptCh <- &FAcceptRes{conn, err}
	}

	count := this.workerCount.Add(-1)
	if count == 0 {
		close(this.acceptCh)
		zapper.Debug("All accept workers are done")
	}
}

func (this *FParallelListener) shutdown() {
	this.isShutdown.Store(true)
}
