using Fps.Net;
using UnityEngine;

namespace Fps.Game
{
    /// <summary>
    /// Adds <see cref="GameSession"/> (gameplay protocol) and <see cref="GameScene"/> (loads the Game
    /// scene while in a room) next to MainMenu's NetClient/RoomSession at startup (A18, A40). The
    /// gameplay itself lives in <c>Assets/Scenes/Game.unity</c>.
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
            if (room.GetComponent<GameScene>() == null) room.gameObject.AddComponent<GameScene>();
        }
    }
}
