# Troubleshooting

Start with the first red line in the Console: later errors often follow from it. **Verbose Log** in **Builder & Settings** makes the build report every single step.

- [Known faults in 1.3.0](#known-faults-in-130)
- [The build does not start or stops](#the-build-does-not-start-or-stops)
- [The script does not compile](#the-script-does-not-compile)
- [The panel is there but looks wrong](#the-panel-is-there-but-looks-wrong)
- [Nothing happens on a click](#nothing-happens-on-a-click)

## Known faults in 1.3.0

### The first build of a new layout stops

> Unable to find valid U# program asset associated with script 'ScreenController ...'

UdonSharp needs a program asset next to every script. The builder only creates it if the layout has a GUID for it.

**Before the first build:** select the layout asset and enter 32 characters from 0-9 and a-f in **Canonical Program Asset Guid**. You can take the one of the starter panel and change a few characters.

**After the error:**

1. Delete the object `ScreenController` in the scene and the generated script in the Project window.
2. Enter the GUID as above.
3. Run all three build steps again.

A layout that was copied from the starter panel already has a GUID.

### Scroll Vertical and Scroll Horizontal cannot be built

> Can't add 'Button' to ... because a 'Scrollbar' is already added to the game object!

The canvas build stops at the first interactable of these types, and everything after it is missing. Use a [slider](Interactables.md#slider), which can also be vertical.

### A rotated Color Fill is baked without the rotation

The preview turns the layer, the texture does not have it turned. Use a texture or sprite for slanted areas.

## The build does not start or stops

| What you see | Reason and remedy |
|---|---|
| **Build** is grey, *Scene references are incomplete* | **Render Quad Renderer** or **Canvas Root** is empty. Create an empty child of the quad, name it `UICanvasRoot` and drag it into **Canvas Root**. |
| **Build** is grey, *Output Folder must be set* | Choose a folder in `Assets` under **Output Folder**. |
| **Build** is grey and the layout is in a package | Press **Checkout Atlas to Assets/** first, see [Layouts inside a package](Layout%20Editor.md#layouts-inside-a-package). |
| *Controller script not found -- bake atlas first* | **Main Script Output Folder** or **Main Script File Name** is empty, or the script was not written. Look for an earlier message about the templates. |
| *mainScribanTemplate is not assigned* | Assign the templates in the Inspector of the layout asset. The window has no fields for them. |
| *The build continues by itself when Unity has compiled the new script*, and nothing follows | The script has an error. See the next section. |
| *Atlas Full* | There is no free place for the copied frame. Enlarge the atlas or shrink frames. |
| *Generated controller already exists at ...; baking there instead* | Another script has the same name. The builder writes over that one. Give the layout its own **Main Script File Name**. |
| *Target Screen Controller is not an UdonBehaviour* | Wait until UdonSharp has compiled, then press **Re-normalize**. |

## The script does not compile

The error is in the generated script, but its cause is in the layout or in a template. Correct it there: a change in the script is lost.

| Message | Reason and remedy |
|---|---|
| `already contains a definition for '...FrameIndex'` | Two frames have the same name. Frame names have to be unique in the whole layout, and **Add Screen** always begins with *Frame1*. |
| `already contains a definition for '_u_...'` | Two interactables on a screen have the same name and value. |
| `The name '...ScreenIndex' does not exist`, or `'...FrameIndex'` | A template uses a screen or frame that was renamed, removed or switched off. Set its **Field Name** to the old name, or change the template. |
| `The name '..._Field' does not exist`, or `'..._Slider'` | The interactable was renamed, or no template is assigned for its type. |
| `The name '_u_OnInput' does not exist`, or `'_u_OnUrl'` | The layout has an input or URL field, but your application template has no method for it. See [Interactables](Interactables.md). |

*Template Validation* in the window does not read the application, connection and screen templates. A warning that a method from one of them is missing can be ignored.

## The panel is there but looks wrong

| What you see | Reason and remedy |
|---|---|
| Before Play, the quad shows all frames at once | Normal. The script picks the frame at the start. |
| It still does in play mode | The script does not run or has no canvas data. Look for errors, then run all three build steps. |
| A text is missing from the picture | The text layer has no font, or the TextMesh Pro resources are not imported: **Window > TextMeshPro > Import TMP Essential Resources**. |
| Parts of another screen show through | Two frames overlap in the texture. The **Atlas Mini Map** shows it. Change the **Atlas Rect** of one. |
| The picture is old | **Bake Texture** was not ticked. It is off by default. |
| The picture is stretched | Quad and frame have different proportions. |
| Live texts are too large or too small | Set **UI Units Per Meter** to the width of the frame in pixels divided by the width of the quad in meters. |
| The panel is black or white | The material has no texture. Drag the baked texture into its main texture slot. |
| The panel is invisible | You are looking at the back of the quad. |

## Nothing happens on a click

1. **Is a program assigned?** Select `ScreenController`. **Program Source** has to show the script's program asset. If it is empty, follow the steps under [The first build of a new layout stops](#the-first-build-of-a-new-layout-stops).
2. **Is there a case for it?** A press arrives in `_u_OnButton` with the name from the layout, in the same upper and lower case.
3. **Are the names up to date?** After renaming an interactable, build the script and the canvas.
4. **Does it only fail in VRChat?** Check the layer of `UICanvasRoot`. VRChat does not let visitors use a canvas on the layer *UI* while the menu is closed. Use *Default*.
5. **Is something in front?** A collider between the visitor and the panel catches the pointer.
