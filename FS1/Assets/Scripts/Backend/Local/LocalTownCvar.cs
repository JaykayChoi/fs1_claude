namespace FS1.Backend.Local
{
    /// <summary>
    /// 상업 투자(Invest) 도메인 튜닝 상수 우산 — localbackend 전용. go cvar 의 top-level <c>invest</c>
    /// 섹션(<c>tradePricePercent</c> 와 별개) 미러. invest 액션의 밸런스 스칼라(골드→point 환산·exp
    /// divisor·누적 상한)는 CMS Const 에 있고, 여기에는 <see cref="PortLevelExpDecay"/>(시간 감소 스케줄)만 둔다.
    ///
    /// go server는 cvar(핫리로드)로 조정하지만 localbackend(스팀 단일 플레이어)는 라이브 리로드가 없어
    /// 컴파일 타임 const로 둔다. SERVER-PARITY (INTENTIONAL DIVERGENCE): 저장/조정 방식(cvar 핫리로드 vs
    /// const)만 다르고 값은 go <c>go/lobbyd/config/default_cvar.yml</c> 의 <c>invest</c> 섹션(go
    /// <c>FInvestCvar</c>)과 동일하게 유지할 것(값 분기 금지). go/cvar 는 serverparity 스캔 범위 밖이라 prose 참조.
    /// </summary>
    public static class LocalTownCvar
    {
        /// <summary>
        /// 상업 레벨(PortLevel) exp 시간 감소(phase 6). go <c>FPortLevelExpDecayCvar</c>
        /// (cvar 위치 <c>invest.portLevelExpDecay</c>) 미러.
        ///
        /// go server는 시세 schedule(10분 mean reversion)과 별개의 전용 cron(8h, 하루 3회)으로 도는 realmd 잡으로
        /// 매 발화마다 모든 비정착 항구의 commerce exp 를 깎고 레벨을 재계산한다(invest 로 오른 exp 를 시간이
        /// 되돌린다). localbackend(스팀 단일 플레이어)는 cron 이 없어 LocalTradePricePercentCatchup 의 decay pass 가
        /// 자체 wall-clock 스탬프로 catch-up 한다. SERVER-PARITY (INTENTIONAL DIVERGENCE): 진행 방식(cron vs
        /// wall-clock)만 다르고 감소 공식(exp -= ceil(exp × permille / 1000))은 미러.
        ///
        /// <see cref="Permille"/> 는 go cvar 값 미러(값 분기 금지). <see cref="IntervalSec"/>/<see cref="MaxCatchupSteps"/>
        /// 는 go cvar 가 아니라 phase-2 의 <see cref="LocalTradePricePercentCatchup.IntervalSec"/>/
        /// <see cref="LocalTradePricePercentCatchup.MaxCatchupSteps"/> 처럼 C# code const(catch-up 캐이던스/상한)이다.
        /// </summary>
        public static class PortLevelExpDecay
        {
            public const int Permille = 1; // 발화당 exp 감소율 (permille; 1=0.001). exp -= ceil(exp × permille / 1000). go cvar 미러.

            // 감소 catch-up 캐이던스(초) — go 전용 cron "0 0,8,16 * * *"(8h 간격)과 동일한 주기로 1 cycle.
            // realmd cron 은 8h 마다 발화하므로 localbackend 는 floor(elapsed / 28800) cycle 을 적용한다.
            public const int IntervalSec = 28800; // 8h

            // 감소 catch-up 상한 — 한 번의 catch-up 에 최대 이만큼만 적용(로그인 비용 한정). 90 == 30일치(8h 사이클).
            // exp 는 0 을 향해 감소하므로 상한 초과분은 다음 catch-up 으로 이연되어 떨어지지 않는다(시세 catch-up 과 동일).
            public const int MaxCatchupSteps = 90;
        }
    }
}
