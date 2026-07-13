using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using FS1.Backend;
using FS1.Cms;
using FS1.Models.Application.Presentation;
using UnityEngine;
using VContainer.Unity;

namespace FS1.Models.Application
{
    // 메인 퀘스트 ready(시작 대화 미시청) 상태의 연출 게이트 처리.
    //
    // 두 가지 트리거가 TryRunReadyGate() 를 공유한다:
    // 1. TrackStore.MainQuestChanged 구독(HandleMainQuestChanged) — 인게임 상태 변화.
    //    activeSceneKey 가 null 인 동안(게임플레이 씬 준비 전 = 로그인 윈도)에는 조기 리턴한다.
    // 2. 각 씬의 QuestEntryPoint 가 SceneReadinessGate 완료 직후 호출하는 OnSceneReady(key).
    //
    // activeSceneKey 래치(과거 homesteadReady bool 의 일반화):
    //   - OnSceneReady(key) 에서 현재 준비된 게임플레이 씬 키로 세팅.
    //   - OnSceneExited(key) 에서 (퇴장 씬이 현재 활성 씬일 때만) null 로 리셋.
    //   이 Singleton 은 모든 씬에서 살아 있지만, 시작 대화 게이트는 "어떤 게임플레이 씬이든 준비된
    //   상태"에서만 돈다 — activeSceneKey == null 가드가 로그인 화면 위 대화를 막는다(과거
    //   homesteadReady 가드와 동일한 의도, Homestead 전용 → 전역으로 일반화). DialogueOverlayView 는
    //   부트 시 eager-resolve 되어 Open() 이 실제로 표시되므로 이 가드는 방어용이 아니라 필수다.
    //   시작 대화가 어느 씬에서 열리든(MQ1/2/5=Homestead, MQ6=Port) 그 씬 키를 캡처해
    //   AfterStartDialogue 연출에 넘긴다. 정확히 하나의 씬만 대화/가이드를 디스패치하므로 set 이 아닌
    //   단일 필드가 맞고, additive 오버랩(Home→Ocean→Port)에서의 정합성은 GameSceneService 가 reveal
    //   언로드 전에 readiness 를 await 하므로 OnSceneReady(incoming) 가 OnSceneExited(outgoing) 보다
    //   먼저 도는 순서에 기댄다(OnSceneExited 의 일치-키 클리어가 incoming 키를 지우지 않음).
    //
    // isDialoguePending:
    //   대화 Open() 전에 true 로 세팅, AcceptWithPendingGuardAsync try/finally 에서
    //   해제한다. onClosed 시점이 아니라 accept 라운드트립 완료 후에 해제하는 것이
    //   핵심 — TrackStatus 리프레시가 onClosed 후 accept 완료 전에 들어와 Ready 로
    //   다시 판정하더라도 재진입하지 않는다. finally 는 콜백이 없는 네트워크 경로
    //   (timeout, 401, bodyless 5xx 등) 에서도 반드시 실행된다.
    //
    // RegisterEntryPoint (DI_GUIDE Rule 3/4): 구독은 ctor 가 아니라 Initialize 에서.
    //
    // ── 씬별 AfterStartDialogue 재개 + 씬별 cts ──
    // 시작 대화 닫힘(onClosed) 뿐 아니라 InProgress 퀘스트로 씬에 재진입할 때도 AfterStartDialogue
    // 연출을 재개해야 한다(예: MQ5 의 Ocean 절반, MQ6 의 Port 여관 가이드). OnSceneReady(key) 가
    // InProgress 메인 퀘스트에 대해 RunPostDialogueGuideAsync(q.No, key) 를 발화하고, 각 스텝의
    // CanRun 이 request.SceneKey 로 게이팅하므로 자기 씬일 때만 동작한다.
    // cts 는 씬 키별로 분리한다(sceneCts 맵). Home→Ocean→Port 전환이 ADDITIVE+async 라 incoming 씬이
    // 먼저 로드·ready 되어 그 가이드를 시작한 뒤에야 outgoing 씬이 언로드되므로, 토큰을 공유하면
    // outgoing 의 OnSceneExited 가 진행 중인 incoming 가이드를 취소해 버린다. 각 씬 퇴장은 자기 키의
    // 토큰만 취소한다(CtsFor/OnSceneExited).
    public sealed class MainQuestFlowService : IInitializable, IDisposable
    {
        private readonly ITrackStore trackStore;
        private readonly ITrackBackend trackBackend;
        private readonly ICmsProvider cms;
        private readonly IDialogueService dialogueService;
        // Presentation-agnostic hook: a pipeline of scripted presentations (e.g. the MQ1
        // fleet-arrival cinematic) may run BEFORE the start dialogue. This service knows ONLY the
        // abstract pipeline + request types — never ships/cameras/HUD/scene binders.
        private readonly IQuestPresentationPipeline pipeline;
        // Hides the MainView quest section for the duration of the MQ1 No.1 pre-dialogue window.
        // Set true at the gate (before the pipeline runs the cinematic that ends with the HUD
        // being created) so the section is ALREADY hidden when the HUD first appears — it must
        // never flash visible then vanish. Cleared on dialogue close and every abort path.
        private readonly IQuestHudSectionState questHudSectionState;
        // True while the 보상 획득 popup is on screen. When a reward claim advances the quest,
        // the MainQuestChanged event fires SYNCHRONOUSLY inside the claim round-trip (before
        // the popup even opens), so TryRunReadyGate would otherwise open the NEXT quest's start
        // dialogue UNDER the reward popup. We defer the gate while this is true and re-run it
        // the moment it clears (popup dismissed). MainViewModel sets it true before the claim
        // await; RewardPopupView clears it on close. Read-only here — this service never writes.
        private readonly IReadOnlyRewardPresentationState rewardPresentationState;

