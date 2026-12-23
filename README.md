# OTT UI Builder

An atlas-based UI builder for VRChat worlds. A layout asset describes screens, frames, layers and interactables; the editor tooling bakes them into one texture atlas, generates an UdonSharp controller from Scriban templates and builds the invisible world-space canvas that turns button presses into `SendCustomEvent` calls on that controller.

The UI itself is **not a real-time canvas**. The screen is a flat quad whose shader pans and zooms over the baked atlas; the generated controller only switches the UV rect (via `MaterialPropertyBlock`) when the active screen or frame changes. The exceptions are the live parts on the canvas: TMP output fields and, since 1.1.0, [sliders](#sliders), whose fill and handle are real uGUI Images over a baked track. Everything in this package runs in the Unity Editor only - nothing from it ships in the uploaded world except the generated controller, the baked texture and the canvas it builds.

---

## What it is

| Part | Type | Description |
|---|---|---|
| `OTTUIAtlasLayout` | ScriptableObject (`Layout/`) | Single source of truth: screens, frames, layers, interactables, atlas size, output folders and the Scriban templates used for script generation. Editor-only assembly. |
| `OTTUIAtlasBaker` | static Editor class | Bakes the atlas texture from the layout and renders the Scriban templates (via **ScribanGen**) into the UdonSharp controller. Also owns the read-only-package checkout logic. |
| `OTTUICanvasBuilder` | MonoBehaviour (`SceneComponents/`) | Scene glue: links a layout asset to the render quad, the canvas root and the controller, plus optional MQTT bindings. Compiled for all platforms so scenes can reference it, but stripped from every build. |
| `OTTUICanvasBuildPipeline` | internal static Editor class | Builds the world-space hit-detection canvas (uGUI buttons, TMP input fields, live sliders) from the layout and writes the screen/frame index arrays into the controller. |
| `OTTUIAtlasLayoutWindow` | EditorWindow | The layout editor: screen/frame/layer editing with live preview, interactable placement, scene reference management, bake and build buttons. |
| `OTTUICanvasBuilderStripper` | `IProcessSceneWithReport` | Destroys every `OTTUICanvasBuilder` component while a scene is packaged (including VRChat world uploads) so the layout asset, sprites and templates are never dragged into the asset bundle. |
| `Templates/Screens/Screen.sbn` | Scriban template | Default per-screen template: declares the `<field>ScreenIndex` / `<field>FrameIndex` fields the canvas builder populates. |

The builder ships no controller template of its own. Consumers (VR Phone World Edition, the Smart Home and KSP panels) bring their own main / application / connection / interactable templates and get a controller that follows the contract in [Controller contract](#controller-contract).

---

## Installation

Distributed as a VPM package (`de.ott-labs.ott-ui-builder`). Add one of these listings to VCC or ALCOM, then add **OTT UI Builder** to a world project:

- https://ott-labs.pages.ott-labs.de/vpm/index.json (home listing)
- https://eurofurence-vr.pages.ott-labs.de/vpm/index.json (mirrored, alongside VR Phone World Edition)

### Dependencies

| Package | Version | Notes |
|---|---|---|
| `com.vrchat.worlds` | >= 3.7.0 | The builder code has no compile-time dependency on the SDK, but the VRC UI shape component, the super-sampled UI material and the `UdonBehaviour` click target are resolved from it at build time. |
| `de.ott-labs.scriban-gen` | >= 1.0.4 | Scriban template engine and the `.sbn` importer. |
| `com.unity.textmeshpro` | 3.0.6 | Comes with the VRChat world template. VPM cannot declare it; it must be present in the project. |

---

## Quick start

1. **Create a layout asset:** `Assets -> Create -> OTT Labs -> UI Builder -> Atlas Layout`.
2. **Open the layout editor:** `OTT Labs -> UI Builder -> Layout Editor` and assign the layout asset at the top of the window.
3. **Design the screens** in the *Editor* tab: add screens, add frames to each screen (one atlas rect per frame), stack layers (texture, sprite, text, colour fill) inside the frames, and place interactables (buttons, input fields, output fields, scroll areas, sliders) in the right-hand pane.
4. **Add the scene component:** select the GameObject that owns the screen quad and either press *Add to Selected* in the *Builder & Settings* tab or use `Add Component -> OTT Labs -> UI Builder -> Canvas Builder (Scene Reference)`. Assign `renderQuadRenderer`, `canvasRoot` and `targetScreenController`; the window creates a `ScreenController` child and attaches the generated script once it exists.
5. **Configure generation** in the *Builder & Settings* tab: output folder, base name, the main / screen / application / connection templates, the per-type interactable templates, `generateScript`, namespace, sync mode and execution order.
6. **Bake and build:** tick *Bake & Attach Udon Script*, *Bake Texture* and *Build Canvas & Bake Udon Script values* and press **Build** (or **Bake All** in the toolbar). When the script is new or has changed, the window waits until Unity has compiled it and then attaches it and builds the canvas by itself.

### Packaged layouts are read-only

A layout that lives in `Packages/` (for example the one shipped with VR Phone World Edition) cannot be baked in place. The window offers **Checkout Atlas to Assets/** (interactive, pick a folder); `BakeScript` and `BakeAtlas` also check out automatically to `Assets/OTT UI Generated/<layout name>`. The checkout remembers its source in `sourceLayoutGuid`, so repeated bakes reuse the same checkout instead of creating duplicates, and scene components pointing at the packaged asset are rewired to the checkout.

### Disabling screens and frames

`Screen.enabled` / `Frame.enabled` exclude an item from atlas baking, script generation, MQTT navigation and canvas builds. Indices are compacted over the enabled subset, so after toggling always re-bake script and atlas **and rebuild the canvas**, otherwise the serialized index fields and UV arrays in the scene go stale. A screen with no enabled frames counts as disabled. Disabled frames keep their atlas rect reserved so re-enabling never overlaps. Disabling a screen or frame whose index field a template references breaks the generated script; the baker warns by field name.

---

## Layout asset

```
OTTUIAtlasLayout
├── atlasWidth / atlasHeight, atlasBaseName, outputFolder, mainScriptOutputFolder
├── mainScriptFileName (class name = file name without extension, default UIController.cs)
├── generateScript, scriptNamespace (default OTTUI), syncMode (Manual), executionOrder (9999)
├── mainScribanTemplate, screenScribanTemplate, applicationScribanTemplate, connectionScribanTemplate
├── buttonScribanTemplate, inputFieldScribanTemplate, outputFieldScribanTemplate,
│   scrollVerticalScribanTemplate, scrollHorizontalScribanTemplate, sliderScribanTemplate,
│   urlInputFieldScribanTemplate
├── renderQuadMaterial, snapToGrid, gridSize
├── canonicalScriptGuid, canonicalProgramAssetGuid   (optional, see below)
└── screens[]
    ├── name, fieldName, enabled, scribanTemplate (per-screen override)
    ├── frames[]
    │   ├── name, fieldName, mqttState, enabled, atlasRectPx
    │   └── layers[]  (Texture | Sprite | Text | ColorFill; order, tint, repeat, clip, rotation)
    └── interactables[]
        └── name, type, value, rectPx, scribanTemplate, enabled, options (SerializeReference)
```

- **Frames** are the atlas tiles. One screen has one or more frames; the controller shows one frame of one screen at a time.
- **Layers** are baked bottom-up by `order`. Text layers render through TextMeshPro at bake time.
- **Interactables** are placed on the screen's first frame and shared by all frames of that screen. `type` is one of `Button`, `InputField`, `OutputField`, `ScrollVertical`, `ScrollHorizontal`, `Slider`, `UrlInputField`; `options` holds the matching `ButtonOptions`, `TMPInputFieldOptions`, `TMPOutputFieldOptions`, `ScrollOptions`, `SliderOptions` or `UrlInputFieldOptions` (TMP style, trigger flags, scroll settings, slider range and look, URL field text and look).
- **fieldName** overrides the C# field root derived from the display name (frame "Call Ended" -> `callEndedFrameIndex`). Renaming a screen or frame changes the generated field name and breaks template references to it; set `fieldName` instead.
- **mqttState** lists the state strings (comma-separated) that navigate to a frame; see [MQTT navigation](#mqtt-navigation).

---

## Template system

Script generation is a two-level render. Every interactable, screen, application and connection template is rendered first; their output is split into sections and grouped into *partials*; then the main template is rendered once with those partials injected.

### Templates

| Template | Layout field | Rendered | Typical content |
|---|---|---|---|
| Main | `mainScribanTemplate` | once, last | The whole controller class; emits `{{ partials.<Group>.<Key> }}` at the right places. |
| Screen | `screenScribanTemplate` or `Screen.scribanTemplate` | once per enabled screen | Index fields. The shipped `Templates/Screens/Screen.sbn` is the default. |
| Application | `applicationScribanTemplate` | once | App state, event handlers, network callables. |
| Connection | `connectionScribanTemplate` | once | Transport: connection fields, subscribe/unsubscribe, per-tick logic, receive path. |
| Interactable | `Interactable.scribanTemplate`, falling back to the per-type default (`buttonScribanTemplate`, ...) | once per enabled interactable | The `_u_<method>` handler and its dispatch case. |

### Section markers

A rendered template is split on `//[KEY]` marker lines. Text before the first marker is discarded (template header comments). A template with no markers is treated as `//[METHODS]` in full.

| Marker | Group | Where the main template usually emits it | Indent applied by the baker |
|---|---|---|---|
| `//[FIELDS]` | `Fields` | Serialized / private field region | none |
| `//[DISPATCH]` | `Dispatch` | Inside the `switch (name)` of the input dispatcher | none |
| `//[METHODS]` | `Methods` | Class member region | +8 spaces |
| `//[UPDATE]` | `Update` | Inside the authorized block of the update loop | +16 spaces |
| `//[IMPORTS]` | `Imports` | Top-level `using` statements | none |
| `//[EDITOR_REFRESH]` | `EditorRefresh` | Inside the editor state refresh method | +12 spaces |

Any other `//[KEY]` is accepted and collected, but only the six groups above are exposed to the main template. `//[SINGLETON]` marks an interactable template that declares class-level members (synced variables, network callables); the baker strips the line and refuses to use that template for more than one interactable.

### Partial groups and keys

The main template receives `partials.<Group>.<Key>`; a missing combination is `null`, so guard with `{{ if partials.Fields.Application != null }}`.

| Key | Source |
|---|---|
| `Screen` | All screen renders, concatenated |
| `Application` | The application template |
| `Connection` | The connection template |
| `Button`, `InputField`, `OutputField`, `ScrollVertical`, `ScrollHorizontal`, `Slider`, `UrlInputField` | All interactable renders of that type, concatenated |
| `MQTTNav` | Generated by the baker: the `_u_NavigateByMQTTState` method (only under `Methods`, only when at least one enabled frame has `mqttState`) |

### Template context

Variables available in the **main template**:

| Variable | Layout field | Default |
|---|---|---|
| `class_name` | derived from `mainScriptFileName` | - |
| `namespace` | `scriptNamespace` | `OTTUI` |
| `sync_mode` | `syncMode` | `Manual` |
| `execution_order` | `executionOrder` | `9999` |
| `partials` | - | the nested partial object |
| `layout`, `base_name`, `api` | - | the layout asset, the bake base name, the api name table |

The **application** and **connection** templates get `layout` as model plus `class_name`, `namespace`, `base_name` and `api`.

The **screen template** gets the `Screen` as model plus `screen_index`, `screen_field_name`, `frames_meta` (list of `{ name, field_name, index }` for the enabled frames), `class_name`, `namespace`, `base_name` and `layout`.

**Interactable templates** get the interactable model (also as `model`, `item` and `it`):

| Variable | Meaning |
|---|---|
| `name`, `value`, `type` | Interactable name, value string, type name |
| `screen_name` | Owning screen |
| `method_name` | Generated handler suffix: `<Screen>_<Name>[_<Value>]` for buttons, sliders and URL fields, `<Screen>_<Name>` for the other types (the canvas builder calls `_u_<method_name>`) |
| `nx`, `ny`, `nw`, `nh` | Rect normalized to the screen's first frame (0..1), for button flash effects |
| `x`, `y`, `w`, `h` | Rect in atlas pixels |
| `class_name`, `base_name`, `layout`, `source`, `api` | Class name, bake base name, layout asset, the raw `Interactable`, the api table |
| `dtmf_digit` | `value` with Star/Hash/Plus mapped to `*`/`#`/`+` (VR Phone legacy) |
| `slider_min`, `slider_max`, `slider_default`, `slider_whole` | The `SliderOptions` range (0 / 1 / 0 / false for other types) |

`api` is a table of names templates should use instead of hardcoding method names. Four keys are the generic contract every consumer template set relies on:

| Key | Value | Meaning |
|---|---|---|
| `api.flash_button` | `_u_FlashButton` | Visual press feedback, called with the normalized rect |
| `api.input_dispatch` | `_u_InputDispatch` | Local dispatch of a press (`type, screen, name, value`) |
| `api.sent_input` | `_u_SentInput` | Send an outbound command from a handler |
| `api.ev_receive_input` | `ReceiveInput` | Network callable that replicates a press to other players |

The remaining keys (`flag_*`, `idx_*`, `set_number`, `add_digit`, `ev_receive_digit`, ...) are VR Phone legacy vocabulary and only meaningful with the VR Phone templates.

### Minimal interactable template

```
//[DISPATCH]
                    case "{{ model.name }}":
                        {{ api.sent_input }}("x{{ model.value }}");
                        break;
//[METHODS]
public void _u_{{ model.method_name }}()
{
    {{ api.flash_button }}((float){{ model.nx }}, (float){{ model.ny }}, (float){{ model.nx + model.nw }}, (float){{ model.ny + model.nh }});
    {{ api.input_dispatch }}("Button", "{{ model.screen_name }}", "{{ model.name }}", "{{ model.value }}");
    if (Networking.IsClogged) { }
    else NetworkCalling.SendCustomNetworkEvent((IUdonEventReceiver)this, NetworkEventTarget.Others, "{{ api.ev_receive_input }}", "Button", "{{ model.screen_name }}", "{{ model.name }}", "{{ model.value }}");
}
```

---

## Controller contract

The canvas builder and the baker bind to the generated controller by **name**. A main template must provide these members for the scene wiring to work:

| Member | Type | Written by | Purpose |
|---|---|---|---|
| `_u_<Screen>_<Name>[_<Value>]()` | public method per interactable | template (`_u_{{ model.method_name }}`) | Target of the uGUI `onClick` (buttons), `onValueChanged` (sliders) or the selected field events `-> SendCustomEvent` binding |
| `<Screen>_<Name>[_<Value>]_Field` | `TMP_InputField`, `VRCUrlInputField` for URL fields | canvas builder | Input / output / URL field reference for that interactable |
| `<Screen>_<Name>[_<Value>]_Slider` | `UnityEngine.UI.Slider` | canvas builder | The slider of a `Slider` interactable; the handler reads its `value` |
| `<field>ScreenIndex` | `int` per screen | canvas builder (-1 when excluded) | Position of the screen in `_screenGroups` / `_screenNames` |
| `<field>FrameIndex` | `int` per frame | canvas builder (-1 when excluded) | Position of the frame within its screen |
| `_screenGroups` | `GameObject[]` | canvas builder | One canvas group per screen; only the active one is enabled |
| `_allFrameUVRects` | `Vector4[]` | canvas builder | UV rect of every enabled frame, all screens concatenated |
| `_screenFrameOffsets` | `int[]` | canvas builder | Start index of each screen's frames in `_allFrameUVRects` |
| `_screenNames` | `string[]` | canvas builder | Screen names, used to ignore input from an inactive screen |
| `mqttManager`, `connectionId`, `mqttTopicPrefix` | any / `int` / `string` | layout window from `OTTUICanvasBuilder` | Optional bindings, matched case-insensitively by field name; skipped when the controller has no such field. A binding set on the builder in the scene replaces the value of the controller (with a line in the Console); one that only comes from the builder's prefab fills an empty field |
| `_u_NavigateByMQTTState(string)` | private method | baker (`partials.Methods.MQTTNav`) | Maps `Frame.mqttState` values to `SetActiveByIndex(<screen>ScreenIndex, <frame>FrameIndex)` |

`<Screen>`, `<Name>` and `<Value>` are the sanitized display names; `<field>` is `Screen.fieldName` / `Frame.fieldName` or the camel-cased display name.

### Sliders

A `Slider` interactable (1.1.0) becomes a real uGUI `Slider` on the canvas, the only part of the UI besides the TMP fields that draws live:

```
<Screen>_<Name>[_<Value>]          RectTransform = the interactable rect, Image (backgroundColor, raycast target), Slider
├── Fill Area                      full length along the axis, fillThicknessPx across (0 = the whole rect)
│   └── Fill                       Image (fillColor), anchors driven by the Slider
└── Handle Slide Area              full length, handleThicknessPx across (the Slider stretches the handle over it)
    └── Handle                     Image (handleColor), handleLengthPx long, centred on the end of the fill
```

- **Look:** bake the track, tick marks and labels into the atlas; the fill and the handle are Images on top of it. Sizes in `SliderOptions` are atlas pixels, converted per slider. There is no end padding: the handle centre sits exactly on the end of the fill, so it overhangs the rect by half its length at 0 and 1. `showHandle = false` leaves a plain bar.
- **Value:** `minValue`, `maxValue`, `wholeNumbers`, `direction` (`SliderDirection`, the same members as `Slider.Direction`) and `defaultValue`, the value right after a canvas build. The controller usually pushes its own value at start.
- **Events:** every value change, dragging or clicking into the track, fires `SendCustomEvent("_u_<method_name>")` on the controller. The handler reads the value from its `<Screen>_<Name>[_<Value>]_Slider` field. To move a slider from code without firing the event again, use `SetValueWithoutNotify` (exposed to Udon).
- **Template:** `sliderScribanTemplate`, or a per-interactable template. It must declare the slider field under `//[FIELDS]`, and the main template must emit `partials.Fields.Slider` and `partials.Methods.Slider`:

```
//[FIELDS]
        [SerializeField]
        private UnityEngine.UI.Slider {{ model.method_name }}_Slider;
//[METHODS]
public void _u_{{ model.method_name }}()
{
    if ({{ model.method_name }}_Slider == null) return;
    _u_SetVolume("{{ model.value }}", {{ model.method_name }}_Slider.value);
}

private void _u_SetSlider_{{ model.value }}(float value)
{
    if ({{ model.method_name }}_Slider != null) {{ model.method_name }}_Slider.SetValueWithoutNotify(value);
}
```

### URL input fields

VRChat turns a link a player types or pastes into a `VRCUrl` only through a `VRCUrlInputField`. A `UrlInputField` interactable (1.2.0) becomes one on the canvas:

```
<Screen>_<Name>[_<Value>]          RectTransform = the interactable rect, Image (backgroundColor, raycast target), VRCUrlInputField
├── Text                           legacy uGUI Text (font, fontSizePx, textColor, alignment), inset by paddingPx
└── Placeholder                    legacy uGUI Text (placeholderText, placeholderColor, placeholderFontStyle)
```

- **Look:** bake the field's box into the atlas; the background is transparent by default and stays a raycast target. `VRCUrlInputField` is not a TMP field, so the text is legacy uGUI `Text`: `font` empty = VRChat's Inconsolata. `fontSizePx` and `paddingPx` are atlas pixels, converted per field. The caret and the selection use `caretColor` / `selectionColor`; the field is always single-line.
- **Events:** `triggers` (`UrlInputFieldTriggerFlags`, default `OnEndEdit` = Enter or the field losing focus; `OnValueChanged` on every keystroke) call `SendCustomEvent("_u_<method_name>")` on the controller. Triggers that are not selected are cleared on every build.
- **Template:** `urlInputFieldScribanTemplate`, or a per-interactable template. It declares the field under `//[FIELDS]` (the canvas builder binds `<Screen>_<Name>[_<Value>]_Field`), and the main template must emit `partials.Fields.UrlInputField` and `partials.Methods.UrlInputField` (and import `VRC.SDK3.Components` and `VRC.SDKBase`):

```
//[FIELDS]
        [SerializeField]
        private VRCUrlInputField {{ model.method_name }}_Field;
//[METHODS]
public void _u_{{ model.method_name }}()
{
    if ({{ model.method_name }}_Field == null) return;
    _u_LoadUrl({{ model.method_name }}_Field.GetUrl());   // the application's handler, e.g. a video player's PlayURL
}
```

### Output fields and clicks

An `OutputField` is a read-only `TMP_InputField`. At runtime TMP gives every one a `Text Area/Caret` child, a raycast target over the whole text that no edit-mode setting reaches, so before 1.2.0 a field laid over a button (a label or a state the controller writes) took the clicks meant for the button. The canvas builder now gives each output field a `CanvasGroup` that blocks no raycasts: clicks pass through the field and everything it spawns. `TMPOutputFieldOptions.blockRaycasts = true` restores the old behaviour for a field that should catch clicks itself.

### Transparent graphics

The builder's hit rects are `Color.clear` Images (buttons, scrollbars, input fields, and the default slider and URL field backgrounds). Since 1.2.0 every `CanvasRenderer` under the canvas root gets `cullTransparentMesh`, so those rects no longer put a quad into the canvas batch; visible graphics are unaffected.

### MQTT navigation

Every enabled frame with a non-empty `mqttState` contributes `case "<state>": SetActiveByIndex(...)` lines to the generated `_u_NavigateByMQTTState` switch. The main template decides when to call it (VR Phone calls it from its state message handler); the builder only generates the mapping.

### Canonical controller (optional)

`canonicalScriptGuid` and `canonicalProgramAssetGuid` on the layout pin the GUIDs of the generated `.cs` MonoScript and its UdonSharp program asset. When set, the baker writes the generated files with exactly those GUIDs (if they are unclaimed in the project) so a shipped prefab that references the controller keeps resolving after a fresh checkout and bake. Leave both empty for layouts that do not ship a prefab.

---

## Canvas builder component

`OTTUICanvasBuilder` fields, all consumed by the layout window and the build pipeline:

| Field | Description |
|---|---|
| `mqttManager`, `connectionId`, `mqttTopicPrefix` | Optional controller bindings; copied into fields of the same name on the controller when present. `connectionId` -1 and an empty prefix mean unset: the controller keeps its own value. |
| `atlasLayout` | The layout asset. Typed `ScriptableObject` on purpose: the layout assembly is editor-only and the scene component must compile on all platforms. |
| `renderQuadRenderer` | Renderer of the screen quad; placement reference for the canvas and target of `renderQuadMaterial`. |
| `targetScreenController` | The generated controller (an `UdonBehaviour` in VRChat, kept as `Component` to avoid SDK references). |
| `canvasRoot` | Root for the generated world-space canvas. Empty = the builder looks for a child named `UICanvasRoot` (or the legacy `VRPhoneCanvasRoot`) under the render quad and creates `UICanvasRoot` if neither exists. |
| `canvasForwardOffsetMeters` | Offset in front of the quad to avoid z-fighting (default -0.0015). |
| `uiUnitsPerMeter` | Canvas scale (default 1000). |
| `scaleWithObject` | Off (default): `uiUnitsPerMeter` applies at every scale, so on a scaled object the texts keep their size in metres. On: the UI grows and shrinks with the object that carries the builder. Use it for props whose layout is made at scale 1, and not on an object whose scale is the size of its quad. |
| `deleteOrphans` | Remove children under each screen group that are no longer in the layout. |

The component is destroyed by `OTTUICanvasBuilderStripper` in every build, so nothing it references leaks into the uploaded world.

---

## MCP reflection contract

The OTT Labs MCP package drives the builder through reflection and binds these members by full type name, member name and parameter types. They are frozen; renaming any of them is a breaking change.

| Type | Members |
|---|---|
| `OTTLabs.UIBuilder.Editor.OTTUIAtlasBaker` | `BakeTexture(OTTUIAtlasLayout, string outputFolderAssetPath, string baseName, out Texture2D)`, `BakeScript(OTTUIAtlasLayout, string, string)`, `BakeAtlas(OTTUIAtlasLayout, string, string, out Texture2D)`, `IsPackagesPath(string)`, `CheckoutAtlas(OTTUIAtlasLayout)`, `CheckoutAtlas(OTTUIAtlasLayout, string destDir)`, `FindExistingCheckout(OTTUIAtlasLayout)`, `EnsureEditableLayout(OTTUIAtlasLayout)`, `const AutoCheckoutFolder` |
| `OTTLabs.UIBuilder.Editor.OTTUICanvasBuildPipeline` | `Build(OTTUICanvasBuilder, bool logVerbose)` and the 8-parameter `Build(OTTUIAtlasLayout, Renderer, Transform, Component, float, float, bool, bool)` |
| `OTTLabs.UIBuilder.Editor.OTTUIAtlasLayoutWindow` | `static Open()`, `SelectSceneRef(OTTUICanvasBuilder)`, private field `layout` |
| `OTTLabs.UIBuilder.OTTUIAtlasLayout` | Every public field name, nested type name (`Screen`, `Frame`, `Layer`, `Interactable`, the `*Options` classes), enum and enum member; `Interactable.EnsureOptionsType()` |
| `OTTLabs.UIBuilder.OTTUICanvasBuilder` | Field names `mqttManager`, `connectionId`, `mqttTopicPrefix`, `atlasLayout`, `renderQuadRenderer`, `targetScreenController`, `canvasRoot`, `canvasForwardOffsetMeters`, `uiUnitsPerMeter`, `scaleWithObject`, `deleteOrphans` |

Layout assets are found with `AssetDatabase.FindAssets("t:OTTUIAtlasLayout")`; the same query works from any editor script.

### Fixed asset GUIDs

These `.meta` GUIDs were carried over from VR Phone World Edition and must never change; scenes, prefabs and layout assets reference them.

| GUID | Asset |
|---|---|
| `3035995a3de1c3b4b9135b5ff2a26fcc` | `Layout/OTTUIAtlasLayout.cs` |
| `306ed8a04753b5447a062cfd85382aab` | `SceneComponents/OTTUICanvasBuilder.cs` |
| `3dd42f8132c82ba4399346568d2b797b` | `Templates/Screens/Screen.sbn` |

---

## Migration from VR Phone World Edition 2.x

Layout assets created with VR Phone World Edition <= 2.0.1 store their interactable options as `SerializeReference` records of the old `VRPhoneUI` types (`{class: VRPhoneUIAtlasLayout/ButtonOptions, ns: VRPhoneUI, asm: VRPhoneUI.Runtime}`). The option classes carry `[MovedFrom]` attributes, so Unity resolves those records to the new `OTTLabs.UIBuilder` types on load. Open such a layout once and save it (any edit in the layout window, or *Save Project*) to rewrite the records; from then on the asset no longer depends on the attribute.

Do not install OTT UI Builder next to VR Phone World Edition 2.x: both contain the same script GUIDs and Unity would reassign one side, breaking scene and asset references. Update VR Phone to 3.x instead; it pulls this package in as a dependency.

Editor scripts that used `using VRPhoneUI;` / `VRPhoneUIAtlasLayout` / `VRPhoneUICanvasBuilder` switch to `using OTTLabs.UIBuilder;` / `OTTUIAtlasLayout` / `OTTUICanvasBuilder`. The assembly names are `OTTLabs.UIBuilder.Layout` (editor-only), `OTTLabs.UIBuilder.Editor` and `OTTLabs.UIBuilder.SceneComponents`.

---

## File reference

```
OTT UI Builder/
├── package.json
├── LICENSE.md
├── Layout/
│   ├── OTTLabs.UIBuilder.Layout.asmdef      <- Editor-only
│   └── OTTUIAtlasLayout.cs                  <- Layout ScriptableObject
├── SceneComponents/
│   ├── OTTLabs.UIBuilder.SceneComponents.asmdef
│   └── OTTUICanvasBuilder.cs                <- Scene glue, stripped at build
├── Editor/
│   ├── OTTLabs.UIBuilder.Editor.asmdef
│   ├── OTTUIAtlasBaker.cs                   <- Atlas bake + script generation + checkout
│   ├── OTTUICanvasBuildPipeline.cs          <- World-space canvas construction
│   ├── OTTUIAtlasLayoutWindow.cs            <- Layout editor window
│   ├── OTTUICanvasBuilderEditor.cs          <- Custom inspectors
│   ├── OTTUICanvasBuilderStripper.cs        <- Build-time stripping
│   └── GradientEditorPopup.cs
└── Templates/
    └── Screens/
        └── Screen.sbn                       <- Default screen template
```

---

## History

- **1.3.0** - **Build** and **Bake All** finish in one go: when the generated script is new or has changed, attaching it and
  building the canvas wait for the compile and then run by themselves. Before a first compile the build ended with "Could not
  resolve controller script type". Bindings set on the Canvas Builder in the scene (UdonMQTT Manager, connection ID, topic
  prefix) replace the controller's values, with a line in the Console; a binding that only comes from the builder's prefab
  still fills empty fields only. New option `scaleWithObject`: the UI scales with the builder's object (off by default).
- **1.2.1** - Comments describe the code only. No change in behaviour.
- **1.2.0** - `UrlInputField` interactable type: a VRChat `VRCUrlInputField` with legacy uGUI text and placeholder
  (`UrlInputFieldOptions`: trigger flags, character limit, placeholder, font, text and placeholder colours, font size and
  padding in atlas pixels, background, caret and selection colours). The selected triggers call `_u_<method>` through
  `SendCustomEvent`, and the canvas builder binds the `<Screen>_<Name>[_<Value>]_Field` controller field. New layout
  field `urlInputFieldScribanTemplate`, partial key `UrlInputField`; URL field method names carry the value like buttons.
  Output fields let clicks through to what lies under them (a `CanvasGroup` that blocks no raycasts; TMP's runtime caret
  swallowed them), opt out per field with `TMPOutputFieldOptions.blockRaycasts`. Every `CanvasRenderer` under the canvas
  root culls transparent meshes, so the clear hit rects no longer draw. The layout window edits the new options. Existing
  layouts and templates keep working; rebuild a canvas to pick up the click and culling fixes.
- **1.1.0** - `Slider` interactable type: a live uGUI Slider with a fill and a handle over a baked track (`SliderOptions`:
  range, whole numbers, direction, default value, colours, fill band and handle size in atlas pixels). Every value change
  calls `_u_<method>` through `SendCustomEvent`, and the canvas builder binds the `<Screen>_<Name>[_<Value>]_Slider`
  controller field. New layout field `sliderScribanTemplate`, partial key `Slider`, template variables
  `slider_min` / `slider_max` / `slider_default` / `slider_whole`; slider method names carry the value like buttons. The
  layout window edits the slider options. All additions; existing layouts and templates are unchanged.
- **1.0.1** - Atlas baker: the text render helpers (`OTTUI_TMPText_Cam` / `_Canvas` / `OTTUI_TMPText`, HideAndDontSave) were created
  outside the cleanup `try`, so a TextMeshPro exception during setup leaked them: invisible in the hierarchy (they belong to no
  scene) but rendered as giant text in the Scene view. Setup now happens inside the try, cleanup is null-safe, and every text
  render first sweeps helpers left behind by an earlier failure. Canvas pipeline: a text style without a material preset now gets
  the font asset's own material (TMP threw in its fallback-glyph lookup otherwise), and a TMP mesh update failure on one field
  is reported by name instead of aborting the build half-way.
This package was extracted from **VR Phone World Edition** (`de.ott-labs.vr-phone-world-edition`, up to 2.0.1), where it lived as the `VRPhoneUI` namespace. The git history of the moved files was carried over. VR Phone World Edition 3.0.0 and later depend on this package instead of bundling it.

---

## License

MIT License - see [LICENSE.md](LICENSE.md).
