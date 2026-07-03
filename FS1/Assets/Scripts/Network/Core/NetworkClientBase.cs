using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Reflection;
using Cysharp.Threading.Tasks;
using UnityEngine;
using FS1.Cms;
using FS1.Network.L2C;
using FS1.Network.Errors;

namespace FS1.Network.Core
{
    // Transport base for every FS1.Network.Clients client (currently ILobbyClient /
    // LobbyClient). Owns the session/event-bus/config triad and funnels every request
    // through SendAsync, which publishes success via PublishL2CResponse and routes
    // failure through HandleError (EErrorHandle: Toast/Close/Login) before forwarding to
    // the caller's onError. See OnTransientServerError below for why a 5xx failure is
    // deliberately NOT folded into OnSessionExpired.
    public abstract class NetworkClientBase
    {
        protected readonly NetworkSession session;
        protected readonly NetworkEventBus eventBus;
        protected readonly NetworkConfig config;

        public event Action OnSessionExpired;
        public event Action<string> OnNetworkError;
        public event Action<Proto> OnServerError;

        // Phase A0 walking skeleton / Codex Finding 3:
        // 5xx 는 server 측 transient failure — session 자체는 유효할 수 있음. ClearSession +
        // OnSessionExpired 로 일괄 처리하면 outage 동안 전 클라가 동시에 re-login 시도 →
        // thundering herd amplifier. 별도 이벤트로 분리해 caller 가 retry 정책을 결정.
        public event Action<long> OnTransientServerError;

        protected NetworkClientBase(NetworkSession session, NetworkEventBus eventBus, NetworkConfig config)
        {
            this.session = session;
            this.eventBus = eventBus;
            this.config = config;
        }

        public NetworkSession Session => session;

        public void On<T>(Action<T> handler) => eventBus.Subscribe(handler);
        public void Off<T>(Action<T> handler) => eventBus.Unsubscribe(handler);

        protected async UniTask<NetworkResponse<TRes>> SendAsync<TReq, TRes>(
            string url,
            TReq request,
            bool withSessionHeaders,
            Action<TRes> onSuccess,
            Action<Proto> onError)
        {
            var headers = withSessionHeaders ? session.GetSessionHeaders() : null;
            var response = await HttpTransport.PostAsync<TReq, TRes>(url, request, headers);

            if (response.IsSuccess)
            {
                onSuccess?.Invoke(response.Data);
                PublishL2CResponse(response.Data);
            }
            else
            {
                HandleError(response, onError);
            }
            return response;
        }

        // SendWithRetry wraps SendAsync with backoff+jitter retry for 5xx transient
        // failures. Only callers marked with [Idempotent] should use this — see
        // IdempotentAttribute for the eligibility criterion.
        //
        // Retry policy:
        //   max 3 retries (4 total attempts)
        //   delay = RetryBaseMs * (attempt + 1) + Random.Range(0, RetryJitterMs)
        //   = [100..600, 200..700, 300..800] for default 100/500.
        //
        // Stop conditions:
        //   - 2xx success → return immediately.
        //   - 4xx application error → return immediately (no retry).
        //   - 5xx → retry up to limit; final 5xx → fall through to HandleError
        //     (which fires OnTransientServerError, not OnSessionExpired).
        //   - StatusCode 0 (network unreachable) → fall through to HandleError
        //     (which fires OnSessionExpired since URL cannot be used).
        //
        // jitter 가 클라 간 동시 재시도 lockstep 을 막아 thundering herd 회피.
        protected const int RetryMaxAttempts = 3;
        protected const int RetryBaseMs = 100;
        protected const int RetryJitterMs = 500;

        protected async UniTask<NetworkResponse<TRes>> SendWithRetry<TReq, TRes>(
            string url,
            TReq request,
            bool withSessionHeaders,
            Action<TRes> onSuccess,
            Action<Proto> onError)
        {
            NetworkResponse<TRes> response = default;
            for (int attempt = 0; attempt <= RetryMaxAttempts; attempt++)
            {
                var headers = withSessionHeaders ? session.GetSessionHeaders() : null;
                response = await HttpTransport.PostAsync<TReq, TRes>(url, request, headers);

                if (response.IsSuccess)
                {
                    onSuccess?.Invoke(response.Data);
                    PublishL2CResponse(response.Data);
                    return response;
                }

                // Only 5xx is retryable. 4xx / status-0 fall through to HandleError.
                bool isTransient = response.StatusCode >= 500 && response.StatusCode < 600;
                if (!isTransient || attempt == RetryMaxAttempts)
                {
                    HandleError(response, onError);
                    return response;
                }

                int delayMs = RetryBaseMs * (attempt + 1) + UnityEngine.Random.Range(0, RetryJitterMs);
                Debug.LogWarning(
                    $"[NetworkClientBase] SendWithRetry attempt {attempt + 1} got {response.StatusCode}, retrying in {delayMs}ms");
                await UniTask.Delay(delayMs);
            }
            return response;
        }

