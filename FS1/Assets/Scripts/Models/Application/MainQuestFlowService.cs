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

        private bool isDialoguePending;
        private bool homesteadReady;

        // Service-owned token cancelled on scene exit / dispose, so a Homestead unload aborts an
        // in-flight presentation. Recreated per scene entry (OnHomesteadSceneExited) so a re-entry
        // gets a fresh, un-cancelled token.
        private CancellationTokenSource cts = new CancellationTokenSource();

        public MainQuestFlowService(
            ITrackStore trackStore,
            ITrackBackend trackBackend,
            ICmsProvider cms,
            IDialogueService dialogueService,
            IQuestPresentationPipeline pipeline,
            IQuestHudSectionState questHudSectionState)
        {
            this.trackStore = trackStore;
            this.trackBackend = trackBackend;
            this.cms = cms;
            this.dialogueService = dialogueService;
            this.pipeline = pipeline;
            this.questHudSectionState = questHudSectionState;
        }

        public void Initialize()
        {
            trackStore.MainQuestChanged += HandleMainQuestChanged;
        }

        public void Dispose()
        {
            trackStore.MainQuestChanged -= HandleMainQuestChanged;
            cts.Cancel();
            cts.Dispose();
        }

        // HomesteadQuestEntryPoint 가 SceneReadinessGate 완료 후 호출한다.
        // homesteadReady 를 true 로 세팅하고 즉시 게이트를 돌린다.
        // 멱등 — 씬 재진입 시 재호출해도 isDialoguePending 이 흡수한다.
        public void OnHomesteadSceneReady()
        {
            homesteadReady = true;
            TryRunReadyGate();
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
            // Abort an in-flight presentation (the pipeline run / cinematic) and hand the next
            // scene entry a fresh token. The cancel propagates an OperationCanceledException up to
            // RunReadyGateAsync's OCE branch, which resets isDialoguePending and opens NO dialogue.
            cts.Cancel();
            cts.Dispose();
            cts = new CancellationTokenSource();
        }

        private void HandleMainQuestChanged()
        {
            if (!homesteadReady)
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
                    cts.Token);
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
                });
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
