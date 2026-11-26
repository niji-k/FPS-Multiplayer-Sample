namespace Fps.Game
{
    /// <summary>Shared gameplay constants. The first three must match the server (A14).</summary>
    public static class GameConstants
    {
        public const float PlayerRadius = 0.4f;
        public const float PlayerHeight = 1.8f;
        public const float EyeHeight = 1.6f;

        // Client-only movement feel (A12: movement is client-authoritative).
        public const float Gravity = 20f;        // m/s²
        public const float JumpHeight = 1.2f;   // m
        public const float MouseSensitivity = 0.1f; // degrees per pixel

        public const float MoveSendHz = 20f;     // ReqMove rate (A16)
        public const float InterpolationDelay = 0.1f; // seconds behind the newest snapshot (A17)
    }
}
