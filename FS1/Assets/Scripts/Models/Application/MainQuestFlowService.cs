using System;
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
    //    homesteadReady 래치가 false 인 동안(HomesteadScene 준비 전, 또는 퇴장 후)에는
    //    조기 리턴하여 발화하지 않는다.
    // 2. HomesteadQuestEntryPoint.StartAsync 에서 호출하는 OnHomesteadSceneReady() —
    //    SceneReadinessGate 완료 직후 one-shot 체크.
    //
    // homesteadReady 래치:
    //   - OnHomesteadSceneReady() 에서 true 로 세팅.
    //   - OnHomesteadSceneExited() 에서 false 로 리셋 (HomesteadQuestEntryPoint.Dispose).
    //   이 Singleton 이 Ocean 등 다른 씬에서도 살아 있지만, 래치가 false 이므로 대화가
    //   발화하지 않는다. 리셋 없이 두면 다음 씬에서도 발화할 수 있어 필수 리셋이다.
    //   DialogueOverlayView 는 부트 시 eager-resolve 되어 있으므로 Open() 이 실제로
    //   표시되기 때문에 래치는 방어용이 아니라 필수다.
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
    // ── Ocean resume 경로 (MQ3 크로스-씬 가이드) ──
    // AfterStartDialogue 연출은 본래 Homestead 에서만 발화했다(OnHomesteadSceneReady →
    // RunPostDialogueGuideAsync(SceneKey.Homestead)). MQ3 는 Homestead→Ocean 으로 이어지는
    // 크로스-씬 가이드라, Ocean 진입에서도 AfterStartDialogue 재개가 필요하다:
    //   - OnOceanSceneReady(): OceanQuestEntryPoint 가 Ocean readiness gate 완료 후 호출.
    //     InProgress 메인 퀘스트가 있으면 RunPostDialogueGuideAsync(q.No, SceneKey.Ocean) 를
    //     발화한다 — Ocean 스텝(Mq3PortSelectPresentationStep)의 CanRun 이 SceneKey.Ocean 으로
    //     게이팅하므로 자기 퀘스트일 때만 동작한다. 시작 대화 게이트(TryRunReadyGate)는 호출하지
    //     않는다 — 시작 대화는 Homestead 전용이고, homesteadReady=false 래치가 Ocean 에서 그것을
    //     이미 막는다. Ocean 은 오직 AfterStartDialogue 재개만 한다.
    //   - OnOceanSceneExited(): Ocean 전용 cts(oceanCts)를 재생성해 in-flight Ocean 가이드를
    //     취소하고 다음 씬에 신선한 토큰을 넘긴다.
    // cts 는 씬별로 분리해야 한다(homesteadCts / oceanCts). Homestead→Ocean 전환이 ADDITIVE+async 라
    // OceanScene 이 먼저 로드·ready 되어(OnOceanSceneReady 가 Ocean 가이드를 시작) 그 뒤에야
    // HomesteadScene 이 언로드되므로, 토큰을 공유하면 그 언로드의 OnHomesteadSceneExited 가 진행 중인
    // Ocean 가이드를 취소해 버린다. 각 씬 퇴장은 자기 토큰만 취소한다.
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
        private bool homesteadReady;
        // Dispose() 완료 표시. 플레이/앱 종료 시 OnDestroy 순서가 보장되지 않아 이 Singleton 의
        // Dispose 가 HomesteadQuestEntryPoint.Dispose(→ OnHomesteadSceneExited)보다 먼저 돌 수
        // 있다 — 그 뒤의 cts 재취소를 막는다.
        private bool isDisposed;

        // Per-scene presentation cancellation — SEPARATE tokens, NOT one shared cts. The
        // Homestead→Ocean transition is additive+async: Ocean loads and reports ready (the Ocean
        // guide starts via OnOceanSceneReady) BEFORE HomesteadScene unloads, so a single shared cts
        // would be cancelled by OnHomesteadSceneExited the instant the Ocean guide starts. Each
        // scene-exit cancels ONLY its own token (selected by scene); recreated per scene exit so the
        // next entry of that scene gets a fresh, un-cancelled token.
        private CancellationTokenSource homesteadCts = new CancellationTokenSource();
        private CancellationTokenSource oceanCts = new CancellationTokenSource();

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
            homesteadCts.Cancel();
            homesteadCts.Dispose();
            oceanCts.Cancel();
            oceanCts.Dispose();
        }

        // HomesteadQuestEntryPoint 가 SceneReadinessGate 완료 후 호출한다.
        // homesteadReady 를 true 로 세팅하고 즉시 게이트를 돌린다.
        // 멱등 — 씬 재진입 시 재호출해도 isDialoguePending 이 흡수한다.
        public void OnHomesteadSceneReady()
        {
            homesteadReady = true;
            TryRunReadyGate();

            // 가이드 재개 경로: 시작 대화는 이미 봤지만(InProgress) 목표가 미완인 채 재진입한
            // 경우, AfterStartDialogue 연출(MQ1 가이드 빌드)을 다시 발화한다. 진행도 판정
            // (밭 미설치 여부)은 스텝의 CanRun 이 담당하므로 — 목표 완료 계정은 스텝이 매칭
            // 자체를 거부해 no-op — 여기서는 상태 게이트만 본다. Ready 케이스는 정상 경로
            // (대화 닫힘 onClosed)가 발화하므로 제외. 같은 씬 수명 안에서 두 발화 지점
            // (여기 / onClosed)은 시점이 분리되어 겹치지 않지만, 겹치더라도 스텝의 isRunning
            // 래치가 중복 실행을 흡수한다 — 발화 지점을 추가할 때도 이 래치가 안전망이다.
            if (trackStore.MainQuest is { Rewarded: false } q && q.State == EQuestState.InProgress)
            {
                RunPostDialogueGuideAsync(q.No, SceneKey.Homestead).Forget();
            }
        }

        // OceanQuestEntryPoint 가 Ocean readiness gate 완료 후 호출한다. Ocean 은 AfterStartDialogue
        // 재개만 한다 — 시작 대화 게이트(TryRunReadyGate)는 호출하지 않는다(시작 대화는 Homestead
        // 전용; homesteadReady=false 래치가 Ocean 발화를 이미 막으므로 그 property 를 유지한다).
        // InProgress 인 메인 퀘스트가 있으면 RunPostDialogueGuideAsync(q.No, SceneKey.Ocean) 를 발화한다.
        // 진행도 판정은 스텝의 CanRun 이 담당하므로(자기 퀘스트/씬이 아니면 매칭 거부 → no-op) 여기서는
        // 상태 게이트만 본다. 중복 발화는 스텝의 isRunning 래치가 흡수한다.
        public void OnOceanSceneReady()
        {
            if (trackStore.MainQuest is { Rewarded: false } q && q.State == EQuestState.InProgress)
            {
                RunPostDialogueGuideAsync(q.No, SceneKey.Ocean).Forget();
            }
        }

        // OceanQuestEntryPoint.Dispose() 에서 Ocean 씬 언로드 시 호출한다. OnHomesteadSceneExited 의
        // cts 처리를 그대로 미러링한다 — in-flight Ocean 가이드를 취소하고 다음 씬 진입에 신선한
        // 토큰을 넘긴다. questHudSectionState.SetHidden(false) 는 MQ1/Homestead 전용이라 Ocean 퇴장
        // 에서는 생략한다(Ocean 가이드는 그 플래그를 세팅하지 않으므로 해제할 것도 없다).
        // homesteadReady 는 Ocean 에선 이미 false 이므로 건드리지 않는다.
        public void OnOceanSceneExited()
        {
            // 플레이/앱 종료 경로: 이 Singleton 의 Dispose 가 이미 돌았다면 cts 는 Cancel+Dispose
            // 완료 상태다(ObjectDisposedException 방지). 전체 종료 중이므로 새 토큰도 불필요.
            if (isDisposed)
            {
                return;
            }
            // in-flight Ocean 가이드(파이프라인 run)를 취소하고 다음 씬 진입에 신선한 토큰을 넘긴다.
            oceanCts.Cancel();
            oceanCts.Dispose();
            oceanCts = new CancellationTokenSource();
        }

        // HomesteadQuestEntryPoint.Dispose() 에서 씬 언로드 시 호출한다.
        // isDialoguePending 은 건드리지 않는다 — mid-flight 인 accept 의
        // AcceptWithPendingGuardAsync try/finally 가 해당 플래그를 소유한다.
        public void OnHomesteadSceneExited()
        {
            homesteadReady = false;
            // 씬 언로드 안전망: in-flight 게이트가 없어 OCE 경로가 발화하지 않는 경우에도
            // 숨김이 남지 않도록 직접 해제한다(멱등, MQ1 이외엔 no-op).
            questHudSectionState.SetHidden(false);
            // 플레이/앱 종료 경로: 이 Singleton 의 Dispose 가 이미 돌았다면 cts 는 Cancel+Dispose
            // 완료 상태다(ObjectDisposedException 방지). 전체 종료 중이므로 새 토큰도 불필요.
            if (isDisposed)
            {
                return;
            }
            // Abort an in-flight Homestead presentation (the pipeline run / cinematic) and hand the
            // next Homestead entry a fresh token. The cancel propagates an OperationCanceledException
            // up to RunReadyGateAsync's OCE branch, which resets isDialoguePending and opens NO
            // dialogue. Only the Homestead token — never the in-flight Ocean guide's token.
            homesteadCts.Cancel();
            homesteadCts.Dispose();
            homesteadCts = new CancellationTokenSource();
        }

        private void HandleMainQuestChanged()
        {
            if (!homesteadReady)
            {
                return;
            }
            TryRunReadyGate();
        }

        // 보상 획득 popup closed (IsPresenting → false): re-run the gate that was deferred while
        // the popup was up, so the next quest's start dialogue opens now. Ignores the
        // true-transition (the popup just opened — that is what TryRunReadyGate defers ON). The
        // homesteadReady latch is honored: if the player left Homestead while the popup was open,
        // the scene re-entry path (OnHomesteadSceneReady) fires the gate instead.
        private void HandleRewardPresentationChanged(bool presenting)
        {
            if (presenting || !homesteadReady)
            {
                return;
            }
            TryRunReadyGate();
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
                // 서버 파생 규칙상 ready 퀘스트는 PrevStartDialogueNo 를 가져야 한다.
                // 관측되면 즉시 accept(멱등) 하고 인변리언트 위반을 기록한다.
                Debug.LogError($"[MainQuestFlowService] Quest {mainQuest.No} is Ready but PrevStartDialogueNo == 0 — accepting immediately.");
                trackBackend.AcceptMainQuestAsync(mainQuest.No).Forget();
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

            RunReadyGateAsync(mainQuest.No, row).Forget();
        }

        // 시작 대화 게이트의 async 본체: BeforeStartDialogue 연출을 await 한 뒤 시작 대화를 연다.
        // - OperationCanceledException(씬 퇴장 중 연출 취소): isDialoguePending 만 되돌리고 대화를
        //   열지 않는다 — DialogueOverlayView 는 DontDestroyOnLoad 라 취소를 정상 완료로 흘리면
        //   Ocean 씬에서 MQ1 대화가 잘못 열린다(consensus blocking fix 의 핵심).
        // - 그 외 예외: 로깅 후에도 대화를 연다 — 연출 실패가 퀘스트 진행을 막아선 안 된다.
        private async UniTaskVoid RunReadyGateAsync(MainQuestNo no, CmsMainQuestRow row)
        {
            try
            {
                await pipeline.RunAsync(
                    new QuestPresentationRequest(
                        no, QuestPresentationTrigger.BeforeStartDialogue, SceneKey.Homestead),
                    homesteadCts.Token);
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

            OpenStartDialogue(no, row);
        }

        // 기존 인라인 dialogueService.Open 경로를 그대로 추출 — 동작 불변(PrevStartDialogueNo/
        // PrevEndDialogueNo + AcceptWithPendingGuardAsync onClosed). 비-MQ1 퀘스트는 파이프라인에
        // 매칭 스텝이 없어 RunAsync 가 즉시 반환하므로 이 경로가 종전과 바이트 단위로 동일하게 돈다.
        private void OpenStartDialogue(MainQuestNo no, CmsMainQuestRow row)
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
                    // AfterStartDialogue 연출(MQ1 가이드 빌드)을 같은 콜스택에서 발화한다 —
                    // 매칭 스텝은 첫 await 전에 입력 블로커를 동기 적용하므로, 위 Dialogue
                    // 블로커 해제와 가이드 블로커 적용 사이에 입력이 새는 프레임이 없다.
                    // accept 라운드트립과는 의도적으로 병행: 스텝 CanRun 이 Ready(수락 진행 중)
                    // 와 InProgress 둘 다 허용한다. 시작 대화는 Homestead 전용이므로 SceneKey.Homestead.
                    RunPostDialogueGuideAsync(no, SceneKey.Homestead).Forget();
                });
        }

        // AfterStartDialogue 연출 게이트(MQ1 가이드 빌드 등): 시작 대화가 닫힌 뒤(또는 재진입
        // 재개 시) 파이프라인을 돌린다. BeforeStartDialogue 게이트와 달리 뒤에 열어야 할
        // 대화가 없으므로 OCE(씬 퇴장 취소)는 조용히 삼키고, 그 외 예외는 로깅만 한다 —
        // 가이드 실패가 퀘스트 진행을 막아서는 안 된다. 비매칭 퀘스트는 스텝 0개로 즉시
        // 반환(기존 플로우 무영향). 중복 발화는 스텝의 isRunning 래치가 흡수한다.
        private async UniTaskVoid RunPostDialogueGuideAsync(MainQuestNo no, string sceneKey)
        {
            // Select the scene's own cancellation token explicitly. A key that is neither
            // Homestead nor Ocean has no presentation CTS — fail fast rather than silently fall
            // back to homesteadCts (a future Port-scene guide would otherwise be cancelled by the
            // wrong scene's exit).
            CancellationToken token;
            if (sceneKey == SceneKey.Ocean)
            {
                token = oceanCts.Token;
            }
            else if (sceneKey == SceneKey.Homestead)
            {
                token = homesteadCts.Token;
            }
            else
            {
                throw new ArgumentOutOfRangeException(
                    nameof(sceneKey), sceneKey, "no presentation cancellation token for scene key");
            }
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
