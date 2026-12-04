using System.Diagnostics;
using Debug = UnityEngine.Debug;

namespace WolfPack.Infrastructure
{
    public static class GameLogger
    {
        [Conditional("UNITY_EDITOR")]
        public static void Log(string message)
        {
            Debug.Log(message);
        }

        [Conditional("UNITY_EDITOR")]
        public static void LogWarning(string message)
        {
            Debug.LogWarning(message);
        }
    }
}