        private bool isDialoguePending;

        // The gameplay scene currently ready/active (SceneKey.*), or null during the login window
        // (before any gameplay scene reports ready). Generalizes the former Homestead-only
        // `homesteadReady` bool: the start-dialogue gate runs in ANY gameplay scene, but only AFTER
        // one is ready — `activeSceneKey == null` preserves the original guard (no dialogue over
        // LoginScene; DialogueOverlayView is eager-resolved at boot and Open() actually displays).
        // It is the SINGLE scene that may dispatch the start dialogue / post-dialogue guide, so a
        // single field (not a set) is the right model — its correctness on additive Home→Ocean→Port
        // overlap rests on GameSceneService.RunGatedTransitionAsync awaiting readiness BEFORE the
        // reveal-tail unload, so OnSceneReady(incoming) precedes OnSceneExited(outgoing) and the
        // matching-key clear in OnSceneExited never nulls the incoming key.
        private string activeSceneKey;

        // Dispose() 완료 표시. 플레이/앱 종료 시 OnDestroy 순서가 보장되지 않아 이 Singleton 의
        // Dispose 가 HomesteadQuestEntryPoint.Dispose(→ OnHomesteadSceneExited)보다 먼저 돌 수
        // 있다 — 그 뒤의 cts 재취소를 막는다.
        private bool isDisposed;

        // Per-scene presentation cancellation — SEPARATE token PER scene key, NOT one shared cts.
        // The Home→Ocean→Port transitions are additive+async: the incoming scene loads and reports
        // ready (its guide starts via OnSceneReady) BEFORE the outgoing scene unloads, so a single
        // shared cts would be cancelled by the outgoing OnSceneExited the instant the incoming guide
        // starts. Each scene-exit cancels ONLY its own token (keyed by scene); the entry is removed
        // so the next entry of that scene lazily gets a fresh, un-cancelled token via CtsFor.
        private readonly Dictionary<string, CancellationTokenSource> sceneCts =
            new Dictionary<string, CancellationTokenSource>();

