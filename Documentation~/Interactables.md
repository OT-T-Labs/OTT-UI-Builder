# Interactables

An interactable is an area on a screen that a visitor can use, or a text that the script writes.

![One interactable of each type: button, input field, URL input field, slider and output field](images/panel-gallery.png)

| Type | For | Drawn by | The script gets |
|---|---|---|---|
| [Button](#button) | a press | the baked picture | a call |
| [Slider](#slider) | a value | baked track, live bar and handle | a call for every change, and the slider |
| [Scroll Vertical, Scroll Horizontal](#scroll-vertical-and-scroll-horizontal) | a position in a list | baked track, live handle | a call for every change, and the scrollbar |
| [Input Field](#input-field) | typed text | baked box, live text | a call at the end of the input, and the field |
| [URL Input Field](#url-input-field) | a typed or pasted link | baked box, live text | a call at the end of the input, and the field |
| [Output Field](#output-field) | text that changes | live text | the field, to write into |

The code on this page belongs to the templates of the [starter panel](../Samples~/Starter%20Panel). They hand every input to a method in your application template: `_u_OnButton`, `_u_OnSlider`, `_u_OnScroll`, `_u_OnInput` or `_u_OnUrl`. You only write the methods whose types you use.

## Button

The picture of the button is a layer in the frame. The interactable is the invisible area over it.

```csharp
private void _u_OnButton(string name, string value)
{
    switch (name)
    {
        case "Info":
            SetActiveByIndex(infoScreenIndex, infoFrameIndex);
            break;
        case "Key":                          // ten buttons named Key, with the values 0 to 9
            _number += value;
            break;
    }
}
```

`SetActiveByIndex(screen, frame)` shows another screen or another frame. The numbers come from fields that are named after the screen and the frame, see [Names](Templates.md#names).

## Slider

Bake the track, tick marks and labels into the frame. The bar and the handle are drawn live on top.

```csharp
private void _u_OnSlider(string name, float value)
{
    _brightness = value;
    lamp.intensity = _brightness * 2f;
}
```

To move the slider from the script, use its field, `<Screen>_<Name>_Slider`. `SetValueWithoutNotify` does not cause another call:

```csharp
Main_Brightness_Slider.SetValueWithoutNotify(_brightness);
```

| Setting | Meaning |
|---|---|
| **Min Value**, **Max Value**, **Whole Numbers** | The range. |
| **Default Value** | The value after a build. The script usually sets its own at the start. |
| **Direction** | Left to right, right to left, bottom to top or top to bottom. |
| **Background Color** | Color of the whole rect. Transparent by default. |
| **Fill Color**, **Fill Thickness** | The bar. A thickness of 0 fills the height of the rect. |
| **Show Handle**, **Handle Color**, **Handle Length**, **Handle Thickness** | The handle. Its center is exactly at the end of the bar, so at both ends it sticks out by half its length. |

All sizes are pixels of the frame. Make the rect higher than the track, so that it is easy to hit: the track of the lamp panel is 24 pixels high, its slider 72.

A slider calls the script very often while it is dragged. If you share its value with other players, use manual sync as the lamp panel does: VRChat then sends the latest value as often as it can.

## Scroll Vertical and Scroll Horizontal

A scrollbar for a list or a long text. Its handle covers a part of the track, for example as much as is visible of the list at once. Bake the track into the frame.

```csharp
private void _u_OnScroll(string name, float value)
{
    _firstRow = Mathf.RoundToInt((1f - value) * (_rowCount - _visibleRows));
    _u_ShowRows();
}
```

The value runs from 0 to 1. **0 is at the bottom** or on the left, so a list that begins at the top starts with 1. The field for the script is `<Screen>_<Name>_Scrollbar`, and `SetValueWithoutNotify` moves the handle without a call. The builder does not scroll anything by itself: the script writes the visible rows into output fields.

| Setting | Meaning |
|---|---|
| **Default Value** | The value after a build. |
| **Steps** | Number of positions where the handle can stop. 0: anywhere. |
| **Background Color** | Color of the whole rect. Transparent by default. |
| **Handle Color**, **Handle Size** | The handle, and which part of the track it covers: 0.2 is a fifth. The script can change it with `size`. |

## Input Field

A TextMesh Pro field. Bake its box into the frame.

```csharp
private void _u_OnInput(string name, string text)
{
    _playerName = text;
}
```

| Setting | Meaning |
|---|---|
| **Triggers** | When the script is called: at the end of the input (default), on every change, when the field is selected or left. |
| **Interactable**, **Read Only** | Whether the field can be used, and whether its text can be changed. |
| **Character Limit**, **Line Limit**, **Content Type**, **Line Type** | As in TextMesh Pro. The line type only counts with the content type *Standard*, *Autocorrected* or *Custom*. |
| **Initial Text**, **Placeholder Text** | The text at the start, and the hint in an empty field. |
| **Text Style**, **Placeholder Style** | Font, size, color, alignment and the other text settings. |

**Assign a font** in both styles. The size is in units of the canvas, which are pixels of the frame if you set [UI Units Per Meter](Layout%20Editor.md#the-tab-builder--settings) to match.

## URL Input Field

In VRChat, a world gets a link from a player only through a field of the type `VRCUrlInputField`. This type builds one. Use it for video players and image loaders.

```csharp
private void _u_OnUrl(string name, VRCUrl url)
{
    _player.PlayURL(url);
}
```

| Setting | Meaning |
|---|---|
| **Triggers** | At the end of the input (default): Enter, or the field loses the focus. Or on every change. |
| **Character Limit**, **Placeholder Text** | The greatest length (0: no limit), and the hint in an empty field. |
| **Font**, **Font Size**, **Padding**, colors, **Alignment** | The field uses Unity's older text component, so it takes a font file and no TextMesh Pro font. Empty: Inconsolata from the VRChat SDK. Sizes are pixels of the frame. |

The field always has one line.

## Output Field

Text that the script writes at runtime: a percentage, a name, a status.

```csharp
Main_Percent_Field.text = Mathf.RoundToInt(_brightness * 100f) + " %";
```

| Setting | Meaning |
|---|---|
| **Initial Text** | Also shown in the preview of the layout editor. |
| **Text Style** | As for the input field. **Assign a font.** |
| **Block Raycasts** | Off (default): a click goes through the text to what is under it, for example a button whose label the script writes. |
| **Triggers** | Calls when the field is selected or left. None by default. |

Text that never changes belongs in a text layer. It is baked into the texture.

## Naming

- The name is part of a method name, so use letters, digits and underscores only.
- A name may appear once on a screen. Buttons may share a name if their values differ.
- **Value** is only shown for buttons. For a slider, a scrollbar or a URL field you can set it in the Inspector of the layout. If you turn a button into an input or output field, clear the value first: the canvas would look for a field with the value in its name, and the script would not have one.
