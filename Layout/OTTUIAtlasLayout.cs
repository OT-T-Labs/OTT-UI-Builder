using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Scripting.APIUpdating;
using UnityEditor;
using TMPro;

using ScribanGen;
namespace OTTLabs.UIBuilder
{
    [CreateAssetMenu(menuName = CreateAssetMenuPath, fileName = "OTTUIAtlasLayout")]
    public class OTTUIAtlasLayout : ScriptableObject
    {
        public const string CreateAssetMenuPath = "OTT Labs/UI Builder/Atlas Layout";

        [Tooltip("GUID of the packaged layout this asset was checked out from. Set automatically by Atlas Checkout; lets the tooling reuse an existing checkout instead of creating duplicates.")]
        [HideInInspector] public string sourceLayoutGuid = "";

        public int atlasWidth = 2048;
        public int atlasHeight = 2048;
        [Tooltip("Base file name for the baked atlas texture (without extension). Empty = layout asset name.")]
        public string atlasBaseName = "";

        public Texture2D existingAtlasPreview;

        [Tooltip("Filename for the generated .cs (extension optional). Class name will match the filename (without extension).")]
        public string mainScriptFileName = "UIController.cs";
        [Tooltip("Output folder for baked atlas and UdonCode assets.")]
        public DefaultAsset outputFolder;
        [Tooltip("Output folder for the generated .cs file(s). This should typically be inside the Assets folder to be included in the project. If left empty, files will be generated next to the atlas asset.")]
        public DefaultAsset mainScriptOutputFolder;

        [Header("Canonical Controller (optional)")]
        [Tooltip("GUID (32 hex) to pin on the generated controller script's .meta on first bake, so a shipped prefab that references it heals itself. Empty = off.")]
        public string canonicalScriptGuid = "";
        [Tooltip("GUID to pin on the generated UdonSharpProgramAsset. Empty = off.")]
        public string canonicalProgramAssetGuid = "";

        [Header("Script Generation")]
        [Tooltip("If true, a script will be generated during bake. Requires at least the main template to be assigned.")]
        public bool generateScript = false;
        [Tooltip("Main template for script generation. This is required if generateScript is true.")]
        public ScribanTemplate mainScribanTemplate;
        [Tooltip("Screen template. This is required for to be able to turn screens off")]
        public ScribanTemplate screenScribanTemplate;
        [Tooltip("Application logic template. Rendered once per bake; contributes //[FIELDS], //[DISPATCH], and //[METHODS] under the 'Application' partial key. Use this to inject application-specific state, event handlers, and network callables without touching the main template.")]
        public ScribanTemplate applicationScribanTemplate;
        [Tooltip("Connection/transport template. Rendered once per bake under the 'Connection' partial key. Provides //[FIELDS] (connection state, credentials), //[IMPORTS] (extra using statements), //[UPDATE] (per-tick logic inside the authorized block), and //[METHODS] (transport callbacks, _u_OnConnectionStart, _u_CanDispatch). Swap to change how the atlas communicates.")]
        public ScribanTemplate connectionScribanTemplate;

        [Tooltip("C# namespace for the generated script.")]
        public string scriptNamespace = "OTTUI";
        [Tooltip("UdonBehaviourSyncMode for the generated script (e.g. 'Manual', 'Continuous', 'None').")]
        public string syncMode = "Manual";
        [Tooltip("DefaultExecutionOrder for the generated script. Higher values run later. Default 9999 ensures the generated controller runs after most other behaviours.")]
        public int executionOrder = 9999;
        [Tooltip("Default button template. This is required if generateScript is true and at least one interactable of type Button is present.")]
        public ScribanTemplate buttonScribanTemplate;
        [Tooltip("Default input field template. This is required if generateScript is true and at least one interactable of type InputField is present.")]
        public ScribanTemplate inputFieldScribanTemplate;
        [Tooltip("Default output field template. This is required if generateScript is true and at least one interactable of type OutputField is present.")]
        public ScribanTemplate outputFieldScribanTemplate;
        [Tooltip("Default scroll vertical template. This is required if generateScript is true and at least one interactable of type ScrollVertical is present.")]
        public ScribanTemplate scrollVerticalScribanTemplate;
        [Tooltip("Default scroll horizontal template. This is required if generateScript is true and at least one interactable of type ScrollHorizontal is present.")]
        public ScribanTemplate scrollHorizontalScribanTemplate;
        [Tooltip("Default slider template. This is required if generateScript is true and at least one interactable of type Slider is present.")]
        public ScribanTemplate sliderScribanTemplate;
        [Tooltip("Default URL input field template. This is required if generateScript is true and at least one interactable of type UrlInputField is present.")]
        public ScribanTemplate urlInputFieldScribanTemplate;