        protected void PublishL2CResponse<T>(T data)
        {
            if (data == null)
            {
                return;
            }
            DispatchResponseEffects(data);
            eventBus.Publish(data);
        }

        // HF-2 testability seam: the actual extraction+publish lives in this internal
        // static method so it is unit-testable without constructing a transport (the
        // private generic below is unreachable from an editor test asm — abstract type,
        // protected ctor). The generic delegates here; behavior is identical. Static is
        // safe because the reflection caches are static and the method only touches its
        // two args. `data` is boxed object: extractors key the caches off data.GetType()
        // (the real runtime type), not a generic T, so the cache discipline is preserved.
        private void DispatchResponseEffects<T>(T data) => DispatchResponseEffectsCore(data, eventBus);

        internal static void DispatchResponseEffectsCore(object data, NetworkEventBus bus)
        {
            if (data == null)
            {
                return;
            }

            IReadOnlyList<Item> itemDiff = TryExtractList<Item>(data, "ItemDiff", itemDiffPropertyCache, typesWithoutItemDiff);
            if (itemDiff != null && itemDiff.Count > 0)
            {
                bus.Publish(new ItemDiffEvent(itemDiff));
            }

            IReadOnlyList<Item> itemStatus = TryExtractList<Item>(data, "ItemStatus", itemStatusPropertyCache, typesWithoutItemStatus);
            if (itemStatus != null && itemStatus.Count > 0)
            {
                bus.Publish(new ItemStatusEvent(itemStatus));
            }

            // Facility GRANT (cheat item / mail attachments). The response's Facility field
            // is a List<co.FFacility> of newly-granted facilities. Reuse the existing
            // FacilityBuy event (→ FacilityStore.HandleFacilityBuy → UpsertFacility,
            // additive upsert-by-id) rather than inventing a new facility event — but
            // FacilityBuy carries a SINGLE Facility, so FAN OUT one event per element
            // (a cheat amount>1 or a multi-attach mail can grant several). This is the
            // online half of DD1; the localbackend LocalGrantSideEffectPublisher publishes the same FacilityBuy(s).
            IReadOnlyList<Facility> facilities =
                TryExtractList<Facility>(data, "Facility", facilityPropertyCache, typesWithoutFacility);
            if (facilities != null && facilities.Count > 0)
            {
                for (int i = 0; i < facilities.Count; i++)
                {
                    bus.Publish(new L2C.FacilityBuy { Facility = facilities[i] });
                }
            }

            // Crew GRANT (cheat item / mail attachments). The response's Crew field is a
            // List<co.FCrew> of granted crew. Reuse the crew/hire response packet
            // L2C.CrewHire (→ CrewStore.HandleCrewHire → UpsertCrews, additive
            // upsert-by-No) rather than a dedicated event — but CrewHire carries a SINGLE
            // Crew, so FAN OUT one event per element, exactly like the Facility→FacilityBuy
            // fan-out above. The localbackend LocalGrantSideEffectPublisher publishes the same CrewHire(s).
            IReadOnlyList<Crew> crew = TryExtractList<Crew>(data, "Crew", crewPropertyCache, typesWithoutCrew);
            if (crew != null && crew.Count > 0)
            {
                for (int i = 0; i < crew.Count; i++)
                {
                    bus.Publish(new L2C.CrewHire { Crew = crew[i] });
                }
            }

            // TrackDiff is a single reference-type object (co.TrackDiff), not a List<Item>,
            // so it uses its own typed extractor (TryExtractTrackDiff) rather than
            // TryExtractList. Symmetric to ItemDiff/ItemStatus above: the transport stays
            // presentation-agnostic — it only republishes the payload as a TrackDiffEvent
            // for TrackStore to ingest, never opens UI.
            //
            // The server field is a VALUE-type co.FTrackDiff with no omitempty (mirrors
            // ItemDiff), so the JSON carries a PRESENT (empty) TrackDiff object even when the
            // acquisition changed no track — the Unity reference field therefore deserializes
            // NON-null on every response. "No change" is signalled by EMPTINESS (no PlayTrack
            // keys AND no real MainQuest), not by null. So we skip empty diffs here — exactly
            // as the ItemDiff path skips an empty Items list — to avoid publishing a no-op
            // event (which would fire MainQuestChanged for nothing).
            FS1.Network.TrackDiff trackDiff = TryExtractTrackDiff(data);
            if (!IsTrackDiffEmpty(trackDiff))
            {
                bus.Publish(new TrackDiffEvent(trackDiff));
            }
        }

