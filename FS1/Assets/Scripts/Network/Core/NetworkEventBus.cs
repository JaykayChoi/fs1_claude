using System;
using System.Collections.Generic;

namespace FS1.Network.Core
{
    public class NetworkEventBus
    {
        private readonly Dictionary<Type, Delegate> handlers = new Dictionary<Type, Delegate>();

        public void Subscribe<T>(Action<T> handler)
        {
            var type = typeof(T);
            if (handlers.TryGetValue(type, out Delegate existing))
            {
                handlers[type] = Delegate.Combine(existing, handler);
            }
            else
            {
                handlers[type] = handler;
            }
        }

        public void Unsubscribe<T>(Action<T> handler)
        {
            var type = typeof(T);
            if (handlers.TryGetValue(type, out Delegate existing))
            {
                var result = Delegate.Remove(existing, handler);
                if (result == null)
                {
                    handlers.Remove(type);
                }
                else
                {
                    handlers[type] = result;
                }
            }
        }

        public void Publish<T>(T data)
        {
            var type = typeof(T);
            if (handlers.TryGetValue(type, out Delegate existing))
            {
                ((Action<T>)existing)?.Invoke(data);
            }
        }

        public void Clear()
        {
            handlers.Clear();
        }
    }
}
