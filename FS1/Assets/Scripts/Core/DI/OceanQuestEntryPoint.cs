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
    // Homestead 진입점과 달리:
    //   - 시작 대화 게이트(TryRunReadyGate / homesteadReady 래치)를 만지지 않는다 — Ocean 은
    //     AfterStartDialogue 재개만 한다(MQ3 크로스-씬 가이드의 Ocean 절반). 시작 대화는
    //     Homestead 전용이며 homesteadReady=false 래치가 Ocean 발화를 이미 막는다.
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
