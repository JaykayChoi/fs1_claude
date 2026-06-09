using System;
using Cysharp.Threading.Tasks;
using FS1.Backend;
using FS1.Cms;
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

        private bool isDialoguePending;
        private bool homesteadReady;

        public MainQuestFlowService(
            ITrackStore trackStore,
            ITrackBackend trackBackend,
            ICmsProvider cms,
            IDialogueService dialogueService)
        {
            this.trackStore = trackStore;
            this.trackBackend = trackBackend;
            this.cms = cms;
            this.dialogueService = dialogueService;
        }

        public void Initialize()
        {
            trackStore.MainQuestChanged += HandleMainQuestChanged;
        }

        public void Dispose()
        {
            trackStore.MainQuestChanged -= HandleMainQuestChanged;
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

            isDialoguePending = true;
            dialogueService.Open(
                (int)row.PrevStartDialogueNo,
                (int)row.PrevEndDialogueNo,
                onClosed: () =>
                {
                    // isDialoguePending 은 accept 라운드트립 완료 후 finally 에서 해제.
                    AcceptWithPendingGuardAsync(mainQuest.No).Forget();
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