        public MainQuestFlowService(
            ITrackStore trackStore,
            ITrackBackend trackBackend,
            ICmsProvider cms,
            IDialogueService dialogueService,
            IQuestPresentationPipeline pipeline,
            IQuestHudSectionState questHudSectionState,
            IReadOnlyRewardPresentationState rewardPresentationState)
        {
            this.trackStore = trackStore;
            this.trackBackend = trackBackend;
            this.cms = cms;
            this.dialogueService = dialogueService;
            this.pipeline = pipeline;
            this.questHudSectionState = questHudSectionState;
            this.rewardPresentationState = rewardPresentationState;
        }

        public void Initialize()
        {
            trackStore.MainQuestChanged += HandleMainQuestChanged;
            // Re-run the gate when the reward popup closes: the deferred next-quest start
            // dialogue (held back while the popup was up) opens now.
            rewardPresentationState.IsPresenting.ValueChanged += HandleRewardPresentationChanged;
        }

        public void Dispose()
        {
            trackStore.MainQuestChanged -= HandleMainQuestChanged;
            rewardPresentationState.IsPresenting.ValueChanged -= HandleRewardPresentationChanged;
            isDisposed = true;
            foreach (CancellationTokenSource cts in sceneCts.Values)
            {
                cts.Cancel();
                cts.Dispose();
            }
            sceneCts.Clear();
        }

        // Lazily creates (and caches) the per-scene presentation cts. Cancelled + removed on that
        // scene's exit (OnSceneExited) so the next entry of the scene gets a fresh token here.
        private CancellationTokenSource CtsFor(string sceneKey)
        {
            if (!sceneCts.TryGetValue(sceneKey, out CancellationTokenSource cts))
            {
                cts = new CancellationTokenSource();
                sceneCts[sceneKey] = cts;
            }
            return cts;
        }

        // Thin wrappers kept so the existing scene entry points (HomesteadQuestEntryPoint /
        // OceanQuestEntryPoint) need no signature change. PortQuestEntryPoint calls
        // OnSceneReady(SceneKey.Port) directly.
        public void OnHomesteadSceneReady() => OnSceneReady(SceneKey.Homestead);

        public void OnOceanSceneReady() => OnSceneReady(SceneKey.Ocean);

        // Uniform scene-ready entry: a scene's QuestEntryPoint calls this once after its
        // SceneReadinessGate completes. Sets the active-scene latch, runs the start-dialogue gate,
        // and re-fires the AfterStartDialogue guide for that scene's InProgress quest. Idempotent —
        // re-entry re-runs harmlessly (isDialoguePending / the steps' isRunning latch absorb repeats).
        public void OnSceneReady(string sceneKey)
        {
            activeSceneKey = sceneKey;

            // The start-dialogue gate now runs in ANY gameplay scene (formerly Homestead-only). The
            // original homesteadReady latch existed only to keep the dialogue from opening over
            // LoginScene before a gameplay scene was ready; activeSceneKey == null (the login window)
            // preserves that exact guard. Ocean now ALSO runs TryRunReadyGate — it previously skipped
            // it — which is correct: no quest becomes Ready in Ocean today (MQ5 is InProgress there,
            // so the gate's State != Ready check no-ops), and if a future CMS edit ever made one Ready
            // in Ocean/Port its start dialogue SHOULD open in that scene. (This is the one
            // unenforced-CMS-invariant residue of the generalization, called out so a future reader
            // is not surprised.)
            TryRunReadyGate();

            // 가이드 재개 경로: 시작 대화는 이미 봤지만(InProgress) 목표가 미완인 채 재진입한 경우,
            // AfterStartDialogue 연출을 다시 발화한다 (씬 재진입 트리거).
            TryResumeInProgressGuide();
        }

