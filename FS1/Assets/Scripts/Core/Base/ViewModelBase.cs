using System;
using System.Threading.Tasks;
using Cysharp.Threading.Tasks;

namespace FS1.Core.Base
{
    public abstract class ViewModelBase : IDisposable
    {
        public virtual UniTask InitializeAsync(object parameter = null)
        {
            return UniTask.CompletedTask;
        }

        public virtual void OnAppearing() { }

        public virtual void OnDisappearing() { }

        public virtual void Dispose() { }
    }
}
