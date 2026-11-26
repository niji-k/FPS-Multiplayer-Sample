using Fps.Net;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Fps.Game
{
    /// <summary>
    /// Loads the gameplay scene (<c>Assets/Scenes/Game.unity</c>) additively while you are in a room
    /// and unloads it when you leave (C8c, A40). MainMenu stays loaded underneath with the menus, the
    /// room overlay and the network objects. While the game scene is loaded it is the active scene
    /// (its lighting applies) and MainMenu's own camera, audio listener and lights are switched off.
    /// </summary>
    public sealed class GameScene : MonoBehaviour
    {
        public const string SceneName = "Game";

        private GameSession session;
        private Scene menuScene;
        private AsyncOperation loading;
        private AsyncOperation unloading;

        private void Start()
        {
            session = GetComponent<GameSession>();
            if (session == null) { enabled = false; return; }
            session.Entered += Load;
            session.Left += Unload;
            SceneManager.sceneLoaded += OnSceneLoaded;
            if (session.InRoom) Load();
        }

        private void OnDestroy()
        {
            SceneManager.sceneLoaded -= OnSceneLoaded;
            if (session == null) return;
            session.Entered -= Load;
            session.Left -= Unload;
        }

        private static Scene GameSceneHandle => SceneManager.GetSceneByName(SceneName);

        private void Load()
        {
            if (loading != null || GameSceneHandle.isLoaded) return;
            if (unloading != null) return; // Loaded again when the unload finishes (see Unload).
            menuScene = SceneManager.GetActiveScene();
            loading = SceneManager.LoadSceneAsync(SceneName, LoadSceneMode.Additive);
            if (loading == null) Debug.LogError($"[Game] Scene '{SceneName}' is not in the build list.");
        }

        private void OnSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            if (scene.name != SceneName) return;
            loading = null;
            if (!session.InRoom) { Unload(); return; } // Left while it was loading.
            SetMenuWorld(false);
            SceneManager.SetActiveScene(scene);
        }

        private void Unload()
        {
            Scene scene = GameSceneHandle;
            if (!scene.isLoaded || unloading != null) return;
            SetMenuWorld(true);
            if (menuScene.IsValid() && menuScene.isLoaded) SceneManager.SetActiveScene(menuScene);
            unloading = SceneManager.UnloadSceneAsync(scene);
            unloading.completed += _ =>
            {
                unloading = null;
                if (session != null && session.InRoom) Load(); // Re-entered a room meanwhile.
            };
        }

        /// <summary>MainMenu's camera, audio listener and lights: off while the game scene shows the world.</summary>
        private void SetMenuWorld(bool on)
        {
            if (!menuScene.IsValid() || !menuScene.isLoaded) return;
            foreach (GameObject root in menuScene.GetRootGameObjects())
            {
                foreach (Camera c in root.GetComponentsInChildren<Camera>(true)) c.enabled = on;
                foreach (AudioListener l in root.GetComponentsInChildren<AudioListener>(true)) l.enabled = on;
                foreach (Light l in root.GetComponentsInChildren<Light>(true)) l.enabled = on;
            }
        }
    }
}
