using Fps.Net;
using UnityEngine;

namespace Fps.Game
{
    /// <summary>
    /// Adds the gameplay layer at runtime, so the MainMenu scene needs no new objects (decision A18):
    /// a <see cref="GameSession"/> next to the scene's NetClient/RoomSession, and a "Game" root with
    /// <see cref="GameWorld"/> (arena, characters, bullets, HUD).
    /// </summary>
    public static class GameBootstrap
    {
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            RoomSession room = RoomSession.Instance != null
                ? RoomSession.Instance
                : Object.FindFirstObjectByType<RoomSession>();
            if (room == null) return; // A scene without networking (e.g. SampleScene).
            if (room.GetComponent<GameSession>() == null) room.gameObject.AddComponent<GameSession>();
            if (GameWorld.Instance == null)
            {
                var go = new GameObject("Game");
                Object.DontDestroyOnLoad(go);
                go.AddComponent<GameWorld>();
            }
        }
    }
}
