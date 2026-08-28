#if UNITY_EDITOR
using UnityEditor;
using UnityEngine;
using OTTLabs.UIBuilder;

namespace OTTLabs.UIBuilder.Editor
{
    [CustomEditor(typeof(OTTUIAtlasLayout))]
    public class OTTUIAtlasLayoutEditor : UnityEditor.Editor
    {
        public override void OnInspectorGUI()
        {
            DrawDefaultInspector();

            GUILayout.Space(10);
            EditorGUILayout.HelpBox(
                "Canvas buttons are generated in the Editor from this layout asset.\n" +
                "Use the Canvas Builder window to pick scene references (render quad, controller, canvas root) and build.",
                MessageType.Info);

            if (GUILayout.Button("Open Canvas Builder"))
            {
                OTTUIAtlasLayoutWindow.Open();
            }
        }
    }

    [CustomEditor(typeof(OTTUICanvasBuilder))]
    public class OTTUICanvasBuilderEditor : UnityEditor.Editor
    {
        public override void OnInspectorGUI()
        {
            DrawDefaultInspector();

            GUILayout.Space(10);
            EditorGUILayout.HelpBox(
                "This component links an " + nameof(OTTUIAtlasLayout) + " asset to its scene objects.\n" +
                "One component per screen. Use the Canvas Builder window to build.",
                MessageType.Info);

            if (GUILayout.Button("Open Canvas Builder", GUILayout.Height(28)))
            {
                var window = OTTUIAtlasLayoutWindow.Open();
                window.SelectSceneRef((OTTUICanvasBuilder)target);
            }
        }
    }
}
#endif
