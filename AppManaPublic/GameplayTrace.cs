using System.Runtime.InteropServices;
using UnityEngine;

namespace AppManaPublic
{
    /// <summary>Write a timestamped gameplay event to the active WebGL session on the Unity main thread.</summary>
    public static class GameplayTrace
    {
#if UNITY_WEBGL && !UNITY_EDITOR
        [DllImport("__Internal")] private static extern int AppManaGameplayEvent(string name, string fields);
#endif
        /// <param name="attributes">A serializable object with up to 16 scalar public fields.</param>
        public static bool TryAddSpanEvent<T>(string name, T attributes)
        {
#if UNITY_WEBGL && !UNITY_EDITOR
            return AppManaGameplayEvent(name, JsonUtility.ToJson(attributes)) != 0;
#else
            return false;
#endif
        }
    }
}