        [Tooltip("Material to assign to the render quad renderer during canvas build. Leave empty to keep the existing material.")]
        public Material renderQuadMaterial;

        public bool snapToGrid = true;
        public int gridSize = 8;


        [Serializable]
        public class Screen
        {
            public string name = "Screen1";
            [Tooltip("Per-screen Scriban template override. Overrides the layout-level screenScribanTemplate for this screen only.")]
            public ScribanTemplate scribanTemplate;
            [Tooltip("Override the generated C# field name root (e.g. 'maintenanceMode' -> maintenanceModeScreenIndex). Empty = derive from screen name.")]
            public string fieldName = "";

            [Tooltip("When false this screen (frames, fields, interactables) is excluded from atlas/script baking and canvas builds.")]
            public bool enabled = true;

            // --- Frames ---
            // Each Frame is a separate baked output with its own layers + atlas placement.
            public List<Frame> frames = new List<Frame>();

            // --- Interactables (shared across frames) ---
            public List<Interactable> interactables = new List<Interactable>();
        }

        [Serializable]
        public class Frame
        {
            public string name = "Frame1";
            [Tooltip("Override the generated C# field name root (e.g. 'dialing' -> dialingFrameIndex). Empty = derive from frame name.")]
            public string fieldName = "";

            [Tooltip("MQTT state value(s) that navigate to this frame (e.g. 'dialing' or 'idle,reset,conference'). Comma-separated. Empty = not MQTT-navigable.")]
            public string mqttState = "";

            [Tooltip("When false this frame (layers, index field, MQTT navigation) is excluded from atlas/script baking and canvas builds.")]
            public bool enabled = true;

            // Placement inside the atlas (pixel space, origin bottom-left)
            public RectInt atlasRectPx = new RectInt(0, 0, 512, 512);

            public List<Layer> layers = new List<Layer>();
        }

        [Serializable]
        public class Layer
        {
            public enum LayerSourceType
            {
                Texture,
                Sprite,
                Text,
                ColorFill
            }

            public enum ColorFillMode { Solid, Gradient }
            public enum GradientDirection { Horizontal, Vertical, DiagonalTLBR, DiagonalBLTR, Radial }

            public string name;
            public int order;
            public bool enabled = true;
            public bool locked = false;

            public LayerSourceType sourceType = LayerSourceType.Texture;

            // --- Texture source ---
            public Texture2D texture;

            // --- Sprite source ---
            public Sprite sprite;

            // --- Color Fill source ---
            public Color solidColor = Color.black;
            public ColorFillMode colorFillMode = ColorFillMode.Solid;
            public GradientDirection gradientDirection = GradientDirection.Vertical;
            public Gradient colorFillGradient = new Gradient();

            // --- Tint (Texture and Sprite only; multiply-blend over the source pixels) ---
            public Color tint = Color.white;
            public bool useTintGradient = false;
            public Gradient tintGradient = new Gradient();
            public GradientDirection tintGradientDirection = GradientDirection.Vertical;

            // --- Text source ---
            [Serializable]
            public class TextSource
            {
                public string text = "Hello";
                public TMP_FontAsset font;
                public FontStyles fontStyle = FontStyles.Normal;

                public bool autoSize = false;
                public int fontSize = 32;
                public int minSize = 12;
                public int maxSize = 64;
        
                public Color color = Color.white;
                public TextAlignmentOptions alignment = TextAlignmentOptions.Center;
                public bool wordWrap = true;
        
                public Vector2 padding = Vector2.zero;
            }
        
            public TextSource textSource = new TextSource();
        
            // placement inside frame
            public RectInt rectPx = new RectInt(0,0,128,128);

            // --- Transform ---
            public float rotationDeg = 0f;
            public int repeatX = 1;
            public int repeatY = 1;
            public int repeatSpacingX = 0;
            public int repeatSpacingY = 0;

            // --- Clip mask (Texture and Sprite only) ---
            public bool clipToRect = false;
            public RectInt clipRectPx = new RectInt(0, 0, 128, 128);

            // --- Color Fill options ---
            // When true the fill only paints over pixels that are already opaque and
            // preserves the destination alpha (RGB-only blend).
            public bool preserveAlpha = false;
        }


