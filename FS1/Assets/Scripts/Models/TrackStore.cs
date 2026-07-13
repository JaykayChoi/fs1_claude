using System;
using System.Collections.Generic;
using FS1.Cms;
using FS1.Models.Application;
using FS1.Network;
using FS1.Network.Core;
using FS1.Network.Clients;
using FS1.Network.L2C;
using UnityEngine;

namespace FS1.Models
{
    // Track(메인 퀘스트 + play track) 서버 상태의 캐시이자 클라이언트 추적 허브 — FleetStore 패턴.
    // post-login 체인의 ReqTrackStatus 응답(L2C.TrackStatus)을 NetworkEventBus 로
    // 수신해 채워진다. Store 는 서버 응답 이외의 경로로 변형되지 않는다 (Steam localbackend도
    // LocalTrackBackend 가 같은 L2C 이벤트를 publish 하는 방식으로만 채운다).
    //
    // 추적 허브 역할: 메인 퀘스트 진행도는 두 종류다 — (a) 적립형(GetItem/PlayTrack)은
    // 서버가 TrackDiff/TrackStatus 로 누적값을 보내고, (b) current-state(HasItem/PlaceFacility)
    // 는 클라이언트의 ItemStore/FacilityStore 실 상태에서 파생된다. TrackStore 가 두 종류를
    // 통합해 매 dispatch 마다 ActiveQuestProgress 를 통째로(wholesale) 재계산·캐시하고, 단일
    // ProgressChanged 신호로 broadcast 한다. 이를 위해 IItemStore/IFacilityStore/IFleetStore/
    // ICrewStore/IAccountStore/ICmsProvider 를 READ-ONLY 로 주입받는다 (선례: FacilityStore 가 이미
    // IItemStore 를 주입 — DI 그래프는 ItemStore→FacilityStore→TrackStore 로 비순환; FleetStore/
    // CrewStore/AccountStore 추가도 비순환 — AccountStore 는 NetworkEventBus/ILobbyClient 만 의존하는
    // leaf 다). store→store CALL 은 하지 않고 read 만 한다. IAccountStore 는 ExpandTile(공관 확장
    // 횟수) current-state source — go 서버 GetNonAccumulatingValue 가 s.Store().User.
    // HomesteadExpansionCount 를 읽는 것의 클라 미러(AccountStore.HomesteadExpansionCount).
    public sealed class TrackStore : ITrackStore, IDisposable
    {
        private readonly NetworkEventBus eventBus;
        private readonly ILobbyClient lobby;
        private readonly IItemStore itemStore;
        private readonly IFacilityStore facilityStore;
        private readonly IFleetStore fleetStore;
        private readonly ICrewStore crewStore;
        private readonly IAccountStore accountStore;
        private readonly ICmsProvider cms;
        private readonly IReadOnlyUiViewState uiViewState;

        private List<PlayTrack> playTracks = new();

        public MainQuest MainQuest { get; private set; }
        public IReadOnlyList<PlayTrack> PlayTracks => playTracks;
        public int DailyResetTimer { get; private set; }

        // 활성 메인 퀘스트의 통합 진행도 캐시. 모든 dispatch 직전에 ComputeActiveProgress() 로
        // 재계산되어 저장된다 (recompute-on-read 금지) — ProgressChanged 시점에 항상 일관된 스냅샷.
        public int ActiveQuestProgress { get; private set; }

        // 순수 판정 — 백엔드 호출/변형 없음. MainQuestAutoFinishService 가 매 신호마다 읽어 무음
        // 완료(complete) 호출 여부를 결정한다. CMS row 가 없으면(stale/마지막 퀘스트) false.
        public bool IsActiveMainQuestAutoFinishCompletable
        {
            get
            {
                MainQuest mq = MainQuest;
                if (mq == null || mq.Rewarded)
                {
                    return false;
                }
                CmsMainQuestRow row = cms.GetMainQuest(mq.No);
                if (row == null)
                {
                    return false;
                }
                return row.IsAutoFinishOnComplete && ActiveQuestProgress >= row.QuestCount;
            }
        }

