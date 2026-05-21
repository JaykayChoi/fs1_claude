using System;
using System.Collections.Generic;
using UnityEngine.SceneManagement;
using VContainer.Unity;

#if UNITY_EDITOR || DEVELOPMENT_BUILD
namespace FS1.Game.DebugTools.Console
{
    /// <summary>
    /// The ONE place in the console subsystem that touches
    /// SceneManager.activeSceneChanged. Fans out notifications to every
    /// IConsoleSceneObserver injected by VContainer.
    /// </summary>
    /// <remarks>
    /// Must be registered with RegisterEntryPoint so VContainer calls
    /// Initialize() right after container build (DI_GUIDE §7 Rule 4 — lazy
    /// Singleton + ctor-side subscription was the reference incident).
    /// </remarks>
    public sealed class ConsoleSceneObserver : IInitializable, IDisposable
    {
        private readonly IConsoleSceneObserver[] observers;

        public ConsoleSceneObserver(IEnumerable<IConsoleSceneObserver> observers)
        {
            // Snapshot to array so iteration is allocation-free at scene-change
            // time.
            var list = new List<IConsoleSceneObserver>();
            foreach (IConsoleSceneObserver o in observers)
            {
                if (o != null)
                {
                    list.Add(o);
                }
            }
            this.observers = list.ToArray();
        }

        public void Initialize()
        {
            SceneManager.activeSceneChanged += HandleActiveSceneChanged;
        }

        public void Dispose()
        {
            SceneManager.activeSceneChanged -= HandleActiveSceneChanged;
        }

        private void HandleActiveSceneChanged(Scene from, Scene to)
        {
            string fromName = from.IsValid() ? from.name : string.Empty;
            string toName = to.IsValid() ? to.name : string.Empty;

            for (int i = 0; i < observers.Length; i++)
            {
                // One misbehaving observer should not stop the rest from
                // resetting. Log and continue.
                try
                {
                    observers[i].OnActiveSceneChanged(fromName, toName);
                }
                catch (Exception ex)
                {
                    UnityEngine.Debug.LogException(ex);
                }
            }
        }
    }
}
#endif
