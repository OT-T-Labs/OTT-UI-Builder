using UnityEngine;

/// <summary>
/// Per-screen scene component. Attach one per phone screen in your scene.
/// Links a VRPhoneUIAtlasLayout asset (assigned as a ScriptableObject) to
/// its scene GameObjects and per-screen build settings.
/// Stripped from player builds automatically (editor-only workflow).
/// </summary>
[AddComponentMenu("OTT Labs/VRPhone/VRPhone UI Scene Reference (Canvas Builder)")]
public class VRPhoneUICanvasBuilder : MonoBehaviour
{
    [Header("MQTT Settings")]
    [Tooltip("UdonMQTT Manager component to link to the screen controller.")]
    public Component mqttManager;
    [Tooltip("Connection ID to assign to the screen controller. -1 = unset.")]
    public int connectionId = -1;

    [Tooltip("MQTT topic prefix to assign to the screen controller.")]
    public string mqttTopicPrefix = "udonmqtt/vrphone";

    [Header("Layout")]
    [Tooltip("Drag a VRPhoneUIAtlasLayout asset here.")]
    public ScriptableObject atlasLayout;

    [Header("Scene References")]
    [Tooltip("Renderer of the visual screen quad (used as placement reference)")]
    public Renderer renderQuadRenderer;

    [Tooltip("Screen controller component (button clicks are routed here). In VRChat this is typically an UdonBehaviour, but we keep it as Component to avoid SDK dependencies.")]
    public Component targetScreenController;

    [Header("Canvas Root")]
    [Tooltip("Empty GameObject used as the root for the generated World Space Canvas + buttons.\nIf left empty, the builder will look for a child named 'VRPhoneCanvasRoot' under the render quad.")]
    public Transform canvasRoot;

    [Header("Canvas Settings")]
    [Tooltip("Meters in front of the render quad to place the Canvas (to avoid z-fighting).")]
    public float canvasForwardOffsetMeters = -0.0015f;

    [Tooltip("UI units per meter. Typical: 1000 (so 1000 UI units = 1m).")]
    public float uiUnitsPerMeter = 1000f;

    [Header("Hierarchy")]
    [Tooltip("Delete children under each screen group that are not in the layout anymore")]
    public bool deleteOrphans = true;
}