        // InProgress 메인 퀘스트의 AfterStartDialogue 가이드를 (재)발화한다. 진행도 판정은 스텝의
        // CanRun 이 담당하므로(자기 퀘스트/씬이 아니면 매칭 거부 → no-op) 여기서는 상태 게이트만 본다.
        // 중복 발화는 스텝의 isRunning/CanRun 래치가 흡수한다.
        //
        // 두 곳에서 호출된다:
        //   1. OnSceneReady — 씬 재진입 시 InProgress 퀘스트의 가이드 재개(예: MQ5 Ocean 절반).
        //   2. HandleMainQuestChanged — 퀘스트가 같은 씬 안에서 Ready→InProgress 로 전이할 때. 시작
        //      대화가 없는(PrevStartDialogueNo==0) 퀘스트(예: MQ3 창고 건설)는 accept 직후 씬 전환/대화 닫힘 없이
        //      InProgress 가 되는데, ready 게이트가 still-Ready 시점에 발화한 가이드는 누락될 수 있다
        //      (accept 라운드트립이 비동기라 가이드 발화 시점에 퀘스트가 아직 Ready). InProgress 로
        //      안착한 직후 다시 발화하면 — 씬 재진입이 그렇게 하듯 — 안정적으로 가이드가 뜬다. 이미
        //      떠 있으면(첫 발화 성공) isRunning 으로 흡수되어 무해하다.
        private void TryResumeInProgressGuide()
        {
            if (activeSceneKey == null)
            {
                return;
            }
            // 불변식: 다음(또는 현재) 퀘스트의 튜토리얼 하이라이트는 직전 퀘스트의 보상 획득 팝업이
            // 닫힌 후에만 뜬다. ready-게이트(TryRunReadyGate)와 동일하게 InProgress 재개도 팝업이 떠
            // 있는 동안 디퍼한다 — 그렇지 않으면 씬 진입(OnSceneReady)이나 같은 씬 Ready→InProgress
            // 전이가 팝업 아래에 하이라이트를 깔 수 있다. 팝업이 닫히면 HandleRewardPresentationChanged
            // 가 이 메서드를 다시 호출해 디퍼된 재개를 발화한다.
            if (rewardPresentationState.IsPresenting.Value)
            {
                return;
            }
            if (trackStore.MainQuest is { Rewarded: false } q && q.State == EQuestState.InProgress)
            {
                RunPostDialogueGuideAsync(q.No, activeSceneKey).Forget();
            }
        }

        // Thin wrappers kept so the existing scene entry points need no signature change.
        public void OnOceanSceneExited() => OnSceneExited(SceneKey.Ocean);

        public void OnHomesteadSceneExited() => OnSceneExited(SceneKey.Homestead);

        // Uniform scene-exit entry: a scene's QuestEntryPoint.Dispose() calls this on scene unload.
        // isDialoguePending 은 건드리지 않는다 — mid-flight 인 accept 의 AcceptWithPendingGuardAsync
        // try/finally 가 해당 플래그를 소유한다.
        public void OnSceneExited(string sceneKey)
        {
            // Clear the active-scene latch ONLY when the exiting scene is the one currently marked
            // active. Home→Ocean→Port transitions are additive: the INCOMING scene marks itself
            // active (OnSceneReady) BEFORE the OUTGOING scene unloads (GameSceneService awaits
            // readiness before the reveal-tail unload), so a blind clear here would null the incoming
            // key. Matching-key clear preserves it.
            if (activeSceneKey == sceneKey)
            {
                activeSceneKey = null;
            }
            // 씬 언로드 안전망: MQ1/Homestead 전용 퀘스트 섹션 숨김을 Homestead 퇴장에서 직접 해제한다
            // (멱등, MQ1 이외엔 no-op). 이 Singleton 은 다음 씬에서도 살아있으므로 숨김이 남으면 안 된다.
            if (sceneKey == SceneKey.Homestead)
            {
                questHudSectionState.SetHidden(false);
            }
            // 플레이/앱 종료 경로: 이 Singleton 의 Dispose 가 이미 돌았다면 cts 는 Cancel+Dispose
            // 완료 상태다(ObjectDisposedException 방지). 전체 종료 중이므로 새 토큰도 불필요.
            if (isDisposed)
            {
                return;
            }
            // Abort an in-flight presentation for THIS scene (the pipeline run / cinematic) and hand
            // the next entry of this scene a fresh token. The cancel propagates an
            // OperationCanceledException up to RunReadyGateAsync's OCE branch, which resets
            // isDialoguePending and opens NO dialogue. Only THIS scene's token — never another
            // scene's in-flight guide (the additive overlap reason the per-scene split exists). The
            // entry is removed so CtsFor lazily creates a fresh one on the next entry.
            if (sceneCts.TryGetValue(sceneKey, out CancellationTokenSource cts))
            {
                cts.Cancel();
                cts.Dispose();
                sceneCts.Remove(sceneKey);
            }
        }

