using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using FS1.Models.Application;
using UnityEngine;
using VContainer.Unity;

namespace FS1.Core.DI
{
    // HomesteadScene 스코프 진입점: SceneReadinessGate 가 완료된 직후 한 번
    // MainQuestFlowService.OnHomesteadSceneReady() 를 호출하여 최초 ready 체크를 트리거한다.
    //
    // 왜 별도 IAsyncStartable 인가:
    //   TrackStore.MainQuestChanged 는 로그인 중(HomesteadScene 이전) 에도 발화한다.
    //   MainQuestFlowService 는 Singleton 이라 그 시점에 DialogueOverlayView 를 열면
    //   LoginScene 위에 표시된다(ProjectLifetimeScope 가 부트 시 eager-resolve 함).
    //   이 클래스가 씬 준비 완료 신호를 받은 뒤에만 activeSceneKey 래치를 Homestead 로 세팅하므로
    //   로그인 전 발화가 차단된다.
    //
    // Dispose() 는 씬 언로드 시 호출되어 OnHomesteadSceneExited() 로 래치를 리셋한다.
    // Singleton 서비스가 Ocean 씬 등에서도 살아 있어도 대화가 발화하지 않도록 보장한다.
    public sealed class HomesteadQuestEntryPoint : IAsyncStartable, IDisposable
    {
        private readonly IReadOnlySceneReadinessGate gate;
        private readonly MainQuestFlowService mainQuestFlowService;
        private readonly IMainQuestGuideService mainQuestGuideService;

        public HomesteadQuestEntryPoint(
            IReadOnlySceneReadinessGate gate,
            MainQuestFlowService mainQuestFlowService,
            IMainQuestGuideService mainQuestGuideService)
        {
            this.gate = gate;
            this.mainQuestFlowService = mainQuestFlowService;
            this.mainQuestGuideService = mainQuestGuideService;
        }

        public async UniTask StartAsync(CancellationToken ct)
        {
            try
            {
                await gate.WaitUntilReadyAsync(ct);
            }
            catch (OperationCanceledException)
            {
                // Normal lifecycle: the scene was torn down before readiness completed. Not a
                // failure — return silently, without the warning below.
                return;
            }
            catch (Exception e)
            {
                // TimeoutException / 씬 로드 실패 — 치명적이지 않다: HandleMainQuestChanged 구독이
                // 살아 있으면 이후 상태 변화에서 처리 가능.
                Debug.LogWarning($"[HomesteadQuestEntryPoint] Scene readiness gate failed, skipping scene-ready dialogue check: {e}");
                return;
            }
            mainQuestFlowService.OnHomesteadSceneReady();
            // Consume any armed MainQuestGuide cross-scene resume on Homestead READY via this
            // seam — NOT raw activeSceneChanged, which fires PRE-readiness (half-built HUD →
            // fail-closed dim). This runs as the gate continuation, BEFORE GameSceneService's
            // SetActiveScene, so a scene re-read inside the consume would race; the seam
            // invocation itself IS the "Homestead ready" fact (see NotifyHomesteadReady).
            mainQuestGuideService.NotifyHomesteadReady();
        }

        public void Dispose()
        {
            mainQuestFlowService.OnHomesteadSceneExited();
        }
    }
}