    [Serializable]
    public class Interactable
    {
    public string name = "Interactable1";

    public enum InteractableType
    {
        Button,
        InputField,
        OutputField,
        ScrollVertical,
        ScrollHorizontal,
        Slider,
        UrlInputField
    }

        public InteractableType type;
    
        public string screenName = ""; // reference only
    
        // Button routing value (still useful for buttons)
        public string value = "";
    
        [Tooltip("Preferred: assign a ScribanTemplate (.sbn). A binding will be generated automatically at bake time.")]
        public ScribanTemplate scribanTemplate;
    
        // Area inside the screen rect (pixel space, origin bottom-left)
        public RectInt rectPx = new RectInt(0, 0, 128, 128);
    
        public bool enabled = true;
        public bool locked = false;
    
        // Type-specific settings payload
        [SerializeReference] public InteractableOptions options;
    
        // Optional helper to keep options in sync (call from your editor tooling when type changes)
        public void EnsureOptionsType()
        {
            if (options == null || !options.IsCompatible(type))
            {
                options = InteractableOptions.CreateDefault(type);
            }
        }
    }
    [Serializable]
    [MovedFrom(false, "VRPhoneUI", "VRPhoneUI.Runtime", "VRPhoneUIAtlasLayout/InteractableOptions")]
    public abstract class InteractableOptions
    {
        public abstract bool IsCompatible(Interactable.InteractableType t);
    
        public static InteractableOptions CreateDefault(Interactable.InteractableType t)
        {
            switch (t)
            {
                case Interactable.InteractableType.Button:          return new ButtonOptions();
                case Interactable.InteractableType.InputField:      return new TMPInputFieldOptions();
                case Interactable.InteractableType.OutputField:     return new TMPOutputFieldOptions();
                case Interactable.InteractableType.ScrollVertical:  return new ScrollOptions { vertical = true };
                case Interactable.InteractableType.ScrollHorizontal:return new ScrollOptions { vertical = false };
                case Interactable.InteractableType.Slider:          return new SliderOptions();
                case Interactable.InteractableType.UrlInputField:   return new UrlInputFieldOptions();
                default:                                            return null;
            }
        }
    }

    [Serializable]
    [MovedFrom(false, "VRPhoneUI", "VRPhoneUI.Runtime", "VRPhoneUIAtlasLayout/ButtonOptions")]
    public class ButtonOptions : InteractableOptions
    {
        // Placeholder for future (e.g. long-press, sound id, etc.)
        public override bool IsCompatible(Interactable.InteractableType t) => t == Interactable.InteractableType.Button;
    }

    [Serializable]
    public class TMPTextStyle
    {
        [Header("Main Settings")]
        public TMP_FontAsset fontAsset;
        public Material materialPreset;
        public FontStyles fontStyle = FontStyles.Normal;
        public float fontSize = 14f;
        public bool autoSize = false;
        public float fontSizeMin = 10f;
        public float fontSizeMax = 36f;
        public Color vertexColor = Color.white;
    
        [Header("Alignment / Layout")]
        public TextAlignmentOptions alignment = TextAlignmentOptions.MidlineLeft;
        public bool wordWrapping = true;
        public TextOverflowModes overflow = TextOverflowModes.Truncate;
    
        [Header("Mapping")]
        public TextureMappingOptions horizontalMapping = TextureMappingOptions.Character;
        public TextureMappingOptions verticalMapping = TextureMappingOptions.Character;
    
        [Header("Extra Settings")]
        public Vector4 margins = Vector4.zero; // Left, Top, Right, Bottom
        public bool richText = true;
        public bool raycastTarget = false;
        public bool maskable = true;
        public bool parseEscapeCharacters = true;
        public bool visibleDescender = true;
    
        public TMP_SpriteAsset spriteAsset;
        public TMP_StyleSheet styleSheet;
    
        public bool kerning = true;
        public bool extraPadding = false;
    }

    [Flags]
    public enum InputFieldTriggerFlags
    {
        None           = 0,
        OnEndEdit      = 1 << 0,
        OnSelect       = 1 << 1,
        OnDeselect     = 1 << 2,
        OnValueChanged = 1 << 3,
    }

    [Flags]
    public enum OutputFieldTriggerFlags
    {
        None       = 0,
        OnSelect   = 1 << 0,
        OnDeselect = 1 << 1,
    }

