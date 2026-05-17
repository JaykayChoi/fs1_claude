using System;
using FS1.Core.Base;
using FS1.Network.Core;
using UnityEditor;
using UnityEngine;

namespace FS1.Editor.Diagnostics
{
    // FS1 의 기반 primitive (ReactiveProperty, NetworkSession) 의 영구 contract 가드.
    //
    // 검증 영역:
    //   ReactiveProperty:
    //     - 초기값 ctor 보관
    //     - Value 변경 시 ValueChanged fire
    //     - 같은 값 재설정 시 fire 안 함 (idempotent setter)
    //     - 여러 subscriber 모두 호출
    //     - Dispose 시 subscriber clear (이후 Value 변경에도 fire 안 함)
    //
    //   NetworkSession.GetSessionHeaders:
    //     - SessionId 유효 → {X-Secret-Session: sessionId}
    //     - SessionId 없음 (clear / not-set) → 빈 dict
    //
    // 실행: 유니티 메뉴 "FS1/Test/Run Core Primitive Tests" 또는
    //   unity-cli exec "FS1.Editor.Diagnostics.RunCorePrimitiveTests.RunAllTests();"
    public static class RunCorePrimitiveTests
    {
        [MenuItem("FS1/Test/Run Core Primitive Tests")]
        public static void RunAllTests()
        {
            Debug.Log("=== Core Primitive 테스트 시작 ===");
            int passed = 0;
            int failed = 0;

            Run("ReactiveProperty: 초기값 ctor 로 보관",
                TestRPInitialValue, ref passed, ref failed);
            Run("ReactiveProperty: Value 변경 시 ValueChanged fire",
                TestRPValueChangeFires, ref passed, ref failed);
            Run("ReactiveProperty: 같은 값 재설정 시 fire 안 함",
                TestRPSameValueNoFire, ref passed, ref failed);
            Run("ReactiveProperty: 여러 subscriber 모두 호출",
                TestRPMultipleSubscribers, ref passed, ref failed);
            Run("ReactiveProperty: Dispose 후 subscriber clear",
                TestRPDisposeClearsSubscribers, ref passed, ref failed);

            Run("NetworkSession.GetSessionHeaders: SessionId 유효 → X-Secret-Session 포함",
                TestNSHeadersValid, ref passed, ref failed);
            Run("NetworkSession.GetSessionHeaders: SessionId 없음 → 빈 dict",
                TestNSHeadersInvalid, ref passed, ref failed);
            Run("NetworkSession.ClearSession: SessionId/Nickname 등 reset",
                TestNSClearSession, ref passed, ref failed);

            Debug.Log($"=== Core Primitive 테스트 완료: {passed} passed, {failed} failed ===");
        }

        private static void Run(string name, Action body, ref int passed, ref int failed)
        {
            try
            {
                body();
                passed++;
                Debug.Log("✓ " + name);
            }
            catch (Exception e)
            {
                failed++;
                Debug.LogError("✗ " + name + " → " + e.Message + "\n" + e.StackTrace);
            }
        }

        // --- ReactiveProperty ---

        private static void TestRPInitialValue()
        {
            var rp = new ReactiveProperty<int>(42);
            if (rp.Value != 42)
            {
                throw new Exception($"Value = {rp.Value}, want 42");
            }
            var rpDefault = new ReactiveProperty<string>();
            if (rpDefault.Value != null)
            {
                throw new Exception($"default Value = {rpDefault.Value}, want null");
            }
        }

        private static void TestRPValueChangeFires()
        {
            var rp = new ReactiveProperty<int>(0);
            int fireCount = 0;
            int lastValue = 0;
            rp.ValueChanged += v => { fireCount++; lastValue = v; };
            rp.Value = 7;
            if (fireCount != 1 || lastValue != 7)
            {
                throw new Exception($"fireCount={fireCount}, lastValue={lastValue}, want 1/7");
            }
            rp.Value = 13;
            if (fireCount != 2 || lastValue != 13)
            {
                throw new Exception($"fireCount={fireCount}, lastValue={lastValue}, want 2/13");
            }
        }

        private static void TestRPSameValueNoFire()
        {
            // EqualityComparer<T>.Default 로 비교해서 같으면 fire 안 함. idempotent setter
            // 가 호출돼도 ViewModel chain 이 불필요하게 깨지지 않는 것이 핵심 invariant.
            var rp = new ReactiveProperty<int>(5);
            int fireCount = 0;
            rp.ValueChanged += _ => fireCount++;
            rp.Value = 5; // 같은 값
            if (fireCount != 0)
            {
                throw new Exception($"fireCount={fireCount}, want 0 (same value must not fire)");
            }
            rp.Value = 6; // 다른 값
            rp.Value = 6; // 다시 같은 값
            if (fireCount != 1)
            {
                throw new Exception($"fireCount={fireCount}, want 1 (5→6 only, 6→6 not)");
            }
        }

        private static void TestRPMultipleSubscribers()
        {
            var rp = new ReactiveProperty<string>("init");
            int sub1 = 0, sub2 = 0, sub3 = 0;
            rp.ValueChanged += _ => sub1++;
            rp.ValueChanged += _ => sub2++;
            rp.ValueChanged += _ => sub3++;
            rp.Value = "changed";
            if (sub1 != 1 || sub2 != 1 || sub3 != 1)
            {
                throw new Exception($"sub1={sub1}, sub2={sub2}, sub3={sub3}, want all 1");
            }
        }

        private static void TestRPDisposeClearsSubscribers()
        {
            var rp = new ReactiveProperty<int>(0);
            int fireCount = 0;
            rp.ValueChanged += _ => fireCount++;
            rp.Value = 1;
            if (fireCount != 1)
            {
                throw new Exception($"pre-dispose fireCount={fireCount}, want 1");
            }
            rp.Dispose();
            rp.Value = 2;
            if (fireCount != 1)
            {
                throw new Exception($"post-dispose fireCount={fireCount}, want 1 (Dispose must clear subscribers)");
            }
        }

        // --- NetworkSession ---

        private static void TestNSHeadersValid()
        {
            var session = new NetworkSession();
            session.SetSession("test-secret-abc", 300);
            var headers = session.GetSessionHeaders();
            if (headers.Count != 1)
            {
                throw new Exception($"headers count = {headers.Count}, want 1");
            }
            if (!headers.TryGetValue(NetworkConfig.SessionHeaderKey, out string val) || val != "test-secret-abc")
            {
                throw new Exception($"X-Secret-Session = {val}, want 'test-secret-abc'");
            }
        }

        private static void TestNSHeadersInvalid()
        {
            // Fresh session — IsValid=false → 빈 dict. login 전 pre-flight 요청이
            // session header 없이 진행되어야 함을 보장.
            var session = new NetworkSession();
            var headers = session.GetSessionHeaders();
            if (headers.Count != 0)
            {
                throw new Exception($"headers count = {headers.Count}, want 0 (no session)");
            }
        }

        private static void TestNSClearSession()
        {
            // ClearSession 이 모든 필드를 reset — 로그아웃 / 401 흐름에서 header 가
            // 더 이상 부착되지 않도록 핵심 가드.
            var session = new NetworkSession();
            session.SetSession("sec", 100);
            if (!session.IsValid)
            {
                throw new Exception("IsValid=false after SetSession, want true");
            }
            session.ClearSession();
            if (session.IsValid)
            {
                throw new Exception("IsValid=true after ClearSession, want false");
            }
            var headers = session.GetSessionHeaders();
            if (headers.Count != 0)
            {
                throw new Exception($"headers count = {headers.Count} after Clear, want 0");
            }
        }
    }
}