        public event Action Loaded;
        public event Action MainQuestChanged;
        public event Action ProgressChanged;

        public TrackStore(
            NetworkEventBus eventBus, ILobbyClient lobby,
            IItemStore itemStore, IFacilityStore facilityStore,
            IFleetStore fleetStore, ICrewStore crewStore,
            IAccountStore accountStore, ICmsProvider cms,
            IReadOnlyUiViewState uiViewState)
        {
            this.eventBus = eventBus;
            this.lobby = lobby;
            this.itemStore = itemStore;
            this.facilityStore = facilityStore;
            this.fleetStore = fleetStore;
            this.crewStore = crewStore;
            this.accountStore = accountStore;
            this.cms = cms;
            this.uiViewState = uiViewState;
            eventBus.Subscribe<TrackStatus>(HandleTrackStatus);
            eventBus.Subscribe<TrackMainQuestAccept>(HandleMainQuestAccept);
            eventBus.Subscribe<TrackMainQuestReward>(HandleMainQuestReward);
            eventBus.Subscribe<TrackMainQuestComplete>(HandleMainQuestComplete);
            eventBus.Subscribe<TrackDiffEvent>(HandleTrackDiff);
            // current-state 진행도 source — item/facility/fleet cargo 변경 시 progress 만 재계산·broadcast.
            // (store→store CALL 아님; 핸들러 안에서 read-only 로 store 들을 조회할 뿐.)
            itemStore.ItemsChanged += OnItemsChanged;
            facilityStore.FacilityUpdated += OnFacilityUpdated;
            // HasCargo current-state source: cargo move(load/unload) 시 fleet 화물이 바뀐다.
            fleetStore.FleetCargoChanged += OnFleetCargoChanged;
            // ArrivePort current-state source: 함대 도착/이동 시 FleetStore 가 FleetTargetUpdated 를
            // 발화한다(HandleFleetArrive → ApplySingleFleetReply 가 정박 위치 커밋 후 발화). 정박
            // 순간 ArrivePort 진행도(IsDockedAtPort)가 재계산되도록 구독한다 — 이게 없으면 도착해도
            // ActiveQuestProgress 가 stale 0 이라 퀘스트가 Completable 로 안 잡힌다.
            fleetStore.FleetTargetUpdated += OnFleetTargetUpdated;
            // crew-type HasItem current-state source: 동료 고용 시 CrewStore 가 Loaded 를 발화한다
            // (HandleCrewHire). 고용 순간 HasItem(crew) 진행도가 재계산되도록 구독한다.
            crewStore.Loaded += OnCrewChanged;
            // ExpandTile current-state source: 공관 확장 시 AccountStore 가 HomesteadExpansionCountChanged
            // 를 발화한다(HandleExpandTile, L2C.ExpandTile 응답 반영). 확장 순간 ExpandTile 진행도가
            // 재계산되도록 구독한다 — OnItemsChanged 와 동일 형태(현재상태 tick).
            accountStore.HomesteadExpansionCountChanged += OnExpansionCountChanged;
            // UI 뷰 열림/닫힘도 current-state source — EnterInn 류(뷰가 열리면 완료)의 진행도가
            // 여기서 재계산된다. ItemsChanged/FacilityUpdated 와 동급(수동 lookup 아님).
            uiViewState.Changed += OnUiViewChanged;
            lobby.OnSessionExpired += HandleSessionExpired;
        }

        public void Dispose()
        {
            eventBus.Unsubscribe<TrackStatus>(HandleTrackStatus);
            eventBus.Unsubscribe<TrackMainQuestAccept>(HandleMainQuestAccept);
            eventBus.Unsubscribe<TrackMainQuestReward>(HandleMainQuestReward);
            eventBus.Unsubscribe<TrackMainQuestComplete>(HandleMainQuestComplete);
            eventBus.Unsubscribe<TrackDiffEvent>(HandleTrackDiff);
            itemStore.ItemsChanged -= OnItemsChanged;
            facilityStore.FacilityUpdated -= OnFacilityUpdated;
            fleetStore.FleetCargoChanged -= OnFleetCargoChanged;
            fleetStore.FleetTargetUpdated -= OnFleetTargetUpdated;
            crewStore.Loaded -= OnCrewChanged;
            accountStore.HomesteadExpansionCountChanged -= OnExpansionCountChanged;
            uiViewState.Changed -= OnUiViewChanged;
            lobby.OnSessionExpired -= HandleSessionExpired;
        }