    [Serializable]
    [MovedFrom(false, "VRPhoneUI", "VRPhoneUI.Runtime", "VRPhoneUIAtlasLayout/TMPInputFieldOptions")]
    public class TMPInputFieldOptions : InteractableOptions
    {
        public override bool IsCompatible(Interactable.InteractableType t) => t == Interactable.InteractableType.InputField;

        [Header("Trigger")]
        [Tooltip("Which TMP_InputField events fire SendCustomEvent on the Udon script. Multiple may be selected.")]
        public InputFieldTriggerFlags triggers = InputFieldTriggerFlags.OnEndEdit;

        [Header("Input Behaviour")]
        public bool interactable = true;
        public bool readOnly = false;
        public int characterLimit = 0;
        public int lineLimit = 0;
        public TMP_InputField.ContentType contentType = TMP_InputField.ContentType.Standard;
        public TMP_InputField.LineType lineType = TMP_InputField.LineType.SingleLine;

        [Header("Defaults")]
        public string initialText = "";
        public string placeholderText = "";

        [Header("Selection")]
        public Color selectionColor = new Color(0.659f, 0.808f, 1f, 0.502f);

        [Header("Text Style")]
        public TMPTextStyle textStyle = new TMPTextStyle();

        [Header("Placeholder Style")]
        public TMPTextStyle placeholderStyle = new TMPTextStyle { vertexColor = new Color(1f, 1f, 1f, 0.5f), fontStyle = FontStyles.Italic };
    }

    [Serializable]
    [MovedFrom(false, "VRPhoneUI", "VRPhoneUI.Runtime", "VRPhoneUIAtlasLayout/TMPOutputFieldOptions")]
    public class TMPOutputFieldOptions : InteractableOptions
    {
        public override bool IsCompatible(Interactable.InteractableType t) => t == Interactable.InteractableType.OutputField;

        [Header("Trigger")]
        [Tooltip("Which TMP_InputField events fire SendCustomEvent on the Udon script. None = no event binding.")]
        public OutputFieldTriggerFlags triggers = OutputFieldTriggerFlags.None;

        [Header("Output Behaviour")]
        public bool interactable = false;
        public bool readOnly = true;
        public int characterLimit = 0;
        public int lineLimit = 0;
        public TMP_InputField.ContentType contentType = TMP_InputField.ContentType.Standard;
        public TMP_InputField.LineType lineType = TMP_InputField.LineType.MultiLineNewline;
        public string initialText = "";

        [Header("Selection")]
        public Color selectionColor = new Color(0.659f, 0.808f, 1f, 0.502f);

        [Header("Text Style")]
        public TMPTextStyle textStyle = new TMPTextStyle();

        [Header("Raycasts")]
        [Tooltip("Off (the default): clicks pass through the field to whatever lies under it, usually a button whose label or state the field shows. TMP_InputField creates a caret over its text at runtime that is a raycast target and would swallow those clicks. On: the field catches clicks itself (the behaviour before 1.2.0).")]
        public bool blockRaycasts = false;
    }

    /// <summary>
    /// A live uGUI Scrollbar on the canvas. The handle is a real-time Image; bake the track into the atlas underneath. Every
    /// value change fires SendCustomEvent(_u_[method]) on the controller, which reads the value from its
    /// [Screen]_[Name]_[Value]_Scrollbar field: 0 at the left or bottom, 1 at the other end.
    /// </summary>
    [Serializable]
    [MovedFrom(false, "VRPhoneUI", "VRPhoneUI.Runtime", "VRPhoneUIAtlasLayout/ScrollOptions")]
    public class ScrollOptions : InteractableOptions
    {
        public bool vertical = true;
        [Tooltip("Value after a canvas build. The controller usually pushes its own value at start.")]
        public float defaultValue01 = 0.5f;
        [Tooltip("Number of positions the handle can stop at. 0 = smooth.")]
        public int steps = 0;

        [Header("Look (live Images on the canvas)")]
        [Tooltip("Colour of the whole rect. Transparent by default: bake the track into the atlas instead. It stays a raycast target either way.")]
        public Color backgroundColor = new Color(0f, 0f, 0f, 0f);
        public Color handleColor = Color.white;
        [Tooltip("Share of the track that the handle covers, for example how much of a list is visible at once.")]
        public float handleSize01 = 0.2f;
    
        public override bool IsCompatible(Interactable.InteractableType t)
            => t == Interactable.InteractableType.ScrollVertical || t == Interactable.InteractableType.ScrollHorizontal;
    }