        private void HandleMainQuestChanged()
        {
            // No gameplay scene ready yet (login window) → never open the dialogue. Equivalent to
            // the former !homesteadReady guard, generalized to any gameplay scene.
            if (activeSceneKey == null)
            {
                return;
            }
            TryRunReadyGate();
            // Same-scene InProgress resume: a no-dialogue quest (PrevStartDialogueNo==0, e.g. MQ3
            // 창고 건설) flips Ready→InProgress on accept without a scene re-entry or dialogue close,
            // so re-fire its guide here. The isRunning latch absorbs the redundant fire when the
            // ready gate's immediate fire already took.
            TryResumeInProgressGuide();
        }

        // 보상 획득 popup closed (IsPresenting → false): 팝업이 떠 있는 동안 디퍼된 두 발화 경로를
        // 모두 다시 돌린다 — (1) ready-게이트(다음 퀘스트 시작 대화 / PrevStartDialogueNo==0 의 즉시
        // accept+가이드), (2) InProgress 재개(시작 대화 없는 퀘스트가 팝업 아래에서 InProgress 로
        // 안착했거나, 팝업 위로 씬 진입이 일어난 경우). 이 둘이 짝을 이뤄 "다음 퀘스트 하이라이트는
        // 보상 팝업이 닫힌 후에만" 불변식을 보장한다. true-전이(팝업이 막 열림)는 무시한다 — 그게
        // 디퍼의 발생 지점이다. activeSceneKey == null(로그인 윈도)이면 씬 재진입 경로가 대신 처리한다.
        private void HandleRewardPresentationChanged(bool presenting)
        {
            if (presenting || activeSceneKey == null)
            {
                return;
            }
            TryRunReadyGate();
            TryResumeInProgressGuide();
        }