        // A TrackDiff is "no change" when it carries no play-track keys AND no real main quest
        // (null, or the rowless/zero sentinel No==0). The server emits a present-but-empty
        // object on no-change responses (value type, no omitempty), so this emptiness test —
        // not a null check — is the real no-op signal. Mirrors HandleTrackDiff's own guard.
        private static bool IsTrackDiffEmpty(FS1.Network.TrackDiff trackDiff)
        {
            if (trackDiff == null)
            {
                return true;
            }
            bool hasPlayTracks = trackDiff.PlayTracks != null && trackDiff.PlayTracks.Count > 0;
            bool hasMainQuest = trackDiff.MainQuest != null && trackDiff.MainQuest.No.Value != 0;
            return !hasPlayTracks && !hasMainQuest;
        }

        private static readonly ConcurrentDictionary<Type, PropertyInfo> itemDiffPropertyCache =
            new ConcurrentDictionary<Type, PropertyInfo>();
        private static readonly ConcurrentDictionary<Type, byte> typesWithoutItemDiff =
            new ConcurrentDictionary<Type, byte>();
        private static readonly ConcurrentDictionary<Type, PropertyInfo> itemStatusPropertyCache =
            new ConcurrentDictionary<Type, PropertyInfo>();
        private static readonly ConcurrentDictionary<Type, byte> typesWithoutItemStatus =
            new ConcurrentDictionary<Type, byte>();
        private static readonly ConcurrentDictionary<Type, PropertyInfo> trackDiffPropertyCache =
            new ConcurrentDictionary<Type, PropertyInfo>();
        private static readonly ConcurrentDictionary<Type, byte> typesWithoutTrackDiff =
            new ConcurrentDictionary<Type, byte>();
        // Facility/Crew GRANT extractor caches (G14). Mirror the ItemDiff/ItemStatus pair
        // exactly: a positive cache (response type → the matched list property) and a
        // negative cache (response types proven to lack the field) so the reflection runs
        // once per response type. The caches are PER (type, propertyName) pair, so the
        // Facility-field cache is distinct from the Crew-field cache even though both list
        // element types differ — keep them separate, never share an instance.
        private static readonly ConcurrentDictionary<Type, PropertyInfo> facilityPropertyCache =
            new ConcurrentDictionary<Type, PropertyInfo>();
        private static readonly ConcurrentDictionary<Type, byte> typesWithoutFacility =
            new ConcurrentDictionary<Type, byte>();
        private static readonly ConcurrentDictionary<Type, PropertyInfo> crewPropertyCache =
            new ConcurrentDictionary<Type, PropertyInfo>();
        private static readonly ConcurrentDictionary<Type, byte> typesWithoutCrew =
            new ConcurrentDictionary<Type, byte>();

