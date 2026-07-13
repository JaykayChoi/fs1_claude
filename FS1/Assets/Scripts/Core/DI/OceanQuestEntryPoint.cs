using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using FS1.Models.Application;
using UnityEngine;
using VContainer.Unity;

namespace FS1.Core.DI
{
    // OceanScene 스코프 진입점: Ocean readiness gate 가 완료된 직후 한 번
    // MainQuestFlowService.OnOceanSceneReady() 를 호출하여 AfterStartDialogue 재개를 트리거한다.
    // HomesteadQuestEntryPoint 의 미러 — 같은 IReadOnlySceneReadinessGate(ProjectLifetimeScope
    // 싱글톤, 씬 경계를 넘는다)를 await 한다. OceanSceneManager 가 build-callback 에서 "Ocean"
    // 토큰을 등록하고 Start 에서 MarkReady 하므로, 여기서 그 gate 가 완료되길 기다린다.
    //
    // OnSceneReady(Ocean)(미러 래퍼 OnOceanSceneReady) 는 일반화된 시작 대화 게이트(TryRunReadyGate)
    // 도 돌린다 — 단, Ocean 에서 Ready 가 되는 메인 퀘스트가 없으므로(MQ5 는 Ocean 에서 InProgress)
    // 게이트는 no-op 이고 실제로는 AfterStartDialogue 재개(MQ5 크로스-씬 가이드의 Ocean 절반)만
    // 동작한다. activeSceneKey 가 Ocean 으로 세팅되며, 로그인 윈도(activeSceneKey == null)는 여전히
    // 대화 발화를 막는다.
    //
    // Dispose() 는 씬 언로드 시 호출되어 OnOceanSceneExited() 로 cts 를 재생성한다 — in-flight
    // Ocean 가이드를 취소하고 다음 씬(Homestead 재진입)에 신선한 토큰을 넘긴다.
    public sealed class OceanQuestEntryPoint : IAsyncStartable, IDisposable
    {
        private readonly IReadOnlySceneReadinessGate gate;
        private readonly MainQuestFlowService mainQuestFlowService;

        public OceanQuestEntryPoint(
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
                // Normal lifecycle: the scene was torn down before the readiness gate completed
                // (the player left Ocean during the additive load). Not a failure — return
                // silently, without the warning below.
                return;
            }
            catch (Exception e)
            {
                // TimeoutException / 씬 로드 실패 — 치명적이지 않다: 가이드가 안 떠도 퀘스트 진행
                // 자체는 막히지 않는다.
                Debug.LogWarning($"[OceanQuestEntryPoint] Scene readiness gate failed, skipping Ocean-ready guide resume: {e}");
                return;
            }
            mainQuestFlowService.OnOceanSceneReady();
        }

        public void Dispose()
        {
            mainQuestFlowService.OnOceanSceneExited();
        }
    }
}
