# Templates and the generated script

The script of a panel is written by the builder, from templates in the [Scriban](https://github.com/scriban/scriban) language. A template is a C# file with gaps in it, `{{ like this }}`, which the builder fills with the names and numbers from the layout. ScribanGen makes files with the ending `.sbn` usable in Unity.

For a normal panel you keep the templates of the [starter panel](../Samples~/Starter%20Panel) and write only the **application template**. Read on if you want to change the others or write your own.

- [From the layout to the script](#from-the-layout-to-the-script)
- [The five kinds of templates](#the-five-kinds-of-templates)
- [Sections](#sections)
- [Names](#names)
- [What the script has to provide](#what-the-script-has-to-provide)
- [Writing a template for an interactable](#writing-a-template-for-an-interactable)
- [Variables](#variables)
- [Frames that follow a state](#frames-that-follow-a-state)
- [Fixed GUIDs for the generated files](#fixed-guids-for-the-generated-files)

## From the layout to the script

1. The builder fills in one template for every screen and every interactable, and the application and connection templates once each.
2. It takes the results apart at their [section marks](#sections) and collects the pieces: all fields, all methods and so on.
3. It fills in the main template, which places the collected pieces in one class, and writes the file.
4. After Unity has compiled the script, the canvas build fills the fields of the script: the live text fields, sliders and scrollbars, the numbers of the screens and frames, and where each frame lies in the texture.

To see the result, open the generated script, `LampPanel.cs` in the example. Changes there are lost with the next build.

## The five kinds of templates

| Template | Assigned in the layout asset | Filled in | Contains |
|---|---|---|---|
| **Main** | Main Scriban Template | once, at the end | the whole class, with places for the pieces of the others |
| **Screen** | Screen Scriban Template, or on a single screen | for every screen | the fields with the numbers of the screen and its frames. The package has a finished one: `Templates/Screens/Screen.sbn`. |
| **Application** | Application Scriban Template | once | what the panel does |
| **Connection** | Connection Scriban Template | once | the connection to something outside, for example MQTT. Optional. |
| **Interactable** | one for each type, or on a single interactable | for every interactable | the method that the canvas calls, and the field for a slider, a scrollbar or a text |

A template on a single screen or interactable is used instead of the one for its type.

## Sections

Lines of the form `//[NAME]` divide a template into sections. What comes before the first mark is dropped, which is the place for a comment about the template. A template without any mark counts as `//[METHODS]` as a whole.

| Mark | For | Collected in | Indented by |
|---|---|---|---|
| `//[FIELDS]` | fields | `partials.Fields` | |
| `//[METHODS]` | methods | `partials.Methods` | 8 spaces |
| `//[IMPORTS]` | `using` lines | `partials.Imports` | |
| `//[DISPATCH]` | `case` lines for a common input method | `partials.Dispatch` | |
| `//[UPDATE]` | code for a repeating loop | `partials.Update` | 16 spaces |
| `//[EDITOR_REFRESH]` | code for a refresh in the editor | `partials.EditorRefresh` | 12 spaces |

Only the main template decides what happens with a piece. A section that it does not mention is missing from the script. The starter panel uses fields, methods and the imports of the application template.

`//[SINGLETON]` on a line of its own marks a template that may be used only once in a layout, for example because it declares a synced variable. The builder reports an error if a second interactable uses it, and leaves that one out.

In the main template, each piece is found under its section and its origin:

```
{{ partials.Fields.Application }}
{{ partials.Methods.Button }}
```

| Origin | What it holds |
|---|---|
| `Screen` | all screens, one after the other |
| `Application`, `Connection` | the template of this kind |
| `Button`, `InputField`, `OutputField`, `Slider`, `UrlInputField`, `ScrollVertical`, `ScrollHorizontal` | all interactables of this type, one after the other |
| `MQTTNav` | the method for [frames that follow a state](#frames-that-follow-a-state), only in `partials.Methods` |

A piece that does not exist is `null` and leaves nothing behind. Use `{{ if partials.Methods.Application }} ... {{ end }}` for code that needs it.

## Names

The canvas and the script find each other by name.

| In the layout | In the script | Example |
|---|---|---|
| Screen | `<screen>ScreenIndex` | *Main* is `mainScreenIndex` |
| Frame | `<frame>FrameIndex` | *Lamp On* is `lampOnFrameIndex` |
| Button, slider, scrollbar, URL field | method `_u_<Screen>_<Name>`, with a value `_u_<Screen>_<Name>_<Value>` | *Key* with the value 7 on *Main* is `_u_Main_Key_7` |
| Input or output field | method `_u_<Screen>_<Name>` | |
| Text field, URL field | field `<Screen>_<Name>_Field` | `Main_Percent_Field` |
| Slider | field `<Screen>_<Name>_Slider` | `Main_Brightness_Slider` |
| Scrollbar | field `<Screen>_<Name>_Scrollbar` | `Main_List_Scrollbar` |

- For the index fields, spaces, hyphens and underscores are removed, the first letter becomes small and the first letter of every further word becomes a capital. **Field Name** in the layout's Inspector replaces the result. With it you can rename a screen or frame without touching the templates.
- In methods and the other fields, every character that is not a letter, digit or underscore becomes an underscore.
- Two frames with the same name give two fields with the same name, even on different screens, and the script does not compile.
- An index field is -1 until the canvas is built, and after its screen or frame was switched off. The starter panel ignores a call with -1.

## What the script has to provide

A main template of your own needs these members. The canvas build fills the fields by name and skips those that do not exist.

| Member | Type | Meaning |
|---|---|---|
| `_u_<Screen>_<Name>[_<Value>]()` | public method | Called by the canvas through `SendCustomEvent`. |
| `<Screen>_<Name>[_<Value>]_Field` | `TMP_InputField` or `VRCUrlInputField` | The text field. |
| `<Screen>_<Name>[_<Value>]_Slider` | `UnityEngine.UI.Slider` | The slider. |
| `<Screen>_<Name>[_<Value>]_Scrollbar` | `UnityEngine.UI.Scrollbar` | The scrollbar. |
| `<screen>ScreenIndex`, `<frame>FrameIndex` | `int` | Number of the screen in the panel and of the frame in its screen. |
| `_screenGroups` | `GameObject[]` | The canvas objects of each screen. Only those of the open screen may be active. |
| `_allFrameUVRects` | `Vector4[]` | Place of every frame in the texture: x, y, width, height, from 0 to 1. All screens one after the other. |
| `_screenFrameOffsets` | `int[]` | Where the frames of a screen begin in `_allFrameUVRects`. |
| `_screenNames` | `string[]` | Names of the screens. |
| the first field of type `Renderer` | | The quad. |
| the first field of type `Canvas` | | The canvas. |
| `mqttManager`, `connectionId`, `mqttTopicPrefix` | component, `int`, `string` | The values from the Canvas Builder. The case of the letters does not matter. |

To show a frame, the script sets the texture's tiling and offset through a `MaterialPropertyBlock`:

```csharp
Vector4 uv = _allFrameUVRects[_screenFrameOffsets[screen] + frame];
_block.SetVector("_MainTex_ST", new Vector4(uv.z, uv.w, uv.x, uv.y));
screenRenderer.SetPropertyBlock(_block);
```

Any shader that uses the tiling and offset of its main texture can draw the screen, even Unity's *Unlit/Texture*.

**About the MQTT values:** one that you set on the Canvas Builder in the scene replaces the value in the script, with a line in the Console. One that only comes from a prefab fills an empty field and nothing else. A connection ID of -1 and an empty prefix count as not set.

## Writing a template for an interactable

This is the button of the starter panel:

```
// Button: brightens for a moment and tells the application which button it was.
//[METHODS]
public void _u_{{ model.method_name }}()
{
    {{ api.flash_button }}({{ model.nx }}f, {{ model.ny }}f, {{ model.nx + model.nw }}f, {{ model.ny + model.nh }}f);
    _u_OnButton("{{ model.name }}", "{{ model.value }}");
}
```

The method is public because the canvas calls it. Its name begins with an underscore, so other players cannot call it over the network.

A slider also needs a field for the canvas build to fill:

```
//[FIELDS]
        [SerializeField] private UnityEngine.UI.Slider {{ model.method_name }}_Slider;
//[METHODS]
public void _u_{{ model.method_name }}()
{
    _u_OnSlider("{{ model.name }}", {{ model.method_name }}_Slider.value);
}
```

Create a template with **Assets > Create > OTT Labs > ScribanGen > Scriban Template (.sbn)**, replace its content and assign it in the layout asset, or to a single interactable in the window.

## Variables

**In the main template**

| Variable | Layout field | Default |
|---|---|---|
| `class_name` | Main Script File Name | |
| `namespace` | Script Namespace | `OTTUI` |
| `sync_mode` | Sync Mode | `Manual` |
| `execution_order` | Execution Order. 0 and less count as the default. | `9999` |
| `partials` | the collected pieces | |
| `layout`, `base_name`, `api` | the layout asset, the name of the texture, the names below | |

**In the application and connection templates**: `class_name`, `namespace`, `base_name`, `layout`, `api`.

**In a screen template**: `model` is the screen, with `model.name`.

| Variable | Meaning |
|---|---|
| `screen_index`, `screen_field_name` | number of the screen, and its name for fields |
| `frames_meta` | list of the frames that are switched on, each with `name`, `field_name` and `index` |
| `class_name`, `namespace`, `base_name`, `layout` | as above |

**In the template of an interactable**, all under `model` (also as `item` and `it`):

| Variable | Meaning |
|---|---|
| `name`, `value`, `type`, `screen_name` | from the layout |
| `method_name` | the name for the method and the field, without `_u_` and without `_Field`, `_Slider` or `_Scrollbar` |
| `x`, `y`, `w`, `h` | the rect in pixels |
| `nx`, `ny`, `nw`, `nh` | the rect as parts of the frame, from 0 to 1 |
| `slider_min`, `slider_max`, `slider_default`, `slider_whole` | the range of a slider. 0, 1, 0 and false for other types. |
| `source`, `layout`, `class_name`, `base_name` | the interactable and the layout as objects, the class name, the name of the texture |
| `dtmf_digit` | the value, with *Star*, *Hash* and *Plus* turned into `*`, `#` and `+` |

**`api`** has fixed names for methods that templates of different authors share:

| Variable | Name | Meaning |
|---|---|---|
| `api.flash_button` | `_u_FlashButton` | shows that a button was pressed, called with the corners of its rect from 0 to 1 |
| `api.input_dispatch` | `_u_InputDispatch` | handles an input: type, screen, name, value |
| `api.sent_input` | `_u_SentInput` | sends a command to the outside |
| `api.ev_receive_input` | `ReceiveInput` | network event that repeats an input for the other players |

The further entries of `api` are names of the VR Phone templates and only make sense there.

## Frames that follow a state

If the state of a panel comes from outside, as a text like `idle` or `ringing`, the layout can say which frame belongs to it. Enter the states in **Mqtt State** of the frame, in the Inspector of the layout, separated by commas. The builder writes a method that shows the matching frame:

```csharp
private void _u_NavigateByMQTTState(string state)
```

Place it in the main template with `{{ partials.Methods.MQTTNav }}` and call it when a state arrives. It needs a method `SetActiveByIndex(int screen, int frame)`. It does not depend on MQTT.

## Fixed GUIDs for the generated files

A prefab refers to its script by the GUID in the script's `.meta` file. If you ship a prefab with a layout but not the generated script, enter the GUIDs that the prefab expects in **Canonical Script Guid** and **Canonical Program Asset Guid**. The first build on another computer then creates the files with exactly these GUIDs, and the prefab finds them.

If a GUID is already in use in the project, the file gets a new one, and a warning says so.

Without a prefab to match, leave both fields empty.