        // Generalized over the list element type (TElem) so one helper extracts the
        // Item lists (ItemDiff / ItemStatus) AND the grant lists (Facility / Crew). The
        // type key is the RUNTIME type of `data` (data.GetType()), not a compile-time
        // generic — DispatchResponseEffectsCore receives a boxed `object`, so reflecting
        // off the concrete response type is correct and the cache stays keyed by the real
        // packet type. The generated list fields are List<TElem>, which implements
        // IReadOnlyList<TElem>, so the assignability check matches them.
        private static IReadOnlyList<TElem> TryExtractList<TElem>(
            object data,
            string propertyName,
            ConcurrentDictionary<Type, PropertyInfo> positiveCache,
            ConcurrentDictionary<Type, byte> negativeCache)
        {
            if (data == null)
            {
                return null;
            }
            Type type = data.GetType();

            if (negativeCache.ContainsKey(type))
            {
                return null;
            }

            if (!positiveCache.TryGetValue(type, out PropertyInfo prop))
            {
                prop = type.GetProperty(propertyName, BindingFlags.Public | BindingFlags.Instance);
                if (prop == null
                    || !typeof(IReadOnlyList<TElem>).IsAssignableFrom(prop.PropertyType))
                {
                    negativeCache.TryAdd(type, 0);
                    return null;
                }
                positiveCache.TryAdd(type, prop);
            }

            return prop.GetValue(data) as IReadOnlyList<TElem>;
        }

        // TrackDiff variant of TryExtractList: extracts the single co.TrackDiff property
        // (not a list of Item) by reflection, with the same positive/negative type caching
        // discipline. Returns null when the response type has no TrackDiff property or the
        // value is null (no track change this acquisition). Kept separate from
        // TryExtractList because the payload type differs (TrackDiff vs IReadOnlyList<Item>).
        private static FS1.Network.TrackDiff TryExtractTrackDiff(object data)
        {
            if (data == null)
            {
                return null;
            }
            Type type = data.GetType();

            if (typesWithoutTrackDiff.ContainsKey(type))
            {
                return null;
            }

            if (!trackDiffPropertyCache.TryGetValue(type, out PropertyInfo prop))
            {
                prop = type.GetProperty("TrackDiff", BindingFlags.Public | BindingFlags.Instance);
                if (prop == null
                    || !typeof(FS1.Network.TrackDiff).IsAssignableFrom(prop.PropertyType))
                {
                    typesWithoutTrackDiff.TryAdd(type, 0);
                    return null;
                }
                trackDiffPropertyCache.TryAdd(type, prop);
            }

            return prop.GetValue(data) as FS1.Network.TrackDiff;
        }

        // HandleError 는 네 가지 실패 mode 를 분리해 처리한다:
        //
        //   Mode 1 — 401 authoritative session 만료 → ClearSession + OnSessionExpired
        //   Mode 2 — StatusCode 0 (UnityWebRequest network failure) → 동일하게 처리
        //            (URL 도달 불가 = 사실상 session 못 씀)
        //   Mode 3 — 5xx server transient → OnTransientServerError. session 유지.
        //            caller (SendWithRetry) 가 backoff+jitter 로 재시도.
        //   Mode 4 — 4xx with ErrorData → application error (game logic), 기존 경로
        private void HandleError<T>(NetworkResponse<T> response, Action<Proto> onError)
        {
            // Mode 1: authoritative session invalidation.
            if (response.StatusCode == 401)
            {
                session.ClearSession();
                OnSessionExpired?.Invoke();
                Debug.LogWarning("[NetworkClientBase] Session invalidated (401)");
                return;
            }

            // Mode 2: URL unreachable. UnityWebRequest reports 0 for connection/DNS/timeout failures.
            if (response.StatusCode == 0)
            {
                session.ClearSession();
                OnSessionExpired?.Invoke();
                Debug.LogWarning("[NetworkClientBase] Network failure (status 0) — URL unreachable");
                return;
            }

            // Mode 3: transient server failure. DO NOT clear session — outage may be brief.
            if (response.StatusCode >= 500 && response.StatusCode < 600)
            {
                OnTransientServerError?.Invoke(response.StatusCode);
                if (response.ErrorData != null)
                {
                    onError?.Invoke(response.ErrorData.Info);
                }
                Debug.LogWarning($"[NetworkClientBase] Transient {response.StatusCode} — session preserved");
                return;
            }

            // Mode 4: application error (4xx with ErrorData payload).
            if (response.ErrorData != null)
            {
                var error = response.ErrorData.Info;
                if (error.Handle != EErrorHandle.None)
                {
                    OnServerError?.Invoke(error);
                }
                onError?.Invoke(error);
                Debug.LogWarning($"[NetworkClientBase] Request error: {error.Code}");
                return;
            }

            // Fallback: unclassified network error (4xx without ErrorData).
            OnNetworkError?.Invoke($"HTTP {response.StatusCode}");
            Debug.LogError($"[NetworkClientBase] Network error: HTTP {response.StatusCode}");
        }
    }
}
