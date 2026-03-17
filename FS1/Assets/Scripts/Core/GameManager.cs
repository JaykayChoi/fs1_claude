using System;
using UnityEngine;

namespace FS1.Core
{
    /// <summary>
    /// Main game manager handling game state and core systems
    /// </summary>
    public class GameManager : MonoBehaviour
    {
        public static GameManager Instance { get; private set; }
        
        [Header("Game State")]
        [SerializeField] private GameState currentState = GameState.MainMenu;
        
        [Header("Game Settings")]
        [SerializeField] private float gameSpeed = 1.0f;
        [SerializeField] private bool isPaused = false;
        
        // Events
        public event Action<GameState, GameState> OnGameStateChanged;
        public event Action<bool> OnPauseStateChanged;
        public event Action<float> OnGameSpeedChanged;
        
        public enum GameState
        {
            MainMenu,
            Loading,
            Playing,
            Paused,
            GameOver,
            Quitting
        }
        
        private void Awake()
        {
            if (Instance != null && Instance != this)
            {
                Destroy(gameObject);
                return;
            }
            
            Instance = this;
            DontDestroyOnLoad(gameObject);
            
            Initialize();
        }
        
        private void Initialize()
        {
            Debug.Log("GameManager initialized");
            
            // Set target frame rate for mobile/PC
            Application.targetFrameRate = 60;
            
            // Initialize other core systems here
        }
        
        /// <summary>
        /// Change the current game state
        /// </summary>
        public void ChangeState(GameState newState)
        {
            if (currentState == newState) return;
            
            GameState previousState = currentState;
            currentState = newState;
            
            Debug.Log($"Game state changed: {previousState} -> {newState}");
            OnGameStateChanged?.Invoke(previousState, newState);
            
            HandleStateTransition(previousState, newState);
        }
        
        private void HandleStateTransition(GameState from, GameState to)
        {
            switch (to)
            {
                case GameState.Playing:
                    SetPaused(false);
                    break;
                    
                case GameState.Paused:
                    SetPaused(true);
                    break;
                    
                case GameState.MainMenu:
            break;
            }
        }
        
        /// <summary>
        /// Set game pause state
        /// </summary>
        public void SetPaused(bool paused)
        {
            if (isPaused == paused) return;
            
            isPaused = paused;
            Time.timeScale = paused ? 0f : gameSpeed;
            
            Debug.Log($"Game paused: {paused}");
            OnPauseStateChanged?.Invoke(paused);
            
            if (paused && currentState == GameState.Playing)
            {
                ChangeState(GameState.Paused);
            }
            else if (!paused && currentState == GameState.Paused)
            {
                ChangeState(GameState.Playing);
            }
        }
        
        /// <summary>
        /// Set game speed multiplier
        /// </summary>
        public void SetGameSpeed(float speed)
        {
            if (speed <= 0f)
            {
                Debug.LogWarning("Game speed must be greater than 0");
                return;
            }
            
            gameSpeed = speed;
            
            if (!isPaused)
            {
                Time.timeScale = gameSpeed;
            }
            
            OnGameSpeedChanged?.Invoke(gameSpeed);
        }
        
        /// <summary>
        /// Get current game state
        /// </summary>
        public GameState GetCurrentState() => currentState;
        
        /// <summary>
        /// Check if game is paused
        /// </summary>
        public bool IsPaused() => isPaused;
        
        /// <summary>
        /// Get current game speed
        /// </summary>
        public float GetGameSpeed() => gameSpeed;
        
        /// <summary>
        /// Quit the game (handles different platforms)
        /// </summary>
        public void QuitGame()
        {
            ChangeState(GameState.Quitting);
            
            // Save game data before quitting
            SaveGame();
            
#if UNITY_EDITOR
            UnityEditor.EditorApplication.isPlaying = false;
#else
            Application.Quit();
#endif
        }
        
        private void SaveGame()
        {
            // TODO: Implement save system
            Debug.Log("Game saved");
        }
        
        private void OnApplicationQuit()
        {
            SaveGame();
        }
        
        private void OnApplicationPause(bool pauseStatus)
        {
            // Handle mobile app pause/resume
            if (pauseStatus && currentState == GameState.Playing)
            {
                SetPaused(true);
            }
        }
    }
}