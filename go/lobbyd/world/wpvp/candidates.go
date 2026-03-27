package wpvp

/*
import (
	"errors"
	"fmt"
	"fs1/cms"
	"fs1/common/container"
	"fs1/common/num"
	"fs1/common/random"
	"fs1/lobbyd/gconf"
	"fs1/lobbyd/genv"
	"fs1/lobbyd/session"
	"fs1/lobbyd/social/lookup"
	"fs1/lobbyd/social/ranking"
	"fs1/lobbyd/wdb"
	"fs1/lobbyd/world"
	"fs1/proto/co"
	"fs1/serr"
	"math"
	"slices"
	"time"
)

type fArenaCandiYard struct {
	s       *session.FSession
	arena   *genv.FArena
	rtype   cms.ERankingType
	myRank  *wdb.FClusterRank
	myScore int32
	listRow *cms.FArenaListRow
	total   int
	src     []*wdb.FClusterRank
	dst     []*wdb.FClusterRank
}

// out.RankingType is used as input
// out.MyRank is not set
func GetArenaCandidates(s *session.FSession, out *co.FArenaRanking) *serr.FError {
	rtype := out.RankingType
	myHero := s.Store().Hero
	myClusterId := myHero.RegServer.ClusterId
	myArena := myHero.Pvp.Arena

	if myArena.ResetCounter != world.ResetCounter(cms.ResetContentArenaWeekly) {
		return serr.New(serr.CodeContentReset, errors.New("arena reset"))
	}

	if !myArena.OppId.IsInvalid() {
		return serr.New(serr.CodeAlreadySelected, errors.New("candidate already selected"))
	}

	isPoolExpired := isCandiPoolExpired(myArena.CandiPoolTime)

	if myArena.CandiPool != nil && !isPoolExpired && myArena.RankingType == rtype {
		myScore := myArena.MyRank.Score
		listRow := cms.FindArenaListRow(rtype, myScore)
		myArena.Candidates = pickCandidatesFromPool(myArena.CandiPool, int(listRow.Total))
		out.MyRank = *myArena.MyRank
		out.TopTimeUs = cms.FI64Id(time.Now().Unix())
		out.TopRanking = myArena.Candidates
		return nil
	}

	myRank, err := ranking.GetClusterRank(s.UserId(), myClusterId, rtype, myArena.ResetCounter)
	if err != nil {
		return serr.New(serr.CodeGeneral, err)
	}

	myScore := int32(math.Round(myRank.Score))
	listRow := cms.FindArenaListRow(rtype, myScore)
	poolSize := calcArenaCandiPoolSize(listRow)

	clusterRanking := ranking.GetClusterRanking(myClusterId, rtype)

	yard := &fArenaCandiYard{
		s:       s,
		arena:   myArena,
		rtype:   rtype,
		myRank:  myRank,
		myScore: myScore,
		listRow: listRow,
		total:   poolSize,
		src:     clusterRanking.Top,
		dst:     make([]*wdb.FClusterRank, 0, poolSize),
	}

	if err := findArenaCandidates(yard); err != nil {
		return serr.New(serr.CodeGeneral, err)
	}

	myProtoRank := ToProtoArenaRank(myRank)

	myArena.RankingType = rtype
	myArena.MyRank = &myProtoRank
	myArena.CandiPool = container.TransformSlice(yard.dst, ToProtoArenaRank)
	myArena.Candidates = pickCandidatesFromPool(myArena.CandiPool, int(listRow.Total))
	myArena.CandiPoolTime = time.Now()

	out.MyRank = myProtoRank
	out.TopTimeUs = cms.FI64Id(time.Now().Unix())
	out.TopRanking = myArena.Candidates

	return nil
}

func GetArenaPlayerToEnter(myArena *genv.FArena, rtype cms.ERankingType,
	userId cms.FUserId, isRevenge bool) (*lookup.FPlayer, *serr.FError) {

	if isRevenge {
		myArena.RankingType = rtype
	} else if myArena.RankingType != rtype {
		return nil, serr.New(serr.CodeContentReset,
			fmt.Errorf("ranking type unexpected: %v(server) != %v", myArena.RankingType, rtype))
	}

	if myArena.ResetCounter != world.ResetCounter(cms.ResetContentArenaWeekly) {
		return nil, serr.New(serr.CodeContentReset, errors.New("arena reset"))
	}

	if !myArena.OppId.IsInvalid() {
		return nil, serr.New(serr.CodeAlreadySelected, errors.New("candidate already selected"))
	}

	if isRevenge {
		if !isRevengeTarget(myArena, userId) {
			return nil, serr.New(serr.CodeInvalidOpponent, errors.New("not a revenge target"))
		}
	} else {
		if indexArenaRanks(myArena.Candidates, userId) == -1 {
			return nil, serr.New(serr.CodePlayerNotFound, errors.New("no candidate"))
		}
	}

	lp, err := lookup.GetPlayer(userId)
	if err != nil {
		return nil, serr.New(serr.CodePlayerNotFound, err)
	}

	myArena.OppId = userId
	myArena.EnterTime = time.Now()

	return lp, nil
}

func findArenaCandidates(yard *fArenaCandiYard) error {
	return findArenaCandidatesAroundScoreWithFilter(yard)
}

func findArenaCandidatesAroundScoreWithFilter(yard *fArenaCandiYard) error {
	rematchCooldown := time.Duration(yard.listRow.ArenaListPackNoRow.RematchCooldown) * time.Second
	records := yard.arena.RankingRecords[yard.rtype]

	filteredSrc := make([]*wdb.FClusterRank, 0, len(yard.src))

	myIndex := -1
	deltaIndex := 0

FILTER:
	for i, rank := range yard.src {
		if rank.UserId == yard.s.UserId() {
			myIndex = i
			continue
		}

		if !gconf.CheatBypassArenaRestriction.Load() {
			for i := range records {
				if records[i].IsAttacked {
					continue
				}
				if records[i].Opponent.UserId != rank.UserId {
					continue
				}

				duration := time.Since(time.Unix(int64(records[i].Opponent.WinTimeUs), 0))
				if duration < rematchCooldown {
					if myIndex == -1 {
						deltaIndex++
					}
					continue FILTER
				}
			}
		}

		filteredSrc = append(filteredSrc, rank)
	}

	yard.src = filteredSrc
	myIndex = num.Max(-1, myIndex-deltaIndex)

	return findArenaCandidatesAroundScoreWithMyIndex(yard, myIndex)
}

func findArenaCandidatesAroundScore(yard *fArenaCandiYard) error {
	total := int(yard.listRow.Total) + 1 // +1 for myself

	if total <= 0 || len(yard.src) == 0 {
		return nil
	}

	// 내 위치를 찾기 위해 src를 순회
	myIndex := -1
	for i, rank := range yard.src {
		if rank.UserId == yard.s.UserId() {
			myIndex = i
			break
		}
	}

	findArenaCandidatesAroundScoreWithMyIndex(yard, myIndex)

	return nil
}

func findArenaCandidatesAroundScoreWithMyIndex(yard *fArenaCandiYard, myIndex int) error {
	total := yard.total

	// 내가 리스트에 없는 경우, 점수를 기준으로 적절한 위치 찾기
	if myIndex == -1 {
		for i, rank := range yard.src {
			if int32(math.Round(rank.Score)) <= yard.myScore {
				myIndex = i
				break
			}
		}
		if myIndex == -1 {
			myIndex = len(yard.src)
		}
	}

	// 나를 중심으로 앞뒤로 total개의 후보자 선택
	start := myIndex - (total / 2)
	end := start + total

	// 범위 조정
	if start < 0 {
		start = 0
		end = start + total
	}
	if end > len(yard.src) {
		end = len(yard.src)
		start = end - total
		if start < 0 {
			start = 0
		}
	}

	// 나를 제외한 후보자들을 dst에 추가
	for i := start; i < end; i++ {
		if yard.src[i].UserId != yard.myRank.UserId {
			yard.dst = append(yard.dst, yard.src[i])
			if len(yard.dst) == yard.total {
				break
			}
		}
	}

	return nil
}

func isValidArenaOpponent(myArena *genv.FArena, oppId cms.FUserId) bool {
	if indexArenaRanks(myArena.Candidates, oppId) != -1 {
		return true
	}

	return isRevengeTarget(myArena, oppId)
}

func isRevengeTarget(myArena *genv.FArena, oppId cms.FUserId) bool {
	records, ok := myArena.RankingRecords[myArena.RankingType]
	if !ok {
		return false
	}

	for i := len(records) - 1; i >= 0; i-- {
		record := &records[i]

		if record.Opponent.UserId != oppId {
			continue
		}

		return record.IsAttacked
	}

	return false
}

func indexArenaRanks(ranks []co.FArenaRank, userId cms.FUserId) int {
	for i := range ranks {
		if ranks[i].UserId == userId {
			return i
		}
	}
	return -1
}

func isCandiPoolExpired(poolTime time.Time) bool {
	timeout := time.Duration(gconf.Var().ArenaCandidatePoolExpireSec) * time.Second
	return time.Now().After(poolTime.Add(timeout))
}

// always return even number
func calcArenaCandiPoolSize(listRow *cms.FArenaListRow) int {
	multParam := gconf.Var().ArenaCandidatePoolSizeMultParam
	if multParam == 1.0 {
		return int(listRow.Total)
	}

	sizeFloat64 := float64(listRow.Total) * multParam
	rounded := int(math.RoundToEven(sizeFloat64))
	return rounded + (rounded & 1)
}

func pickCandidatesFromPool(pool []co.FArenaRank, count int) []co.FArenaRank {
	if len(pool) <= count {
		return pool
	}

	candidates := make([]co.FArenaRank, 0, count)

	halfPoolSize := len(pool) / 2
	halfCount := count / 2
	firstIndices := pickCandidatesFromHalfPool(pool[:halfPoolSize], halfCount)
	secondIndices := pickCandidatesFromHalfPool(pool[halfPoolSize:], count-halfCount)

	for _, index := range firstIndices {
		candidates = append(candidates, pool[index])
	}
	for _, index := range secondIndices {
		candidates = append(candidates, pool[halfPoolSize+index])
	}

	return candidates
}

func pickCandidatesFromHalfPool(pool []co.FArenaRank, count int) []int {
	if count <= 0 {
		return nil
	}

	// 인덱스 배열 생성
	indices := make([]int, len(pool))
	for i := range indices {
		indices[i] = i
	}

	if len(pool) <= count {
		return indices
	}

	// 랜덤하게 섞기 (Fisher-Yates shuffle)
	for i := len(indices) - 1; i > 0; i-- {
		j := random.Intn(i + 1)
		indices[i], indices[j] = indices[j], indices[i]
	}

	// count 개수만큼 선택하고 정렬
	slices.Sort(indices[:count])
	return indices[:count]
}
*/