        public void Clear()
        {
            MainQuest = null;
            playTracks = new List<PlayTrack>();
            DailyResetTimer = 0;
            // 진행도 캐시도 초기화하고 consumer(MainViewModel)가 placeholder 로 리셋되도록 broadcast.
            ActiveQuestProgress = 0;
            ProgressChanged?.Invoke();
        }

        private void HandleTrackStatus(TrackStatus data)
        {
            // status 응답은 전체 스냅샷 — 통째로 교체한다.
            MainQuest = data.MainQuest;
            playTracks = data.PlayTracks ?? new List<PlayTrack>();
            DailyResetTimer = data.DailyResetTimer;
            // 상태 적용 후 진행도 재계산 → 신호 발화 순서 (캐시가 항상 최신 스냅샷).
            ActiveQuestProgress = ComputeActiveProgress();
            Loaded?.Invoke();
            // 정체성 경로 — chaining: MainQuestChanged AND ProgressChanged 둘 다 발화.
            MainQuestChanged?.Invoke();
            ProgressChanged?.Invoke();
        }

        // NOTE: accept/reward 의 Store 갱신 경로는 온라인/localbackend가 의도적으로 다르다.
        // 온라인은 이 개별 핸들러들(서버 응답 패킷)로 MainQuest 만 갱신하고, localbackend
        // LocalTrackBackend 는 전체 TrackStatus 스냅샷을 publish 해 HandleTrackStatus 로
        // 들어온다 (그래서 localbackend에서만 Loaded 가 추가 발화). 최종 MainQuest 상태는 양쪽이
        // 수렴하므로 한쪽을 "통일"하려면 Loaded 의미론과 아래 null 가드를 함께 검토할 것.
        private void HandleMainQuestAccept(TrackMainQuestAccept data)
        {
            // accept 응답은 전이 후 메인 퀘스트 스냅샷 (ready → in_progress).
            MainQuest = data.MainQuest;
            ActiveQuestProgress = ComputeActiveProgress();
            MainQuestChanged?.Invoke();
            ProgressChanged?.Invoke();
        }

        private void HandleMainQuestReward(TrackMainQuestReward data)
        {
            // 서버 RewardMainQuest 미러: rewarded=true 는 마지막 퀘스트 완료(머무름),
            // false 는 다음 퀘스트로 전진(카운트 리셋 + 응답 State = 새 퀘스트의 연출 게이트).
            if (MainQuest == null)
            {
                return;
            }

            if (data.Rewarded)
            {
                MainQuest.Rewarded = true;
            }
            else
            {
                MainQuest = new MainQuest
                {
                    No = data.NewMainQuestNo,
                    Count = 0,
                    Rewarded = false,
                    State = data.State,
                };
            }
            ActiveQuestProgress = ComputeActiveProgress();
            MainQuestChanged?.Invoke();
            ProgressChanged?.Invoke();
        }

        // 서버 /track/mainquest/complete 미러 — reward 와 동일 전진(보상 아이템만 없음).
        // 온라인 전용 경로: localbackend는 reward/accept 와 같이 전체 TrackStatus 스냅샷으로
        // 들어온다(HandleTrackStatus). rewarded=true 는 마지막 퀘스트 완료(머무름),
        // false 는 다음 퀘스트로 전진(카운트 리셋 + 응답 State = 새 퀘스트의 연출 게이트).
        private void HandleMainQuestComplete(TrackMainQuestComplete data)
        {
            if (MainQuest == null)
            {
                return;
            }

            if (data.Rewarded)
            {
                MainQuest.Rewarded = true;
            }
            else
            {
                MainQuest = new MainQuest
                {
                    No = data.NewMainQuestNo,
                    Count = 0,
                    Rewarded = false,
                    State = data.State,
                };
            }
            ActiveQuestProgress = ComputeActiveProgress();
            MainQuestChanged?.Invoke();
            ProgressChanged?.Invoke();
        }

