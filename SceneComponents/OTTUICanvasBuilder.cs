using UnityEngine;

namespace OTTLabs.UIBuilder
{
    /// <summary>
    /// Per-screen scene component. Attach one per UI screen in your scene.
    /// Links a OTTUIAtlasLayout asset (assigned as a ScriptableObject) to
    /// its scene GameObjects and per-screen build settings.
    /// Stripped from player builds automatically (editor-only workflow).
    /// </summary>
    [AddComponentMenu(AddComponentMenuPath)]
    public class OTTUICanvasBuilder : MonoBehaviour
    {
        public const string AddComponentMenuPath = "OTT Labs/UI Builder/Canvas Builder (Scene Reference)";

        [Header("Controller Bindings (optional)")]
        [Tooltip("UdonMQTT Manager component to link to the screen controller.")]
        public Component mqttManager;
        [Tooltip("Connection ID to assign to the screen controller. -1 = unset.")]
        public int connectionId = -1;

        [Tooltip("MQTT topic prefix to assign to the screen controller. Empty = not copied into the controller.")]
        public string mqttTopicPrefix = "";

        [Header("Layout")]
        [Tooltip("Drag an OTTUIAtlasLayout asset here. Typed as ScriptableObject because the layout assembly is Editor-only.")]
        public ScriptableObject atlasLayout;

        [Header("Scene References")]
        [Tooltip("Renderer of the visual screen quad (used as placement reference)")]
        public Renderer renderQuadRenderer;

        [Tooltip("Screen controller component (button clicks are routed here). In VRChat this is typically an UdonBehaviour, but we keep it as Component to avoid SDK dependencies.")]
        public Component targetScreenController;

        [Header("Canvas Root")]
        [Tooltip("Empty GameObject used as the root for the generated World Space Canvas + buttons.\nIf left empty, the builder will look for a child named 'UICanvasRoot' under the render quad (the legacy name 'VRPhoneCanvasRoot' is still found).")]
        public Transform canvasRoot;

        [Header("Canvas Settings")]
        [Tooltip("Meters in front of the render quad to place the Canvas (to avoid z-fighting).")]
        public float canvasForwardOffsetMeters = -0.0015f;

        [Tooltip("UI units per meter. Typical: 1000 (so 1000 UI units = 1m).")]
        public float uiUnitsPerMeter = 1000f;

        [Tooltip("The UI grows and shrinks with the scale of this object, so its texts keep their size relative to the screen. Off: UI Units Per Meter applies at every scale.")]
        public bool scaleWithObject;

        [Header("Hierarchy")]
        [Tooltip("Delete children under each screen group that are not in the layout anymore")]
        public bool deleteOrphans = true;

        /// <summary>UI units per meter in the world, with the scale of this object taken into account.</summary>
        public float EffectiveUnitsPerMeter
        {
            get
            {
                if (!scaleWithObject) return uiUnitsPerMeter;
                Vector3 s = transform.lossyScale;
                float scale = (Mathf.Abs(s.x) + Mathf.Abs(s.y) + Mathf.Abs(s.z)) / 3f;
                return scale > 1e-6f ? uiUnitsPerMeter / scale : uiUnitsPerMeter;
            }
        }
    }
}