    /// <summary>Direction a Slider fills in (mirrors UnityEngine.UI.Slider.Direction; this assembly has no uGUI reference).</summary>
    public enum SliderDirection
    {
        LeftToRight,
        RightToLeft,
        BottomToTop,
        TopToBottom
    }

    /// <summary>
    /// A live uGUI Slider on the canvas. Unlike the rest of the UI it is not baked: the fill and the handle are
    /// real-time Images, so the value can be seen while it is dragged; bake the track (and any tick marks or labels)
    /// into the atlas underneath. Every value change fires SendCustomEvent(_u_[method]) on the controller, which reads
    /// the value from its [Screen]_[Name]_[Value]_Slider field.
    /// </summary>
    [Serializable]
    public class SliderOptions : InteractableOptions
    {
        public override bool IsCompatible(Interactable.InteractableType t) => t == Interactable.InteractableType.Slider;

        [Header("Value")]
        public float minValue = 0f;
        public float maxValue = 1f;
        public bool wholeNumbers = false;
        [Tooltip("Value after a canvas build. The controller usually pushes its own value at start.")]
        public float defaultValue = 0.5f;
        public SliderDirection direction = SliderDirection.LeftToRight;

        [Header("Look (live Images on the canvas)")]
        [Tooltip("Colour of the whole slider rect. Transparent by default: bake the track into the atlas instead. It stays a raycast target either way.")]
        public Color backgroundColor = new Color(0f, 0f, 0f, 0f);
        public Color fillColor = new Color(1f, 0.70f, 0.28f, 1f);
        [Tooltip("Thickness of the fill bar across the slider in atlas pixels, centred. 0 = the full rect.")]
        public int fillThicknessPx = 0;
        public bool showHandle = true;
        public Color handleColor = Color.white;
        [Tooltip("Handle size along the slider in atlas pixels. The handle is centred on the end of the fill.")]
        public int handleLengthPx = 16;
        [Tooltip("Handle size across the slider in atlas pixels, centred. 0 = the full rect.")]
        public int handleThicknessPx = 0;
    }

    [Flags]
    public enum UrlInputFieldTriggerFlags
    {
        None           = 0,
        OnEndEdit      = 1 << 0,
        OnValueChanged = 1 << 1,
    }

    /// <summary>
    /// A VRChat VRCUrlInputField on the canvas: the only way a world gets a VRCUrl from a link a player types or pastes
    /// at runtime. It draws with legacy uGUI Text (VRCUrlInputField is not a TMP field); bake the field's box into the
    /// atlas underneath. The selected triggers fire SendCustomEvent(_u_[method]) on the controller, which reads the link
    /// with GetUrl() from its [Screen]_[Name]_[Value]_Field field. Sizes are atlas pixels.
    /// </summary>
    [Serializable]
    public class UrlInputFieldOptions : InteractableOptions
    {
        public override bool IsCompatible(Interactable.InteractableType t) => t == Interactable.InteractableType.UrlInputField;

        [Header("Trigger")]
        [Tooltip("Which VRCUrlInputField events fire SendCustomEvent on the Udon script. OnEndEdit = Enter, or the field losing focus.")]
        public UrlInputFieldTriggerFlags triggers = UrlInputFieldTriggerFlags.OnEndEdit;

        [Header("Input Behaviour")]
        public int characterLimit = 0;
        public string placeholderText = "Paste a link, then press Enter";

        [Header("Text (legacy uGUI Text)")]
        [Tooltip("Font of the text and the placeholder. Empty = VRChat's Inconsolata (Unity's built-in font if the SDK has none).")]
        public Font font;
        [Tooltip("Font size in atlas pixels.")]
        public int fontSizePx = 16;
        public Color textColor = Color.white;
        public Color placeholderColor = new Color(1f, 1f, 1f, 0.5f);
        public FontStyle placeholderFontStyle = FontStyle.Italic;
        public TextAnchor alignment = TextAnchor.MiddleLeft;
        [Tooltip("Inset of the text from the rect edges in atlas pixels (x left and right, y top and bottom).")]
        public Vector2Int paddingPx = new Vector2Int(6, 2);

        [Header("Look (live Graphics on the canvas)")]
        [Tooltip("Colour of the whole field rect. Transparent by default: bake the box into the atlas instead. It stays a raycast target either way.")]
        public Color backgroundColor = new Color(0f, 0f, 0f, 0f);
        public Color caretColor = Color.white;
        public Color selectionColor = new Color(0.659f, 0.808f, 1f, 0.502f);
    }

        public List<Screen> screens = new List<Screen>();
    }
}