        // Accumulating-progress delta that rides an acquisition response (facility buy /
        // produced-item collect / harvest-all / mail receive / cheat item). Published by
        // NetworkClientBase.DispatchResponseEffects online and by the localbackend LocalBackends
        // on the same NetworkEventBus, so this is the SINGLE merge path for both modes.
        //
        // Semantics (mirror the server's ApplyTrackDiff — japchae TrackStore::ApplyTrackDiff):
        //  - PlayTracks: merge by Key. An existing key's Value is REPLACED with the diff's
        //    value (the server sends the post-accumulation absolute value, not an increment);
        //    a new key is appended. Keys absent from the diff are left untouched (a diff is
        //    partial — only what ticked this acquisition).
        //  - MainQuest: update ONLY Count. The diff carries the new accumulating count for the
        //    current quest; identity (No), State, and Rewarded are quest-lifecycle fields that
        //    transition ONLY through accept/reward, never a diff. If the diff's MainQuest names
        //    a different quest than the cached one (e.g. a stale/cross-quest delta), we ignore
        //    the count update rather than corrupt the active quest — the next status/reward
        //    snapshot reconciles. A null cached MainQuest (pre-first-status) also skips.
        // Fires ONLY ProgressChanged (not MainQuestChanged) — a diff never changes quest
        // identity, so the predialogue gate (on MainQuestChanged) must not see it. MainViewModel
        // re-renders the quest count from ActiveQuestProgress with NO status re-fetch.
        //
        // Dual ItemDiff+TrackDiff note: an acquisition response can carry BOTH an ItemDiff and a
        // TrackDiff; NetworkClientBase publishes them as SEPARATE ItemDiffEvent + TrackDiffEvent,
        // so TrackStore recomputes+fires ProgressChanged once per event → two ProgressChanged for
        // such an acquisition. This is harmless: ComputeActiveProgress() is a wholesale recompute
        // over the live caches, so it is idempotent and order-independent (ItemDiff-then-TrackDiff
        // and TrackDiff-then-ItemDiff converge to the same ActiveQuestProgress).
        private void HandleTrackDiff(TrackDiffEvent data)
        {
            TrackDiff diff = data?.TrackDiff;
            if (diff == null)
            {
                return;
            }

            // No-op on an empty diff (no play-track keys AND no real main quest). The server
            // field is a value-type co.FTrackDiff without omitempty (mirrors ItemDiff), so a
            // no-change response still carries a present-but-empty object — emptiness, not
            // null, is the "nothing changed" signal. NetworkClientBase already skips
            // publishing empties; this guard keeps the no-op invariant if anything ever
            // publishes one directly, so we never fire ProgressChanged for nothing.
            bool hasPlayTracks = diff.PlayTracks != null && diff.PlayTracks.Count > 0;
            bool hasMainQuest = diff.MainQuest != null && diff.MainQuest.No.Value != 0;
            if (!hasPlayTracks && !hasMainQuest)
            {
                return;
            }

            if (diff.PlayTracks != null)
            {
                foreach (PlayTrack incoming in diff.PlayTracks)
                {
                    if (incoming == null)
                    {
                        continue;
                    }
                    MergePlayTrack(incoming);
                }
            }

            // Accumulating main-quest count advance. Only touch Count, and only when the diff
            // refers to the quest we currently hold (No match) — see method comment.
            if (diff.MainQuest != null && MainQuest != null &&
                diff.MainQuest.No.Value == MainQuest.No.Value)
            {
                MainQuest.Count = diff.MainQuest.Count;
            }

            ActiveQuestProgress = ComputeActiveProgress();
            ProgressChanged?.Invoke();
        }

