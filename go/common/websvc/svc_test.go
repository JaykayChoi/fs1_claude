package websvc_test

import (
	"context"
	"io"
	"net"
	"net/http"
	"sync/atomic"
	"testing"
	"time"

	"github.com/gin-gonic/gin"
	"github.com/stretchr/testify/assert"
)

func TestContextDone(t *testing.T) {
	var doneCounter atomic.Int32

	// Create a new Gin router
	r := gin.Default()

	// Register an echo handler
	r.GET("/echo", func(c *gin.Context) {
		message := c.Query("message")
		c.String(http.StatusOK, message)
	})

	r.GET("/wait", func(c *gin.Context) {
		message := c.Query("message")

		ch := c.Request.Context().Done()
		if ch == nil {
			c.String(http.StatusInternalServerError, "no done channel")
			return
		}

		select {
		case <-ch:
			c.String(http.StatusRequestTimeout, "timeout")
			doneCounter.Add(1)
			return
		case <-time.After(5 * time.Second):
			c.String(http.StatusOK, message)
			return
		}
	})

	// Create a custom HTTP server
	server := &http.Server{
		Handler: r,
	}

	// Start the server in a separate goroutine
	listener, err := net.Listen("tcp", "127.0.0.1:0") // Use a random available port
	assert.NoError(t, err)
	defer listener.Close()

	go func() {
		// Serve returns http.ErrServerClosed on the deferred Shutdown below; that is the
		// normal graceful-shutdown signal, not a failure.
		if err := server.Serve(listener); err != nil && err != http.ErrServerClosed {
			assert.NoError(t, err)
		}
	}()
	defer func() {
		assert.NoError(t, server.Shutdown(context.Background()))
	}()

	// Get the server's address
	serverURL := "http://" + listener.Addr().String()

	// Create a custom HTTP client with a 1-second timeout
	client := &http.Client{
		Timeout: 1 * time.Second,
	}

	// Make a test HTTP request using the custom client
	resp, err := client.Get(serverURL + "/echo?message=hello")
	assert.NoError(t, err)

	defer resp.Body.Close()

	// Verify the response
	assert.Equal(t, http.StatusOK, resp.StatusCode)
	assert.Greater(t, resp.ContentLength, int64(0))

	var body []byte
	body, err = io.ReadAll(resp.Body)

	assert.NoError(t, err)
	assert.Equal(t, "hello", string(body))

	resp, err = client.Get(serverURL + "/wait?message=hello")
	assert.Error(t, err)

	time.Sleep(1 * time.Second)
	assert.Equal(t, int32(1), doneCounter.Load())
}
