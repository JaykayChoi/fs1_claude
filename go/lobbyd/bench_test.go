package main

// FS1: 이전 프로젝트의 테스트 코드. 주석 처리된 패키지 의존으로 전체 주석 처리. 차후 복원 예정.

/*
import (
	"fmt"
	"fs1/cms"
	"fs1/common/random"
	"fs1/lobbyd/gconf"
	"fs1/lobbyd/genv"
	"fs1/lobbyd/social/ranking"
	"fs1/lobbyd/wdb"
	"fs1/lobbyd/wredis"
	"runtime"
	"sync"
	"testing"
	"time"
)

// go test -v -run=^$  -bench BenchmarkAdvRanking -timeout 0 .
//
// clear database before running the benchmark
//
// Mac M2 Pro (12 core) - 1_000_000 accounts
//
// BenchmarkAdvRanking
//     bench_test.go:62: Creating 1000000 test accounts winning random 1~100 stages
//     bench_test.go:89: Setup done in 7m50.831247417s
// BenchmarkAdvRanking/GetAdvRank
// BenchmarkAdvRanking/GetAdvRank-12         	       3	 370518917 ns/op (370ms)
// BenchmarkAdvRanking/GetAdvRankParallel
// BenchmarkAdvRanking/GetAdvRankParallel-12 	      56	  72006161 ns/op (72ms)
// BenchmarkAdvRanking/RedisGetAdvRank
// BenchmarkAdvRanking/RedisGetAdvRank-12    	   51439	     22611 ns/op (0.02ms)
// BenchmarkAdvRanking/RedisGetAdvRankParallel
// BenchmarkAdvRanking/RedisGetAdvRankParallel-12         	  111278	     10708 ns/op (0.1ms)
// BenchmarkAdvRanking/HybridGetAdvRank
// BenchmarkAdvRanking/HybridGetAdvRank-12                	    2146	   1765028 ns/op (1.7ms)
// BenchmarkAdvRanking/HybridGetAdvRankParallel
// BenchmarkAdvRanking/HybridGetAdvRankParallel-12        	   10000	    499742 ns/op (0.5ms)
//     bench_test.go:179: Tear-down done in 1m17.941714709s
// PASS
// ok  	fs1/lobbyd	590.563s
//
// --
//
// New version: database is not used for exact(no tie) ranking(HybridGetAdvRank)
//
// BenchmarkAdvRanking
//     bench_test.go:55: Creating 1000000 test accounts winning random 1~100 stages
//     bench_test.go:89: Setup done in 14m44.118660667s
// BenchmarkAdvRanking/GetAdvRank
// BenchmarkAdvRanking/GetAdvRank-12         	       1	6338060208 ns/op
// BenchmarkAdvRanking/GetAdvRankParallel
// BenchmarkAdvRanking/GetAdvRankParallel-12 	       1	8044694375 ns/op
// BenchmarkAdvRanking/RedisGetAdvRank
// BenchmarkAdvRanking/RedisGetAdvRank-12    	   49521	     23785 ns/op
// BenchmarkAdvRanking/RedisGetAdvRankParallel
// BenchmarkAdvRanking/RedisGetAdvRankParallel-12         	  105994	     11314 ns/op
// BenchmarkAdvRanking/HybridGetAdvRank
// BenchmarkAdvRanking/HybridGetAdvRank-12                	    8766	    181874 ns/op
// BenchmarkAdvRanking/HybridGetAdvRankParallel
// BenchmarkAdvRanking/HybridGetAdvRankParallel-12        	   16742	     89347 ns/op
//     bench_test.go:179: Tear-down done in 1m6.618810083s
// PASS
// ok  	fs1/lobbyd	1016.643s

const testServerId cms.FServerId = 1

func BenchmarkAdvRanking(b *testing.B) {
	const accountCount = 1_000_000
	// const accountCount = 10_000
	// const accountCount = 1_000
	const maxWinCount = 100

	if !isWdbClean() {
		b.Fatalf("database is not clean, reset it and run again")
	}

	// setup
	b.Logf("Creating %d test accounts winning random 1~%d stages", accountCount, maxWinCount)
	start := time.Now()

	oldPlayersPerServer := gconf.Var().AllocPlayersPerServer
	defer func() {
		gconf.Var().AllocPlayersPerServer = oldPlayersPerServer
	}()

	gconf.Var().AllocPlayersPerServer = accountCount + 1

	accounts := make([]cms.FAccountId, accountCount)
	userIds := make([]cms.FUserId, accountCount)
	errs := make([]error, accountCount)
	batchCount := accountCount / runtime.NumCPU()
	if batchCount == 0 {
		b.Fatalf("batchCount is 0")
	}

	var wg sync.WaitGroup
	for i := 0; i < accountCount; i += batchCount {
		wg.Add(1)
		go func(start int) {
			for j := 0; j < batchCount && start+j < accountCount; j++ {
				winCount := random.RangeInc(1, maxWinCount)
				accounts[start+j], userIds[start+j], errs[start+j] = prepareAdvRanking(winCount)
			}
			wg.Done()
		}(i)
	}
	wg.Wait()
	for i := 0; i < accountCount; i++ {
		if accounts[i] == cms.AccountIdInvalid {
			b.Fatalf("cannot create test account %d: %v", i, errs[i])
		}
	}
	b.Logf("Setup done in %v", time.Since(start))

	b.Run("GetAdvRank", func(b *testing.B) {
		for i := 0; i < b.N; i++ {
			index := random.Intn(accountCount)
			userId := userIds[index]
			rank, err := wdb.GetAdvRank(userId)
			if err != nil {
				b.Fatalf("cannot get adv rank: %v", err)
			}
			if rank.Rank < 0 || rank.Rank > accountCount {
				b.Fatalf("invalid rank %d", rank.Rank)
			}
		}
	})

	b.Run("GetAdvRankParallel", func(b *testing.B) {
		b.RunParallel(func(pb *testing.PB) {
			for pb.Next() {
				index := random.Intn(accountCount)
				userId := userIds[index]
				_, _ = wdb.GetAdvRank(userId)
			}
		})
	})

	// redis
	err := prepareWredis()
	if err != nil {
		b.Fatalf("cannot prepare redis: %v", err)
	}

	b.Run("RedisGetAdvRank", func(b *testing.B) {
		for i := 0; i < b.N; i++ {
			index := random.Intn(accountCount)
			userId := userIds[index]
			rank, err := wredis.ZRevRankWithScore(wredis.MakeAdvRankingKey(testServerId), userId)
			if err != nil {
				b.Fatalf("cannot get adv rank: %v", err)
			}
			if rank.Rank < 0 || rank.Rank > accountCount {
				b.Fatalf("invalid rank %d", rank.Rank)
			}
		}
	})

	b.Run("RedisGetAdvRankParallel", func(b *testing.B) {
		b.RunParallel(func(pb *testing.PB) {
			for pb.Next() {
				index := random.Intn(accountCount)
				userId := userIds[index]
				_, _ = wredis.ZRevRankWithScore(wredis.MakeAdvRankingKey(testServerId), userId)
			}
		})
	})

	// top 1% do not allow tie
	gconf.AdvRanking.BreakTieWithinRank = accountCount / 100
	if gconf.AdvRanking.BreakTieWithinRank == 0 {
		goto TEARDOWN
	}

	b.Run("HybridGetAdvRank", func(b *testing.B) {
		for i := 0; i < b.N; i++ {
			index := random.Intn(accountCount)
			userId := userIds[index]
			rank, err := ranking.GetAdvRank(userId, testServerId)
			if err != nil {
				b.Fatalf("cannot get adv rank: %v", err)
			}
			if rank.Rank < 0 || rank.Rank > accountCount {
				b.Fatalf("invalid rank %d", rank.Rank)
			}
		}
	})

	b.Run("HybridGetAdvRankParallel", func(b *testing.B) {
		b.RunParallel(func(pb *testing.PB) {
			for pb.Next() {
				index := random.Intn(accountCount)
				userId := userIds[index]
				_, _ = ranking.GetAdvRank(userId, testServerId)
			}
		})
	})

TEARDOWN:
	// tear-down
	start = time.Now()
	removeBenchAccounts()
	b.Logf("Tear-down done in %v", time.Since(start))
}

func isWdbClean() bool {
	const query = `SELECT COUNT(*) FROM adventures`

	var count int
	err := wdb.GetDbe().QueryRow(query).Scan(&count)
	if err != nil {
		return false
	}

	return count == 0
}

func prepareAdvRanking(winCount int) (cms.FAccountId, cms.FUserId, error) {
	accountId, userId, err := createTestAccount()
	if err != nil {
		return cms.AccountIdInvalid, cms.UserIdInvalid, err
	}

	nickname := random.Alphabet(12)

	err = wdb.RegisterNickname(userId, nickname, cms.DefaultChatProfileImageRow.No)
	if err != nil {
		return cms.AccountIdInvalid, cms.UserIdInvalid, fmt.Errorf("nickname: %v", err)
	}

	err = wdb.CreateHero(userId)
	if err != nil {
		return cms.AccountIdInvalid, cms.UserIdInvalid, fmt.Errorf("hero: %v", err)
	}

	if err = testGetCreateAdv(userId); err != nil {
		return cms.AccountIdInvalid, cms.UserIdInvalid, fmt.Errorf("create adv: %v", err)
	}

	if err = testStartAdv(userId); err != nil {
		return cms.AccountIdInvalid, cms.UserIdInvalid, fmt.Errorf("start adv: %v", err)
	}

	if err = testWinAdv(userId, winCount); err != nil {
		return cms.AccountIdInvalid, cms.UserIdInvalid, fmt.Errorf("win adv: %v", err)
	}

	if err = wdb.SetUserServerAndFlag(userId,
		testServerId, genv.ServerFlagRegisteredRanking); err != nil {
		return cms.AccountIdInvalid, cms.UserIdInvalid, fmt.Errorf("register server and ranking: %v", err)
	}

	return accountId, userId, nil
}

// it is not accurate but removing accounts one by one takes too much time
func removeBenchAccounts() {
	const query = `
	DELETE FROM %s WHERE account_id
		IN (SELECT account_id FROM accounts WHERE
		created_platform = "Bot" AND last_login_dt IS NULL)
	`
	wdb.GetDbe().Modify(fmt.Sprintf(query, "guests"))
	wdb.GetDbe().Modify(fmt.Sprintf(query, "nicknames"))
	wdb.GetDbe().Modify(fmt.Sprintf(query, "heroes"))
	wdb.GetDbe().Modify(fmt.Sprintf(query, "adventures"))
	wdb.GetDbe().Modify(`DELETE FROM accounts WHERE created_platform = "Bot"
		AND last_login_dt IS NULL`)
}

func prepareWredis() error {
	wredis.Del(wredis.MakeAdvRankingKey(testServerId))
	return ranking.ReloadRedisAdv()
}
*/
