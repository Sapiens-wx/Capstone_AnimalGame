using System;
using UnityEngine.SceneManagement;

namespace AnimalGame.MainUI
{
    internal static class GameSceneTransition
    {
        internal static bool CanLoad(string path)
        {
            if (string.IsNullOrEmpty(path)) return false;
            if (SceneUtility.GetBuildIndexByScenePath(path) >= 0) return true;
#if UNITY_EDITOR
            return UnityEditor.AssetDatabase.LoadAssetAtPath<UnityEditor.SceneAsset>(path) != null;
#else
            return false;
#endif
        }

        internal static void Load(string path)
        {
            int buildIndex = SceneUtility.GetBuildIndexByScenePath(path);
            if (buildIndex >= 0)
            {
                SceneManager.LoadSceneAsync(buildIndex);
                return;
            }
#if UNITY_EDITOR
            UnityEditor.SceneManagement.EditorSceneManager.LoadSceneAsyncInPlayMode(
                path, new LoadSceneParameters(LoadSceneMode.Single));
#else
            throw new InvalidOperationException($"Scene is excluded from the build: {path}");
#endif
        }
    }
}
