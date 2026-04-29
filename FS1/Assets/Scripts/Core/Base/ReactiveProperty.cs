using System;
using System.Collections.Generic;

namespace FS1.Core.Base
{
    /// <summary>
    /// Read-only view of a ReactiveProperty. Consumers (Views, Binders) get
    /// the current value and ValueChanged subscription, but cannot mutate.
    /// </summary>
    public interface IReadOnlyReactiveProperty<T>
    {
        T Value { get; }
        event Action<T> ValueChanged;
    }

    public class ReactiveProperty<T> : IReadOnlyReactiveProperty<T>, IDisposable
    {
        private T value;
        public event Action<T> ValueChanged;

        public T Value
        {
            get => value;
            set
            {
                if (!EqualityComparer<T>.Default.Equals(this.value, value))
                {
                    this.value = value;
                    ValueChanged?.Invoke(value);
                }
            }
        }

        public ReactiveProperty(T initialValue = default)
        {
            value = initialValue;
        }

        public void Dispose()
        {
            ValueChanged = null;
        }
    }
}
