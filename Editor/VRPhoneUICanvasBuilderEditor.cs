#if UNITY_EDITOR
using UnityEditor;
using UnityEngine;
using VRPhoneUI;

namespace VRPhoneUI.Editor
{
    [CustomEditor(typeof(VRPhoneUIAtlasLayout))]
    public class VRPhoneUIAtlasLayoutEditor : UnityEditor.Editor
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
                VRPhoneUIAtlasLayoutWindow.Open();
            }
        }
    }

    [CustomEditor(typeof(VRPhoneUICanvasBuilder))]
    public class VRPhoneUICanvasBuilderEditor : UnityEditor.Editor
    {
        public override void OnInspectorGUI()
        {
            DrawDefaultInspector();

            GUILayout.Space(10);
            EditorGUILayout.HelpBox(
                "This component links a VRPhoneUIAtlasLayout asset to its scene objects.\n" +
                "One component per screen. Use the Canvas Builder window to build.",
                MessageType.Info);

            if (GUILayout.Button("Open Canvas Builder", GUILayout.Height(28)))
            {
                var window = VRPhoneUIAtlasLayoutWindow.Open();
                window.SelectSceneRef((VRPhoneUICanvasBuilder)target);
            }
        }
    }
}
#endif