        // Current-state quests (HasItem/PlaceFacility) derive progress from the live item /
        // facility caches, which change WITHOUT any server track event. Recompute the unified
        // progress wholesale and broadcast ONLY ProgressChanged (a tick never changes quest
        // identity, so the predialogue gate on MainQuestChanged must not be triggered). The
        // recompute is unconditional + idempotent — no "which type is active" branching here;
        // an accumulating quest simply recomputes to the same cached MainQuest.Count.
        private void OnItemsChanged()
        {
            ActiveQuestProgress = ComputeActiveProgress();
            ProgressChanged?.Invoke();
        }

        private void OnFacilityUpdated()
        {
            ActiveQuestProgress = ComputeActiveProgress();
            ProgressChanged?.Invoke();
        }

        // Fleet cargo moved (load/unload) — HasCargo current-state source. Same shape as
        // OnFacilityUpdated. (ArrivePort fleet-arrival and crew-type HasItem each have their own
        // dedicated recompute trigger now — OnFleetTargetUpdated / OnCrewChanged below.)
        private void OnFleetCargoChanged()
        {
            ActiveQuestProgress = ComputeActiveProgress();
            ProgressChanged?.Invoke();
        }

        // Fleet arrived / moved (FleetStore.FleetTargetUpdated) — ArrivePort current-state source.
        // On dock, GetNonAccumulatingValue(ArrivePort) flips 0→1, so recompute + broadcast. Fires on
        // every fleet target change (move command too), not just arrival; the wholesale recompute is
        // cheap + idempotent, so over-firing is harmless. ONLY ProgressChanged (a tick never changes
        // quest identity — the predialogue gate on MainQuestChanged must not see it).
        private void OnFleetTargetUpdated()
        {
            ActiveQuestProgress = ComputeActiveProgress();
            ProgressChanged?.Invoke();
        }

        // Crew acquired / changed (CrewStore.Loaded — raised by HandleCrewHire on hire and by the
        // initial CrewStatus load) — crew-type HasItem current-state source. Same shape; recompute so
        // a just-hired crew advances a HasItem(crew) quest (e.g. MQ7) the instant it lands.
        private void OnCrewChanged()
        {
            ActiveQuestProgress = ComputeActiveProgress();
            ProgressChanged?.Invoke();
        }

        // 공관 확장 횟수 변경(AccountStore.HomesteadExpansionCountChanged — HandleExpandTile 발화)
        // — ExpandTile current-state source. 확장 순간 GetNonAccumulatingValue(ExpandTile) 값이
        // 늘어나므로 재계산 + broadcast. OnItemsChanged 와 동일 형태(현재상태 tick, ONLY ProgressChanged
        // — tick 은 quest 정체성을 바꾸지 않으므로 MainQuestChanged 게이트를 건드리면 안 된다).
        private void OnExpansionCountChanged()
        {
            ActiveQuestProgress = ComputeActiveProgress();
            ProgressChanged?.Invoke();
        }

        // UI 뷰(HUD/팝업) 열림/닫힘 시 진행도 재계산 — EnterInn 은 GetNonAccumulatingValue 가
        // uiViewState.IsOpen 을 pull 하고, EnterAuction 은 뷰 오픈 순간 mq.Count 를 래치한다.
        // OnItemsChanged 와 동일 형태(현재상태 tick).
        private void OnUiViewChanged()
        {
            // 래치를 재계산 전에 돌린다 — ComputeActiveProgress 가 갱신된 mq.Count 를 읽도록.
            LatchEnterAuctionOnOpen();
            ActiveQuestProgress = ComputeActiveProgress();
            ProgressChanged?.Invoke();
        }

