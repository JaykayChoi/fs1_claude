namespace FS1.Backend.Local
{
    /// <summary>
    /// 교역 시세(%) 도메인 튜닝 상수 우산 — localbackend 전용. go cvar <c>tradePricePercent</c> 의 미러:
    /// 공유(발전도/동접) + <see cref="Schedule"/>(주기 task: mean reversion) + <see cref="Impact"/>(매수/매도 인라인).
    ///
    /// go server는 cvar(fsnotify 핫리로드)로 런타임 조정하지만 localbackend(스팀 단일 플레이어)는 라이브
    /// 리로드가 없어 컴파일 타임 const로 둔다. SERVER-PARITY (INTENTIONAL DIVERGENCE): 저장/조정 방식만
    /// 다르고 공식(formula)은 미러. 값은 go <c>go/lobbyd/config/default_cvar.yml</c> 의 <c>tradePricePercent</c>
    /// 와 동일하게 유지할 것(값 분기 금지).
    ///
    /// 선택된 설계(mean reversion): 안정도=선형+시너지 / 동접 배수=기울기+클램프 / 당기는 방식=확률 편향.
    /// 항구별 입력은 여기 상수가 아니라 CMS/런타임 상태에 있다:
    /// 시세 밴드=Goods.Upper/LowerLimitPricePercent, TradePower=Port.TradePower, 상업 레벨=런타임(phase 5).
    /// </summary>
    public static class LocalTradePricePercentCvar
    {
        // 공유: 발전도(stability)/동접(ccuFactor). Schedule task + Impact 둘 다 사용.
        public const int CommerceWeight = 60;    // 안정도: 상업레벨 비중 (TradePowerWeight와 비율)
        public const int TradePowerWeight = 40;  // 안정도: TradePower 비중
        public const int SynLinWeight = 70;      // 안정도: 선형항 비중 (SynSynWeight와 합으로 정규화)
        public const int SynSynWeight = 30;      // 안정도: 시너지(곱)항 비중
        public const int CcuBase = 1000;         // 동접 배수 기준 인원 (이 값이면 ×1.0; localbackend는 단일 플레이어라 사실상 항상 기준)
        public const int CcuSlopeBp = 10000;     // 동접 민감도 (bp; 10000=기준대비 변화율 1:1)
        public const int CcuMinFactorBp = 5000;  // 동접 배수 하한 (bp; 5000=×0.5)
        public const int CcuMaxFactorBp = 20000; // 동접 배수 상한 (bp; 20000=×2.0)

        /// <summary>
        /// 주기 스케줄 잡(공용 트리거 + 하위 task). go <c>FTradePriceScheduleCvar</c> 미러.
        /// </summary>
        public static class Schedule
        {
            // 공용 wake-up cron — realmd(go) 전용. localbackend는 cron이 없고 catch-up으로 진행하므로 실제로
            // 쓰이지 않으며, go cvar `tradePricePercent.schedule.cron` 미러/참조용. 캐이던스는 LocalTradePricePercentCatchup.IntervalSec(=600, 10분).
            public const string Cron = "*/10 * * * *";

            /// <summary>
            /// 교역 이벤트(phase 5) task 고유 튜닝. go <c>FTradeEventCvar</c> 미러 (값 동일).
            /// MeanReversion 보다 먼저 수행(이벤트 발생/삭제만 결정; 시세는 MeanReversion 이 이벤트 밴드 내 랜덤으로 정함).
            /// 확률은 bp(1/10000): 10=0.1%, 8000=80%. localbackend 는 fire 당이 아니라 catch-up pass 당 1회 굴린다(catch-up 없음).
            /// </summary>
            public static class TradeEvent
            {
                public const int OccurProbBp = 10;    // (port,goods) 당 이벤트 발생 확률 (bp; 10=0.1%)
                public const int RetainProbBp = 8000; // 이미 발생한 이벤트가 이번 pass 에 유지될 확률 (bp; 8000=80%)

                // 4종 이벤트 시세 밴드[Lower,Upper]. 이벤트 활성 시 MeanReversion 이 이 밴드 내 랜덤으로 매 틱 재설정.
                public static class Soar  { public const int Lower = 130; public const int Upper = 200; } // 폭등
                public static class Slump { public const int Lower = 50;  public const int Upper = 80;  } // 폭락

                // 품귀: 시세 밴드 + 시장 판매 중인 상품(in-market)의 구매가능수량(buyableCount) 축소 배수.
                // BuyableMultBp 는 재입고 stock 에 곱하는 bp 배수(3000=×0.3). go FTradeShortageCvar 미러.
                public static class Shortage
                {
                    public const int Lower = 110;
                    public const int Upper = 180;
                    public const int BuyableMultBp = 3000; // 품귀 시 in-market stock 배수(bp; 3000=×0.3)
                }

                // 과잉: 시세 밴드 + 비시장 상품 매도 시 impact 과적용 배수 + 시장 판매 중인 상품의 구매가능수량 증가 배수.
                public static class Glut
                {
                    public const int Lower = 60;
                    public const int Upper = 90;
                    public const int ImpactMultBp = 20000;  // 비시장 매도 impact mag 배수(bp; 20000=×2.0)
                    public const int BuyableMultBp = 20000; // 과잉 시 in-market stock 배수(bp; 20000=×2.0)
                }
            }

            /// <summary>
            /// mean reversion task 고유 튜닝. go <c>FMeanReversionCvar</c> 미러 (값·캐이던스 동일).
            /// 캐이던스 스케일: 10분(시간당 6틱)이라 "시간당 1틱" 등가 기준과 회귀속도+노이즈가 둘 다 비슷하도록
            /// 이동량(StepSize)과 편향(ProbBase/ProbPortBonus/ProbPCap/ProbStepAsym)을 1/√6 로 스케일, ProbDistDiv 는 ×√6.
            /// 시간당 1틱 등가 기준값: StepSize 5 / ProbBase 55 / ProbDistDiv 2 / ProbPortBonus 30 / ProbPCap 92 / ProbStepAsym 4000.
            ///   → in-code normalization(D, 2번째 스케줄 task 시점)으로 가면 위 canonical 값으로 되돌리고 공식이 캐이던스 자동 환산.
            /// </summary>
            public static class MeanReversion
            {
                public const int StepSize = 2;         // 한 틱 랜덤 충격(이동) 기본 크기 S. ÷√6 캐이던스 스케일(원 5).
                public const int ProbBase = 52;        // 확률편향: 100쪽 기본 확률(%). 50기준 ÷√6 (원 55).
                public const int ProbDistDiv = 5;      // 확률편향: |편차| 나눔값 (상한 포화 방지). ×√6 (원 2).
                public const int ProbPortBonus = 12;   // 확률편향: 안정도·동접 확률 보너스 최대(%p). ÷√6 (원 30).
                public const int ProbPCap = 67;        // 확률편향: 100쪽 확률 상한(%). 50기준 ÷√6 (원 92).
                public const int ProbStepAsym = 1633;  // 확률편향: 이동량 비대칭 기준(bp). ÷√6 (원 4000).
                public const int ProbAsymCapBp = 9000; // 확률편향: 이동량 비대칭 상한(bp; away 음수 방지). 비스케일(안전레일; scaled asym 최대≈1633 ≪ 9000 이라 안 걸림).
            }
        }

        /// <summary>
        /// 거래량 즉시 반영(impact, phase 4): 매수/매도 인라인(스케줄 아님). 위 공유 발전도/동접 사용.
        /// go <c>FTradeImpactCvar</c> (cvar 위치 tradePricePercent.impact) 미러.
        /// </summary>
        public static class Impact
        {
            public const int DevSpreadBp = 30000;      // 발전도 안정화 폭 (bp; stability 1000일 때 devBp=10000+이 값)
            public const int DevImpactWeightBp = 7000; // 발전도 가중완화 (bp; 10000=완화없음, 작을수록 발전도 영향 약화)
            public const int VolBp = 10000;            // 거래량 민감도 (bp; 본식 분자 계수)
            public const int CoinDepth = 100000;       // 거래대금 깊이 (본식 분모 스케일; 클수록 충격 작아짐; >=1)
            public const int EdgeStartPercent = 20;    // 밴드 가장자리 감쇠 시작 여유 (%p; 남은 room이 이 값 미만이면 비례 감쇠; >=1)
            public const int ShapeScale = 5;           // 로그 곡선 스케일 (%p; 이 값 아래선 ~선형, 위로 갈수록 완만; >=1)
        }

        // 상업 레벨(PortLevel) exp 시간 감소(phase 6)는 시세 도메인이 아니라 invest 도메인이라
        // LocalTownCvar.PortLevelExpDecay 로 이동(go cvar 의 top-level invest 섹션 미러).
    }
}
