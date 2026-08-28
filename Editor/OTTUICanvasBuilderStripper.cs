#if UNITY_EDITOR
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace OTTLabs.UIBuilder.Editor
{
    /// <summary>
    /// Destroys every OTTUICanvasBuilder component before the scene is
    /// packaged for a build (including VRChat world uploads).
    /// This strips the serialized references (atlasLayout, sprites, etc.)
    /// so they are not dragged into the uploaded asset bundle.
    /// </summary>
    public class OTTUICanvasBuilderStripper : IProcessSceneWithReport
    {
        public int callbackOrder => 0;

        public void OnProcessScene(Scene scene, BuildReport report)
        {
            // Skip during Play mode (report is null when not a real build).
            if (report == null)
                return;

            foreach (var root in scene.GetRootGameObjects())
            {
                foreach (var builder in root.GetComponentsInChildren<OTTUICanvasBuilder>(true))
                {
                    Object.DestroyImmediate(builder);
                }
            }
        }
    }
}
#endif
