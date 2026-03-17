using UnityEngine;

namespace FS1.Core
{
    /// <summary>
    /// Initializes core systems on game start
    /// </summary>
    public class Bootstrap : MonoBehaviour
    {
        [Header("Core Prefabs")]
        [SerializeField] private GameObject gameManagerPrefab;
        [SerializeField] private GameObject eventSystemPrefab;
        
        [Header("Initialization Settings")]
        [SerializeField] private bool skipSplashScreen = false;
        [SerializeField] private string initialScene = "MainMenu";
        
        private void Awake()
        {
            InitializeCoreSystems();
            ConfigureApplication();
        }
        
        private void InitializeCoreSystems()
        {
            if (FindObjectOfType<EventSystem>() == null)
            {
                if (eventSystemPrefab != null)
                {
                    Instantiate(eventSystemPrefab);
                }
                else
                {
                    GameObject eventSystemObj = new GameObject("EventSystem");
                    eventSystemObj.AddComponent<EventSystem>();
                }
            }
            
            if (FindObjectOfType<GameManager>() == null)
            {
                if (gameManagerPrefab != null)
                {
                    Instantiate(gameManagerPrefab);
                }
                else
                {
                    GameObject gameManagerObj = new GameObject("GameManager");
                    gameManagerObj.AddComponent<GameManager>();
                }
            }
            
            Debug.Log("Core systems initialized");
        }
        
        private void ConfigureApplication()
        {
            ConfigurePlatformSettings();
            ConfigureQualitySettings();
            ConfigureInputSystem();
        }
        
        private void ConfigurePlatformSettings()
        {
            #if UNITY_IOS || UNITY_ANDROID
            Screen.sleepTimeout = SleepTimeout.NeverSleep;
            Application.targetFrameRate = 60;
            #else
            Application.targetFrameRate = -1;
            #endif
            
            QualitySettings.vSyncCount = 0;
        }
        
        private void ConfigureQualitySettings()
        {
            #if UNITY_IOS || UNITY_ANDROID
            QualitySettings.SetQualityLevel(2, true);
            #else
            QualitySettings.SetQualityLevel(4, true);
            #endif
        }
        
        private void ConfigureInputSystem()
        {
            // Configured via Unity's New Input System
        }
        
        private void Start()
        {
            // Load initial scene after a short delay
            Invoke(nameof(LoadInitialScene), 0.5f);
        }
        
        private void LoadInitialScene()
        {
            // SceneManager will handle this
            Debug.Log($"Loading initial scene: {initialScene}");
            
            // For now, just log - SceneManager will be implemented separately
            // SceneManager.LoadScene(initialScene);
        }
        
        /// <summary>
        /// Called when all systems are ready
        /// </summary>
        public void OnSystemsReady()
        {
            Debug.Log("All systems ready - game can start");
            
            // Notify GameManager
            GameManager.Instance?.ChangeState(GameManager.GameState.MainMenu);
        }
    }
}