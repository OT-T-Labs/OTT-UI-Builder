# Layout editor

**OTT Labs > UI Builder > Layout Editor** opens the window. Everything you set in it is stored in the layout asset at its top. The tab **Editor** is for the design, **Builder & Settings** for the connection to the scene and the build. A few settings, the templates above all, are only in the [Inspector of the layout asset](#the-layout-asset).

- [The tab Editor](#the-tab-editor)
- [Screens and frames](#screens-and-frames)
- [Layers](#layers)
- [Interactables](#interactables)
- [The tab Builder & Settings](#the-tab-builder--settings)
- [The layout asset](#the-layout-asset)
- [Layouts inside a package](#layouts-inside-a-package)

## The tab Editor

![The tab Editor with six numbered areas](images/panel-editor.png)

1. **Screens and frames**: which picture you are working on
2. **Layers** of this frame, in the order in which they are painted
3. **Preview** of the frame, with the interactables outlined in blue and the selected item in yellow
4. **Atlas Mini Map**: where the frames lie in the texture. A click on a frame opens it.
5. **Interactables** of the screen
6. **Bake All** and **Bake Texture**: the same as **Build** with all steps, or with the texture only

| In the preview | What it does |
|---|---|
| Mouse wheel | scroll |
| Ctrl + mouse wheel | zoom |
| Middle mouse button, or Alt + left | move the view |
| Left button on the selected item | move the item, unless it is locked |

A click in the preview never selects anything. Use **Select Layer** and **Select Interactable** in the lists.

All positions and sizes are pixels. X and Y count from the **lower left corner** of the frame. **Snap To Grid** rounds the position while you drag; numbers that you type are kept as they are.

## Screens and frames

**A screen** is a page of the panel. It has a name, its interactables and one or more frames.

**A frame** is one picture of the screen. Use several frames when the picture changes but the buttons stay, as with a lamp that is on or off.

| Button | What it does |
|---|---|
| **Add Screen** | Adds a screen with one empty frame of 512 x 512 pixels in the lower left corner of the texture. **That place is often taken**: set a free **Atlas Rect** for the frame. |
| **Clone Screen** | Copies the screen with everything in it. The copied frames get free places. |
| **Add Frame (Clone)** | Copies the current frame to a free place in the texture. |

| Setting | Meaning |
|---|---|
| **Name**, **Frame Name** | Become part of the names in the script, see [Names](Templates.md#names). **Frame names have to be unique in the whole layout**, because every frame gets a field of its own in the script. |
| **Enabled** | Off: the screen or frame is left out of the texture, the script and the canvas. Its place in the texture stays reserved. |
| **Atlas Rect (px)** | Where the frame lies in the texture, and its size. |

Give all frames of a screen the same size. The hit areas are placed by the size of the first one.

After you switch a screen or frame on or off, run all three build steps. Its number changes for the script and the canvas alike. If your template uses the name of a screen or frame that is off, the script does not compile.

A good frame size has the proportions of the quad and enough pixels for its size in the world. The lamp panel has 1024 pixels on 0.8 m.

## Layers

Layers are painted from the top of the list to the bottom, so a later layer covers an earlier one. The arrows change the order.

| Button | What it does |
|---|---|
| **Add Layer** | Adds a layer of 128 x 128 pixels at the end of the list. |
| **Clone Layer** | Copies the selected layer. |
| **Clone to Frame...** | Copies the selected layer to a frame that you choose. |
| **Add Layers via Selection** | Adds one layer for each texture or sprite that is selected in the Project window, in its original size. |

| Source type | Shows | Its settings |
|---|---|---|
| **Texture** | an image file | Tint, Clip To Rect, Repeat |
| **Sprite** | one sprite, also from a sheet | Tint, Clip To Rect, Repeat |
| **Text** | a text in a TextMesh Pro font | String, TMP Font, Font Style, Auto Size or Font Size, Color, Alignment, Word Wrap, Padding, Repeat |
| **Color Fill** | an area in one color or with a gradient | Fill Mode, Color, or Direction and Gradient |

| Setting | Meaning |
|---|---|
| **Rect in Screen (px)** | Position and size inside the frame. The source is stretched to it. |
| **Gradient Tint** | Colors the layer with a gradient instead of a single color. |
| **Preserve Alpha** | Paints only where the frame already has something, and leaves the transparency alone. |
| **Clip To Rect** | Cuts off everything outside a second rect. |
| **Rotation (deg)** | Turns the layer clockwise around its center. Its corners may stick out of the rect. With **Repeat**, each copy is turned in its own cell and cut off at the edges of the cell. |
| **Repeat**, **Spacing (px)** | Divides the rect into columns and rows and paints the source into each. |

- **A gradient can draw shapes.** The lamp of the starter panel is a Color Fill with a radial gradient whose transparency jumps to zero near the edge.
- **A text needs a font.** A new text layer has none and stays empty until you assign one.
- **Source textures are changed.** The bake switches on **Read/Write** in the import settings of the textures it uses.

## Interactables

The right column lists the interactables of the screen. All frames of the screen share them.

| Setting | Meaning |
|---|---|
| **Name** | Letters, digits and underscores, no digit at the start. Unique on its screen, unless the values differ. |
| **Type** | Button, input field, output field, scrollbar, slider or URL field, see [Interactables](Interactables.md). |
| **Value** | Only for buttons: a text that is passed on with the press. Ten number keys can share the name `Key` and have the values 0 to 9. |
| **Scriban Template** | A template for this one item. Empty: the template of its type from the layout asset, whose name is shown below the field. |
| **Rect (px)** | The area, in pixels of the frame. |
| **Lock** | Protects the item from being dragged. |

**Template Validation** looks through the templates for methods that are defined twice or called but missing. It does not read the application, connection and screen templates, so it can report a method as missing that one of these defines.

## The tab Builder & Settings

![The tab Builder and Settings with numbered fields](images/panel-settings.png)

| Section | Setting | Meaning |
|---|---|---|
| **Atlas** | Atlas Width, Atlas Height | Size of the texture, 512 to 4096. |
| | Existing Atlas Preview | The baked texture, shown in the mini map. Filled in by the bake. |
| **Script Generation** | Generate Script | Has to be on for the script to be written by a bake from other tools. **Build** in this window always writes it. |
| | Main Script File Name | Name of the script and its class. |
| | Main Script Output Folder | Where the script goes. Required: without it, the window cannot find the script to attach it. |
| **Scene Setup** | Screen Scene Ref (1) | The Canvas Builder component in the scene that you are working on. **Add to Selected** creates one. |
| **Scene References** | Render Quad Renderer (2) | The quad that shows the panel. |
| | Canvas Root (3) | The object that gets the canvas. Found by itself when it is a child of the quad and named `UICanvasRoot`. The window does not create it. |
| | Target Screen Controller | The object with the script. Created by the first build. |
| | MQTT Manager, Connection ID, MQTT Topic Prefix | Only for scripts that use [UdonMQTT](https://github.com/Eurofurence-VR/UdonMQTT). They are copied into fields of the same name. |
| | Re-normalize | Looks up the UdonBehaviour of the controller again, in case the window warns that the controller is not one. |
| **Build Settings** | Verbose Log | Writes every binding to the Console. |
| | Canvas Forward Offset (m) | Distance of the canvas from the quad. The default of -0.0015 puts it 1.5 mm in front. |
| | UI Units Per Meter (4) | Size of the texts in text fields. Width of the frame in pixels divided by the width of the quad in meters makes one unit one pixel. |
| | Scale With Object | On: the texts grow and shrink with the object that has the Canvas Builder. |
| | Delete Orphans | Removes canvas objects whose interactable is gone from the layout. |
| **Bake / Build** | Output Folder | Where the texture goes. Required. |
| | Base Name | Name of the texture file. Empty: the name of the layout. |

### Which steps a change needs

| You changed | Bake & Attach Udon Script | Bake Texture | Build Canvas & Bake Udon Script values |
|---|:---:|:---:|:---:|
| only the picture (layers) | | x | |
| the position of an interactable | x | | x |
| screens, frames, names, new interactables | x | x | x |
| a template | x | | x |

When in doubt, tick all three. If the script changed, the build waits until Unity has compiled it and then goes on by itself.

**Auto Rebuild Canvas** rebuilds the canvas after every change in the window.

## The layout asset

Select the asset to see all settings in the Inspector. These are not in the window:

![The layout asset in the Inspector with the output folders and the templates numbered](images/panel-layout-asset.png)

| Field | Meaning |
|---|---|
| **Main**, **Screen**, **Application**, **Connection Scriban Template** (2) | The templates for the script as a whole, see [Templates](Templates.md). |
| **Button**, **Input Field**, ... **Scriban Template** (3) | The template for each type of interactable. |
| **Script Namespace** | Namespace of the script, `OTTUI` by default. |
| **Sync Mode** | `Manual`, `Continuous`, `NoVariableSync` or `None`, as in UdonSharp. |
| **Execution Order** | When the script starts compared to others. Higher is later, 9999 by default. |
| **Render Quad Material** | Assigned to the quad by the build. Empty: the quad keeps its material. |
| **Canonical Script Guid**, **Canonical Program Asset Guid** | Fixed identities for the generated files, see [Fixed GUIDs](Templates.md#fixed-guids-for-the-generated-files). |
| **Field Name** of a screen or frame (under **Screens**) | The name used in the script instead of the display name. |
| **Mqtt State** of a frame | See [Frames that follow a state](Templates.md#frames-that-follow-a-state). |

## Layouts inside a package

A layout in `Packages` cannot be changed or built. For such a layout, **Builder & Settings** offers **Checkout Atlas to Assets/**: it copies the layout into a folder of your choice and points the Canvas Builders in the open scenes to the copy. Script and texture then go there as well. The copy remembers where it came from, so other tools use it instead of making another one.