        private void TryRunReadyGate()
        {
            if (isDialoguePending)
            {
                return;
            }

            // Defer while the 보상 획득 popup is on screen — the next quest's start dialogue must
            // open only AFTER the reward popup is dismissed. HandleRewardPresentationChanged
            // re-runs this gate when the popup closes.
            if (rewardPresentationState.IsPresenting.Value)
            {
                return;
            }

            var mainQuest = trackStore.MainQuest;
            if (mainQuest == null || mainQuest.Rewarded)
            {
                return;
            }
            if (mainQuest.State != EQuestState.Ready)
            {
                return;
            }

            CmsMainQuestRow row = cms.GetMainQuest(mainQuest.No);
            if (row == null)
            {
                return;
            }

            if (row.PrevStartDialogueNo == 0)
            {
                // 시작 대화가 없는 퀘스트(예: MQ3 창고 건설(데이터 기반 PlaceFacility 가이드), MQ15
                // 100레벨 달성). 닫힘으로 가이드를 게이팅할 대화가 없으므로, 즉시 accept 하고 현재
                // 씬에서 AfterStartDialogue 가이드를 바로 발화한다. isDialoguePending 은 accept
                // 라운드트립 동안 재진입을 막고 AcceptWithPendingGuardAsync 의 finally 에서 해제된다.
                // 매칭 스텝이 없는 퀘스트(MQ15)는 스텝 0개로 즉시 반환 → 무해한 no-op.
                //
                // 불변식: PrevStartDialogueNo==0 인 퀘스트는 (a) 매칭 스텝이 없거나 (b) 스텝의 CanRun 이
                // EQuestState.Ready 를 허용해야 한다 — 이 즉시 발화는 accept 라운드트립(비동기) 완료 전,
                // 즉 퀘스트가 아직 Ready 인 시점에 돈다. 단, 이 still-Ready 발화는 누락될 수 있어 신뢰의
                // 주체가 아니다 — 안착한 InProgress 에서 HandleMainQuestChanged →
                // TryResumeInProgressGuide 가 동일 씬에서 다시 발화하는 것이 신뢰 경로다(씬 재진입의
                // InProgress 재개와 같은 메커니즘). 두 발화는 스텝의 isRunning/CanRun 래치로 디듀프된다.
                isDialoguePending = true;
                AcceptWithPendingGuardAsync(mainQuest.No).Forget();
                RunPostDialogueGuideAsync(mainQuest.No, activeSceneKey).Forget();
                return;
            }

            // 연출 파이프라인(예: MQ1 함대 도착 시네마틱)을 먼저 돌린 뒤 시작 대화를 연다.
            // isDialoguePending 은 여기서 세팅(중복 진입 차단)하고, OCE(씬 퇴장 취소) 경로에서만
            // 되돌린다 — 정상/예외 경로는 대화를 열고 accept 라운드트립 finally 에서 해제한다.
            isDialoguePending = true;

            // MQ1 No.1 전용: 시작 대화가 닫히기 전까지 메인 HUD 퀘스트 섹션을 숨긴다. 여기서
            // (파이프라인 = 시네마틱 실행 전, 따라서 HUD 가 생성되기 전) 동기적으로 세팅하므로
            // HUD 가 처음 보일 때 이미 숨겨진 상태다 — 보였다가 사라지는 깜빡임이 없다.
            if (mainQuest.No.Value == MainQuestNos.FleetArrival)
            {
                questHudSectionState.SetHidden(true);
            }

            // Capture the active scene so the gate's pipeline token + the post-dialogue guide fire
            // for the scene the dialogue opens in (Homestead for MQ1/2/5, Port for MQ6).
            RunReadyGateAsync(mainQuest.No, row, activeSceneKey).Forget();
        }

        // 시작 대화 게이트의 async 본체: BeforeStartDialogue 연출을 await 한 뒤 시작 대화를 연다.
        // - OperationCanceledException(씬 퇴장 중 연출 취소): isDialoguePending 만 되돌리고 대화를
        //   열지 않는다 — DialogueOverlayView 는 DontDestroyOnLoad 라 취소를 정상 완료로 흘리면
        //   Ocean 씬에서 MQ1 대화가 잘못 열린다(consensus blocking fix 의 핵심).
        // - 그 외 예외: 로깅 후에도 대화를 연다 — 연출 실패가 퀘스트 진행을 막아선 안 된다.
        private async UniTaskVoid RunReadyGateAsync(MainQuestNo no, CmsMainQuestRow row, string sceneKey)
        {
            try
            {
                await pipeline.RunAsync(
                    new QuestPresentationRequest(
                        no, QuestPresentationTrigger.BeforeStartDialogue, sceneKey),
                    CtsFor(sceneKey).Token);
            }
            catch (OperationCanceledException)
            {
                isDialoguePending = false;
                // 씬 퇴장으로 연출이 취소된 경우에도 숨김을 해제한다 — 이 Singleton 은 다음
                // 씬에서도 살아있으므로 숨김 플래그가 남으면 안 된다(MQ1 이외엔 no-op).
                questHudSectionState.SetHidden(false);
                return;
            }
            catch (Exception e)
            {
                Debug.LogError($"[MainQuestFlowService] presentation failed: {e.Message}");
                // fall through — 연출 실패는 진행을 막지 않는다.
            }

            OpenStartDialogue(no, row, sceneKey);
        }

