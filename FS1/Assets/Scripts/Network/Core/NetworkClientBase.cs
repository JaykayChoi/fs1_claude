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
    public abstract class NetworkClientBase
    {
        protected readonly NetworkSession session;
        protected readonly NetworkEventBus eventBus;
        protected readonly NetworkConfig config;

        public event Action OnSessionExpired;
        public event Action<string> OnNetworkError;
        public event Action<Proto> OnServerError;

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

        protected void PublishL2CResponse<T>(T data)
        {
            if (data == null)
            {
                return;
            }
            DispatchResponseEffects(data);
            eventBus.Publish(data);
        }

        private void DispatchResponseEffects<T>(T data)
        {
            IReadOnlyList<Item> itemDiff = TryExtractList(data, "ItemDiff", itemDiffPropertyCache, typesWithoutItemDiff);
            if (itemDiff != null && itemDiff.Count > 0)
            {
                eventBus.Publish(new ItemDiffEvent(itemDiff));
            }

            IReadOnlyList<Item> itemStatus = TryExtractList(data, "ItemStatus", itemStatusPropertyCache, typesWithoutItemStatus);
            if (itemStatus != null && itemStatus.Count > 0)
            {
                eventBus.Publish(new ItemStatusEvent(itemStatus));
            }
        }

        private static readonly ConcurrentDictionary<Type, PropertyInfo> itemDiffPropertyCache =
            new ConcurrentDictionary<Type, PropertyInfo>();
        private static readonly ConcurrentDictionary<Type, byte> typesWithoutItemDiff =
            new ConcurrentDictionary<Type, byte>();
        private static readonly ConcurrentDictionary<Type, PropertyInfo> itemStatusPropertyCache =
            new ConcurrentDictionary<Type, PropertyInfo>();
        private static readonly ConcurrentDictionary<Type, byte> typesWithoutItemStatus =
            new ConcurrentDictionary<Type, byte>();

        private static IReadOnlyList<Item> TryExtractList<T>(
            T data,
            string propertyName,
            ConcurrentDictionary<Type, PropertyInfo> positiveCache,
            ConcurrentDictionary<Type, byte> negativeCache)
        {
            Type type = typeof(T);
            if (type == typeof(object))
            {
                Debug.LogWarning($"[NetworkClientBase] PublishL2CResponse called with T=object; {propertyName} dispatch skipped to avoid cache poisoning.");
                return null;
            }

            if (negativeCache.ContainsKey(type))
            {
                return null;
            }

            if (!positiveCache.TryGetValue(type, out PropertyInfo prop))
            {
                prop = type.GetProperty(propertyName, BindingFlags.Public | BindingFlags.Instance);
                if (prop == null
                    || !typeof(IReadOnlyList<Item>).IsAssignableFrom(prop.PropertyType))
                {
                    negativeCache.TryAdd(type, 0);
                    return null;
                }
                positiveCache.TryAdd(type, prop);
            }

            return prop.GetValue(data) as IReadOnlyList<Item>;
        }

        private void HandleError<T>(NetworkResponse<T> response, Action<Proto> onError)
        {
            if (response.StatusCode == 401)
            {
                session.ClearSession();
                OnSessionExpired?.Invoke();
                Debug.LogWarning("[NetworkClientBase] Session expired");
            }
            else if (response.ErrorData != null)
            {
                var error = response.ErrorData.Info;
                if (error.Handle != EErrorHandle.None)
                {
                    OnServerError?.Invoke(error);
                }
                onError?.Invoke(error);
                Debug.LogWarning($"[NetworkClientBase] Request error: {error.Code}");
            }
            else
            {
                OnNetworkError?.Invoke($"HTTP {response.StatusCode}");
                Debug.LogError($"[NetworkClientBase] Network error: HTTP {response.StatusCode}");
            }
        }
    }
}