        // 거래소(auction) HUD 가 열리는 순간 활성 EnterAuction 퀘스트의 count 를 QuestCount 로 래치한다
        // — 사용자 요구: "거래소 UI 를 열면 TrackStore 의 main quest 메모리를 변경해 퀘스트 카운트를 1 로".
        // EnterInn(Inn) 은 auto-finish 라 뷰가 열린 순간 무음 완료되지만, 거래소 퀘스트(No.14)는 보상이
        // 걸린 reward 퀘스트라 플레이어가 직접 클레임해야 한다. current-state(뷰 열림=1/0)로 두면
        // 전체화면 focused-overlay 인 거래소 HUD 를 닫는 순간 값이 0 으로 떨어져(퀘스트 섹션이 오버레이에
        // 가려 열린 동안엔 클레임 불가) 영영 클레임할 수 없다 — "프로그래스바가 올라갔다 내려가는" 증상.
        // 그래서 뷰 오픈 순간의 값을 mq.Count 에 영구 기록(래치)해, HUD 를 닫아도 1/1 Completable 이
        // 유지되도록 한다. 서버(go + localbackend)는 EnterAuction 을 항상 완료(GetNonAccumulatingValue=1)로
        // 보므로 이 래치는 순수 클라 표시/클레임 게이팅용이고, reward 요청 시 서버가 항상 완료 처리한다.
        // 보상 자동수령은 하지 않는다 — 클레임은 플레이어 몫(MainViewModel.ClaimMainQuestAsync).
        //
        // Store-순수성 참고: 평소 Store 는 서버 이벤트로만 변형되지만, 이 한 곳은 예외로 클라 UI 이벤트가
        // mq.Count 를 래치한다(HandleTrackDiff 가 Count 를 갱신하는 것과 같은 필드). 서버 권위값(0)과
        // 어긋나지만 서버가 EnterAuction 을 항상 완료로 보므로 desync 문제가 없고, 클레임/재로그인 시
        // 서버 스냅샷이 이 값을 덮어쓴다.
        private void LatchEnterAuctionOnOpen()
        {
            MainQuest mq = MainQuest;
            if (mq == null || mq.Rewarded)
            {
                return;
            }
            if (!uiViewState.IsOpen(EUiView.Auction))
            {
                return;
            }
            CmsMainQuestRow row = cms.GetMainQuest(mq.No);
            if (row == null || row.TrackingType != ETrackingType.EnterAuction)
            {
                return;
            }
            if (mq.Count < row.QuestCount)
            {
                mq.Count = row.QuestCount;
            }
        }