        // 기존 인라인 dialogueService.Open 경로를 그대로 추출 — 동작 불변(PrevStartDialogueNo/
        // PrevEndDialogueNo + AcceptWithPendingGuardAsync onClosed). 비-MQ1 퀘스트는 파이프라인에
        // 매칭 스텝이 없어 RunAsync 가 즉시 반환하므로 이 경로가 종전과 바이트 단위로 동일하게 돈다.
        private void OpenStartDialogue(MainQuestNo no, CmsMainQuestRow row, string sceneKey)
        {
            dialogueService.Open(
                (int)row.PrevStartDialogueNo,
                (int)row.PrevEndDialogueNo,
                onClosed: () =>
                {
                    // 대화가 닫히는 즉시 퀘스트 섹션 숨김을 해제한다(MQ1 No.1 이외에는 no-op).
                    questHudSectionState.SetHidden(false);
                    // isDialoguePending 은 accept 라운드트립 완료 후 finally 에서 해제.
                    AcceptWithPendingGuardAsync(no).Forget();
                    // AfterStartDialogue 연출을 같은 콜스택에서 발화한다 — 매칭 스텝은 첫 await 전에
                    // 입력 블로커를 동기 적용하므로, 위 Dialogue 블로커 해제와 가이드 블로커 적용 사이에
                    // 입력이 새는 프레임이 없다. accept 라운드트립과는 의도적으로 병행: 스텝 CanRun 이
                    // Ready(수락 진행 중)와 InProgress 둘 다 허용한다. sceneKey 는 Open 시점에 캡처한
                    // 값이라(나중에 다시 읽지 않음) 늦은 씬 전환이 이 클로저와 경쟁할 수 없다 —
                    // MQ1/2/5 은 Homestead, MQ6 는 Port 에서 열린다.
                    RunPostDialogueGuideAsync(no, sceneKey).Forget();
                });
        }

        // AfterStartDialogue 연출 게이트(MQ1 가이드 빌드 등): 시작 대화가 닫힌 뒤(또는 재진입
        // 재개 시) 파이프라인을 돌린다. BeforeStartDialogue 게이트와 달리 뒤에 열어야 할
        // 대화가 없으므로 OCE(씬 퇴장 취소)는 조용히 삼키고, 그 외 예외는 로깅만 한다 —
        // 가이드 실패가 퀘스트 진행을 막아서는 안 된다. 비매칭 퀘스트는 스텝 0개로 즉시
        // 반환(기존 플로우 무영향). 중복 발화는 스텝의 isRunning 래치가 흡수한다.
        private async UniTaskVoid RunPostDialogueGuideAsync(MainQuestNo no, string sceneKey)
        {
            // Per-scene cancellation token (map-based) — a scene's exit cancels only its own guide.
            // Any SceneKey.* is valid; CtsFor lazily creates the token for a scene seen for the first
            // time (e.g. Port), so this no longer throws for non-Home/Ocean keys.
            CancellationToken token = CtsFor(sceneKey).Token;
            try
            {
                await pipeline.RunAsync(
                    new QuestPresentationRequest(
                        no, QuestPresentationTrigger.AfterStartDialogue, sceneKey),
                    token);
            }
            catch (OperationCanceledException)
            {
            }
            catch (Exception e)
            {
                Debug.LogError($"[MainQuestFlowService] post-dialogue guide failed: {e.Message}");
            }
        }

        // accept 라운드트립을 직접 await 하고 finally 에서 isDialoguePending 을 해제한다.
        // AcceptMainQuestAsync 는 NetworkClientBase 의 모든 종료 경로에서 UniTask 를
        // 완료시키므로(HandleError 는 throw 하지 않고, SendWithRetry 는 무조건 반환)
        // finally 가 항상 실행된다.
        private async UniTaskVoid AcceptWithPendingGuardAsync(MainQuestNo mainQuestNo)
        {
            try
            {
                await trackBackend.AcceptMainQuestAsync(mainQuestNo);
            }
            catch (Exception e)
            {
                Debug.LogError($"[MainQuestFlowService] AcceptMainQuestAsync failed: {e.Message}");
            }
            finally
            {
                isDialoguePending = false;
            }
        }
    }
}
