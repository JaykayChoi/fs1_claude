package social

import (
	"fs1/lobbyd/social/friend"
	"fs1/lobbyd/social/server"
)

// type fMoveServerJob struct {
// 	userId         cms.FUserId
// 	sourceServerId int
// 	targetServerId int
// }

func Init() error {
	if err := server.Init(); err != nil {
		return err
	}

	// if err := lookup.Init(); err != nil {
	// 	return err
	// }

	// if err := guild.Init(); err != nil {
	// 	return err
	// }

	// if err := battlefield.Init(); err != nil {
	// 	return err
	// }

	if err := friend.Init(); err != nil {
		return err
	}

	// ranking.GNewGuildRank = guild.NewGuildRank
	// ranking.GNewGuildMemberScore = guild.NewGuildMemberScore
	// genv.GGetGuildIds = guild.GetGuildIds
	// genv.GGetGuildLv = guild.GetGuildLv
	// genv.GGetRankGuildFields = guild.GetRankGuildFields

	// if err := lookup.TryRestoreLookupFieldByCommandLine(); err != nil {
	// 	return fmt.Errorf("restore lookup field failed: %w", err)
	// }

	// if err := tryMoveServerByCommandLine(); err != nil {
	// 	return fmt.Errorf("move server failed: %w", err)
	// }

	// if err := tryIntegrateAllServersByCommandLine(); err != nil {
	// 	return fmt.Errorf("integrate all servers failed: %w", err)
	// }

	// return ranking.Init()

	return nil
}

func Shutdown() {
	// ranking.Shutdown()
}

// func tryMoveServerByCommandLine() error {
// 	if len(gconf.MoveServer) == 0 {
// 		return nil
// 	}

// 	var sourceServerId, targetServerId int

// 	n, err := fmt.Sscanf(gconf.MoveServer, "%d %d", &sourceServerId, &targetServerId)
// 	if err != nil {
// 		return fmt.Errorf("invalid move_server argument: %w", err)
// 	}

// 	if n != 2 {
// 		return fmt.Errorf("invalid move_server argument: expected 2 integers, got %d", n)
// 	}

// 	start := time.Now()
// 	zapper.Info("Moving users", "FromServer", sourceServerId, "ToServer", targetServerId)

// 	const query = `
// 	SELECT
// 		user_id
// 	FROM
// 		users
// 	WHERE
// 		server_flag & 1 = 1 AND server_id = ?
// 	`

// 	rows, err := wdb.GetDbe().Query(query, sourceServerId)
// 	if err != nil {
// 		return err
// 	}
// 	defer rows.Close()

// 	count := 0

// 	parallel := runtime.NumCPU()
// 	jobCh := make(chan *fMoveServerJob, parallel)
// 	wg := sync.WaitGroup{}
// 	var pJobErr atomic.Pointer[error]

// 	for i := 0; i < parallel; i++ {
// 		wg.Add(1)
// 		go func() {
// 			defer wg.Done()
// 			for job := range jobCh {
// 				err := moveServer(job)
// 				if err != nil {
// 					pJobErr.Store(&err)
// 				}
// 			}
// 		}()
// 	}

// 	for rows.Next() {
// 		var uid int
// 		err = rows.Scan(&uid)
// 		if err != nil {
// 			return err
// 		}

// 		jobCh <- &fMoveServerJob{
// 			userId:         cms.FUserId(uid),
// 			sourceServerId: sourceServerId,
// 			targetServerId: targetServerId,
// 		}

// 		count++

// 		if pJobErr.Load() != nil {
// 			break
// 		}
// 	}

// 	close(jobCh)
// 	wg.Wait()

// 	if err := pJobErr.Load(); err != nil {
// 		return *err
// 	}

// 	if err := rows.Err(); err != nil {
// 		return err
// 	}

// 	zapper.Info("Moved users", "FromServer", sourceServerId, "ToServer", targetServerId,
// 		"Count", count, "Duration", time.Since(start))

// 	os.Exit(0)

// 	return nil
// }

// func moveServer(job *fMoveServerJob) error {
// 	err := lookup.SaveIntServerId(job.userId, job.targetServerId)
// 	if err != nil {
// 		return fmt.Errorf("user %d: save server id failed: %w", job.userId, err)
// 	}

// 	return nil
// }

// func tryIntegrateAllServersByCommandLine() error {
// 	if !gconf.IntegrateAllServers {
// 		return nil
// 	}

// 	toServersMap := make(map[int]int)

// 	start := time.Now()
// 	zapper.Info("Integrating all servers")

// 	const query = `
// 	SELECT
// 		user_id, server_id
// 	FROM
// 		users
// 	WHERE
// 		server_flag & 1 = 1
// 	`

// 	rows, err := wdb.GetDbe().Query(query)
// 	if err != nil {
// 		return err
// 	}
// 	defer rows.Close()

// 	count := 0

// 	parallel := runtime.NumCPU()
// 	jobCh := make(chan *fMoveServerJob, parallel)
// 	wg := sync.WaitGroup{}
// 	var pJobErr atomic.Pointer[error]

// 	for i := 0; i < parallel; i++ {
// 		wg.Add(1)
// 		go func() {
// 			defer wg.Done()
// 			for job := range jobCh {
// 				err := moveServer(job)
// 				if err != nil {
// 					pJobErr.Store(&err)
// 				}
// 			}
// 		}()
// 	}

// 	for rows.Next() {
// 		var uid, sid int
// 		err = rows.Scan(&uid, &sid)
// 		if err != nil {
// 			return err
// 		}

// 		jobCh <- &fMoveServerJob{
// 			userId:         cms.FUserId(uid),
// 			sourceServerId: 0, // unused
// 			targetServerId: sid,
// 		}

// 		toServersMap[sid]++
// 		count++

// 		if pJobErr.Load() != nil {
// 			break
// 		}
// 	}

// 	close(jobCh)
// 	wg.Wait()

// 	if err := pJobErr.Load(); err != nil {
// 		return *err
// 	}

// 	if err := rows.Err(); err != nil {
// 		return err
// 	}

// 	for sid, cnt := range toServersMap {
// 		zapper.Info("Moved users", "ToServer", sid, "Count", cnt)
// 	}

// 	zapper.Info("Integrated all servers", "TotalCount", count, "Duration", time.Since(start))

// 	os.Exit(0)

// 	return nil
// }
