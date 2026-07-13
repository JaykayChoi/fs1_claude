using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using FS1.Models.Application;
using FS1.Models.Application.Presentation;
using UnityEngine;
using VContainer.Unity;

namespace FS1.Core.DI
{
    // PortScene 스코프 진입점: Port readiness gate 가 완료된 직후 한 번
    // MainQuestFlowService.OnSceneReady(SceneKey.Port) 를 호출한다. HomesteadQuestEntryPoint /
    // OceanQuestEntryPoint 의 미러 — 같은 IReadOnlySceneReadinessGate(ProjectLifetimeScope 싱글톤,
    // 씬 경계를 넘는다)를 await 한다.
    //
    // PortScene 은 UI 전용이라 readiness 토큰을 등록하는 비동기 비주얼 로더가 없다 → gate 는
    // zero-pending 이라 WaitUntilReadyAsync 가 즉시 완료된다(SceneReadinessGate.cs). 이는 설계상
    // 올바르다 — 기다릴 비주얼 로드가 없으므로 진입 직후 바로 OnSceneReady(Port) 를 발화한다.
    //
    // 이를 통해 일반화된 시작 대화 게이트(MQ6 의 PrevStartDialogue 600 은 PortScene 에서 Ready 가
    // 된다)와 AfterStartDialogue 가이드 레인(MQ5 포트 보상수령 / MQ6 여관)이 PortScene 에서도 돈다.
    //
    // Dispose() 는 씬 언로드 시 호출되어 OnSceneExited(SceneKey.Port) 로 Port 전용 cts 를 재생성하고
    // activeSceneKey 를 (Port 일 때만) 리셋한다.
    public sealed class PortQuestEntryPoint : IAsyncStartable, IDisposable
    {
        private readonly IReadOnlySceneReadinessGate gate;
        private readonly MainQuestFlowService mainQuestFlowService;

        public PortQuestEntryPoint(
            IReadOnlySceneReadinessGate gate,
            MainQuestFlowService mainQuestFlowService)
        {
            this.gate = gate;
            this.mainQuestFlowService = mainQuestFlowService;
        }

        public async UniTask StartAsync(CancellationToken ct)
        {
            try
            {
                await gate.WaitUntilReadyAsync(ct);
            }
            catch (OperationCanceledException)
            {
                // Normal lifecycle: the scene was torn down before the readiness gate completed.
                // Not a failure — return silently.
                return;
            }
            catch (Exception e)
            {
                // TimeoutException / 씬 로드 실패 — 치명적이지 않다: 가이드가 안 떠도 퀘스트 진행
                // 자체는 막히지 않는다.
                Debug.LogWarning($"[PortQuestEntryPoint] Scene readiness gate failed, skipping Port-ready guide resume: {e}");
                return;
            }
            mainQuestFlowService.OnSceneReady(SceneKey.Port);
        }

        public void Dispose()
        {
            mainQuestFlowService.OnSceneExited(SceneKey.Port);
        }
    }
}