        // Non-accumulating value evaluator for a single (type, cond1, cond2). Pure read over the
        // source stores — no UI, no mutation. Mirrors the server `wtrack.GetNonAccumulatingValue`
        // by name + switch shape (logic is duplicated across Go/C# by necessity; both are modeled
        // on old_japchae `UTrackStore::GetNonAccumulatingValue`). UsePlayTrack is NOT handled here
        // (its value comes from PlayTracks inside ComputeActiveProgress). All non-accumulating types
        // are implemented (HasItem covers crew/facility items via the cms item backref).
        public int GetNonAccumulatingValue(ETrackingType type, int cond1, int cond2)
        {
            switch (type)
            {
                case ETrackingType.HasItem:
                {
                    // Default/Goods items live in the inventory; crew/facility-type items do NOT — they are
                    // routed to crew/facility stores. Resolve those via the cms item backref (slot [0] — a
                    // backref list, but a crew/facility item maps to exactly one no). Mirrors server.
                    CmsItemRow row = cms.GetItem(cond1);
                    if (row != null && ItemTypeEx.IsFacilityType(row.ItemType))
                    {
                        if (row.FacilityNoRows == null || row.FacilityNoRows.Count == 0)
                        {
                            return 0;
                        }
                        // Owned facilities of FacilityNo[0], ANY state — canonical IFacilityStore.CountByNo
                        // (the server len(MapByFacilityNo[no]) mirror; same count the facility Buy cap uses).
                        return facilityStore.CountByNo(new FacilityNo(row.FacilityNoRows[0].No));
                    }
                    if (row != null && ItemTypeEx.IsCrewType(row.ItemType))
                    {
                        if (row.CrewNoRows == null || row.CrewNoRows.Count == 0)
                        {
                            return 0;
                        }
                        int crewNo = row.CrewNoRows[0].No;
                        foreach (Crew crew in crewStore.Crews)
                        {
                            if (crew.No.Value == crewNo)
                            {
                                return 1;
                            }
                        }
                        return 0;
                    }
                    // Default/Goods/Material — existing inventory path.
                    // GetItemAmount is long; clamp to int range before narrowing. A HasItem quest on
                    // a high-cap item (e.g. Money) with a >int.MaxValue holding would otherwise wrap
                    // to a negative int and read as incomplete (current >= target fails). Quest
                    // targets (QuestCount) are int, so clamping to int is lossless for the check.
                    long amount = itemStore.GetItemAmount(new ItemNo(cond1));
                    return amount > int.MaxValue ? int.MaxValue : (int)amount;
                }

                case ETrackingType.PlaceFacility:
                {
                    // Current-state: count the user's PLACED (state >= Placed) facilities whose
                    // facility_no matches cond1 — mirrors the server's PlaceFacility check.
                    int placed = 0;
                    foreach (Facility f in facilityStore.Facilities)
                    {
                        if (f.No.Value == cond1 && f.State >= EFacilityState.Placed)
                        {
                            placed++;
                        }
                    }
                    return placed;
                }

                case ETrackingType.Production:
                {
                    // count facilities running recipe cond1 with a crew assigned (mirrors server Production).
                    int producing = 0;
                    foreach (Facility f in facilityStore.Facilities)
                    {
                        if (f.ProductionNo.Value == cond1 && f.AssignedCrewNo.Value != 0)
                        {
                            producing++;
                        }
                    }
                    return producing;
                }

                case ETrackingType.ArrivePort:
                {
                    // 1 if FirstFleet is docked at cms port cond1, else 0. Reuses the existing client dock helper.
                    Fleet first = fleetStore.FirstFleet;
                    CmsPortRow port = cms.GetPort(cond1);
                    if (first == null || port == null)
                    {
                        return 0;
                    }
                    return FleetDockStatus.IsDockedAtPort(first, port.PosX, port.PosY) ? 1 : 0;
                }

                case ETrackingType.HasCargo:
                {
                    // amount of item cond1 in the cargo of the fleet at INDEX cond2 (NOT FirstFleet).
                    Fleet fleet = FindFleetByIdx(cond2);
                    if (fleet == null || fleet.Cargos == null)
                    {
                        return 0;
                    }
                    long amount = 0;
                    foreach (FleetCargo c in fleet.Cargos)
                    {
                        if (c.ItemNo.Value == cond1)
                        {
                            amount = c.Amount;
                            break;
                        }
                    }
                    return amount > int.MaxValue ? int.MaxValue : (int)amount;
                }

                case ETrackingType.ExpandTile:
                    // current-state: 공관 소유지 확장 횟수. go 서버 GetNonAccumulatingValue 가
                    // s.Store().User.HomesteadExpansionCount 를 읽는 것의 클라 미러 —
                    // AccountStore 가 Login/L2C.ExpandTile 로 캐시하는 서버 권위값을 그대로 읽는다
                    // (cond1/cond2 미사용; 목표치는 QuestCount).
                    return accountStore.HomesteadExpansionCount;

                case ETrackingType.EnterInn:
                    return uiViewState.IsOpen(EUiView.Inn) ? 1 : 0;
                // EnterAuction 은 여기(current-state)에서 처리하지 않는다 — 거래소 퀘스트(No.14)는
                // 보상이 걸린 reward 퀘스트라 플레이어가 직접 클레임해야 하는데, current-state(뷰
                // 열림=1/0)로 두면 전체화면 focused-overlay 인 거래소 HUD 를 닫는 순간 값이 0 으로
                // 떨어져 영영 클레임할 수 없다. 대신 뷰 오픈 순간 mq.Count 에 값을 래치하고
                // (LatchEnterAuctionOnOpen) ComputeActiveProgress 가 그 count 를 읽는다.
                default:
                    return 0;
            }
        }

