using System;
using System.Collections.Generic;

namespace FS1.Core.Base
{
    public class ReactiveProperty<T> : IDisposable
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
