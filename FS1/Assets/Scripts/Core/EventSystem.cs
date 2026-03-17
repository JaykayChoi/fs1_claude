using System;
using System.Collections.Generic;
using UnityEngine;

namespace FS1.Core
{
    /// <summary>
    /// Simple event bus system for decoupled communication
    /// </summary>
    public class EventSystem : MonoBehaviour
    {
        private static EventSystem instance;
        
        private Dictionary<Type, List<Delegate>> eventHandlers;
        
        private void Awake()
        {
            if (instance != null && instance != this)
            {
                Destroy(gameObject);
                return;
            }
            
            instance = this;
            DontDestroyOnLoad(gameObject);
            
            eventHandlers = new Dictionary<Type, List<Delegate>>();
        }
        
        /// <summary>
        /// Subscribe to an event type
        /// </summary>
        public static void Subscribe<T>(Action<T> handler) where T : struct
        {
            if (instance == null)
            {
                Debug.LogError("EventSystem not initialized");
                return;
            }
            
            Type eventType = typeof(T);
            
            if (!instance.eventHandlers.ContainsKey(eventType))
            {
                instance.eventHandlers[eventType] = new List<Delegate>();
            }
            
            instance.eventHandlers[eventType].Add(handler);
        }
        
        /// <summary>
        /// Unsubscribe from an event type
        /// </summary>
        public static void Unsubscribe<T>(Action<T> handler) where T : struct
        {
            if (instance == null) return;
            
            Type eventType = typeof(T);
            
            if (instance.eventHandlers.ContainsKey(eventType))
            {
                instance.eventHandlers[eventType].Remove(handler);
            }
        }
        
        /// <summary>
        /// Publish an event to all subscribers
        /// </summary>
        public static void Publish<T>(T eventData) where T : struct
        {
            if (instance == null)
            {
                Debug.LogError("EventSystem not initialized");
                return;
            }
            
            Type eventType = typeof(T);
            
            if (instance.eventHandlers.ContainsKey(eventType))
            {
                // Copy list to avoid modification during iteration
                var handlers = new List<Delegate>(instance.eventHandlers[eventType]);
                
                foreach (Delegate handler in handlers)
                {
                    try
                    {
                        (handler as Action<T>)?.Invoke(eventData);
                    }
                    catch (Exception e)
                    {
                        Debug.LogError($"Error in event handler for {eventType}: {e}");
                    }
                }
            }
        }
        
        /// <summary>
        /// Clear all event handlers (useful for scene transitions)
        /// </summary>
        public static void ClearAll()
        {
            if (instance == null) return;
            
            instance.eventHandlers.Clear();
        }
        
        /// <summary>
        /// Clear handlers for a specific event type
        /// </summary>
        public static void Clear<T>() where T : struct
        {
            if (instance == null) return;
            
            Type eventType = typeof(T);
            
            if (instance.eventHandlers.ContainsKey(eventType))
            {
                instance.eventHandlers[eventType].Clear();
            }
        }
    }
    
    // Example event definitions
    public struct GameStateChangedEvent
    {
        public GameManager.GameState PreviousState;
        public GameManager.GameState NewState;
    }
    
    public struct PlayerMoneyChangedEvent
    {
        public int OldAmount;
        public int NewAmount;
        public int Difference;
    }
    
    public struct CropPlantedEvent
    {
        public string CropId;
        public Vector3 Position;
    }
    
    public struct ItemCollectedEvent
    {
        public string ItemId;
        public int Quantity;
    }
}