        // Unified progress numerator for the active main quest, across all tracking types.
        // Mirrors the server classification (go/cms/support_track.go IsAccumulatingTrackingType):
        // GetItem is the ONLY accumulating type and reads MainQuest.Count; UsePlayTrack reads its
        // PlayTracks counter; every OTHER type is non-accumulating and reads GetNonAccumulatingValue
        // (HasItem/PlaceFacility/Production/ArrivePort/HasCargo/ExpandTile/EnterInn implemented).
        // EnterAuction is the exception: it reads the CLIENT-LATCHED mq.Count (see below), not a
        // GetNonAccumulatingValue current-state value.
        // Returns 0 when there is no active quest or its CMS row is missing.
        private int ComputeActiveProgress()
        {
            MainQuest mq = MainQuest;
            if (mq == null)
            {
                return 0;
            }
            CmsMainQuestRow row = cms.GetMainQuest(mq.No);
            if (row == null)
            {
                return 0;
            }

            if (row.UsePlayTrack)
            {
                string key = $"{(int)row.TrackingType}:{row.ConditionValue1}:{row.ConditionValue2}";
                foreach (PlayTrack pt in playTracks)
                {
                    if (pt.Key == key)
                    {
                        return pt.Value;
                    }
                }
                return 0;
            }

            // GetItem reads the server-accumulated count. EnterAuction ALSO reads mq.Count, but that
            // count is LATCHED CLIENT-SIDE (LatchEnterAuctionOnOpen) the instant the 거래소 HUD opens —
            // a current-state value would drop back to 0 when the focused-overlay HUD closes, stranding
            // the reward claim (the quest section is hidden while the overlay is open, so the player
            // must close it to claim). Latching to mq.Count keeps the quest Completable after close.
            // The go server + localbackend treat EnterAuction as always-complete
            // (GetNonAccumulatingValue = 1), so this client latch is display/claim-gating only; the
            // reward is claimed MANUALLY (no auto-claim). Every other non-UsePlayTrack type is
            // non-accumulating and reads its value from the live stores.
            if (row.TrackingType == ETrackingType.GetItem ||
                row.TrackingType == ETrackingType.EnterAuction)
            {
                return mq.Count;
            }
            return GetNonAccumulatingValue(
                row.TrackingType, row.ConditionValue1, row.ConditionValue2);
        }

        // The HasCargo cond2 is a fleet_idx, which the Fleet DTO carries as its No
        // (server keys fleets by fleet_idx == DefaultFleet No). IFleetStore has no
        // by-index accessor, so resolve it by scanning the small fleet list.
        private Fleet FindFleetByIdx(int fleetIdx)
        {
            foreach (Fleet f in fleetStore.Fleets)
            {
                if (f.No.Value == fleetIdx)
                {
                    return f;
                }
            }
            return null;
        }

        // Replace the value of an existing PlayTrack key, or append it if unseen. PlayTracks
        // is a List (the server DTO shape), so this is a linear find-by-key; the count is
        // tiny (active accumulating quests), so a dictionary index is not warranted.
        private void MergePlayTrack(PlayTrack incoming)
        {
            for (int i = 0; i < playTracks.Count; i++)
            {
                if (playTracks[i].Key == incoming.Key)
                {
                    playTracks[i].Value = incoming.Value;
                    return;
                }
            }
            // Clone on append rather than adopting the event's PlayTrack reference into the
            // long-lived cache (symmetry with ItemStore.CloneItem). Harmless today — TrackDiffEvent
            // has a single subscriber and both producers (online JSON deserialize, localbackend
            // LocalTrackBackend.BuildDiff) hand over fresh objects — but a future second subscriber
            // that retained the same diff entry would otherwise share our in-place Value mutation.
            playTracks.Add(new PlayTrack { Key = incoming.Key, Value = incoming.Value });
        }

        private void HandleSessionExpired()
        {
            Clear();
            Debug.Log("[TrackStore] Session expired, data cleared");
        }
    }
}
