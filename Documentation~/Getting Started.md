# Getting started

This guide builds a panel that switches a lamp and sets its brightness. After that you add a button of your own to it. You need a VRChat world project and no knowledge of this package.

1. [Add the package](#1-add-the-package)
2. [Copy the starter panel](#2-copy-the-starter-panel)
3. [Place the screen in the scene](#3-place-the-screen-in-the-scene)
4. [Connect and build](#4-connect-and-build)
5. [Assign the lamp and try it](#5-assign-the-lamp-and-try-it)
6. [Add a button of your own](#6-add-a-button-of-your-own)
7. [Start a panel of your own](#7-start-a-panel-of-your-own)

## 1. Add the package

![The listing page with its button and the entry of OTT UI Builder](images/panel-listing.png)

1. Open **https://ot-t-labs.github.io/vpm/** and press **Add to VRChat Creator Companion** (1). Confirm in the Creator Companion.
2. Open your world project there with **Manage Project** and add **OTT UI Builder** (2). ScribanGen is added with it.
3. Open the project in Unity.
4. Look for the folder `Assets/TextMesh Pro`. If it is missing, choose **Window > TextMeshPro > Import TMP Essential Resources** and press **Import**. It holds the font of the panel's texts.

## 2. Copy the starter panel

The package turns templates into a script but brings no templates for a whole panel. The starter panel has a small set that you can keep using for your own panels.

1. Download [this repository as a ZIP](https://github.com/OT-T-Labs/OTT-UI-Builder/archive/refs/heads/main.zip) and unpack it.
2. Copy the folder `Samples~/Starter Panel` from it into the `Assets` folder of your project.

![The folder Starter Panel in the Project window](images/panel-folder.png)

| In the folder | What it is |
|---|---|
| `Panel` | The shader of the screen. It shows one frame and brightens a pressed button. |
| `Templates` | What every panel needs: the script around it, and one template for each kind of button or field. |
| `Lamp Panel` | The example: its layout, texture and material, and `Lamp Panel App`, the template that says what this panel does. |

## 3. Place the screen in the scene

![Lamp Panel, Screen and UICanvasRoot in the Hierarchy](images/panel-hierarchy.png)

1. Choose **GameObject > Create Empty** and name the object `Lamp Panel`. Put it where the panel should be, for example at position 0, 1.4, 2.
2. Right-click it, choose **3D Object > Quad** and name the quad `Screen`. Set its **Scale** to 0.8, 0.5, 1.
   The panel's pictures are 1024 x 640 pixels. The quad has the same proportions, so nothing is stretched.
3. Right-click `Screen`, choose **Create Empty** and name the object `UICanvasRoot`. The window finds it by this name.
4. Add a light for the panel to switch, for example **GameObject > Light > Point Light**.

A quad is only visible from one side. If you don't see it, look at it from the other side or turn `Lamp Panel` by 180 degrees.

## 4. Connect and build

1. Choose **OTT Labs > UI Builder > Layout Editor**. Drag the layout `Assets/Starter Panel/Lamp Panel/Lamp Panel` into **Layout Asset** at the top of the window. The texture and the material in this folder have the same name; the field only takes the layout.
2. Open the tab **Builder & Settings**.
3. Select `Lamp Panel` in the Hierarchy and press **Add to Selected** in the window. The object now has the component that links it to the layout, and the window shows its settings.

![The tab Builder and Settings with numbered fields](images/panel-settings.png)

4. **Screen Scene Ref** (1) shows `Lamp Panel`. Drag `Screen` into **Render Quad Renderer** (2). **Canvas Root** (3) fills in by itself.
5. Set **UI Units Per Meter** (4) to 1280. The picture is 1024 pixels wide and the quad 0.8 m, and 1024 / 0.8 = 1280. With this number, text sizes in the layout are pixels of the picture.
6. Save the scene, tick all three steps (5) and press **Build** (6).

Unity compiles the new script, then the build goes on by itself. It is done when the Console says *Attached LampPanel to ScreenController*.

![The built objects in the Hierarchy](images/panel-hierarchy-built.png)

The builder has added the hit areas under `UICanvasRoot` and an object `ScreenController` with the script. Until you press Play, the quad shows the whole texture with all frames at once. That is normal: the script picks the frame when the world starts.

## 5. Assign the lamp and try it

![The controller in the Inspector with the light assigned](images/panel-controller.png)

1. Select `ScreenController` and drag your light into **Lamp** (1). The other fields are filled in by the builder.
2. Save the scene and press Play. Aim at the panel and click.

![The panel in play mode](images/panel-plain-on.png)

**Switch on** turns on the light, the slider sets its brightness, and **Info** opens the second screen. In VRChat, the lamp is the same for everyone in the instance. Which screen is open is each visitor's own choice.

## 6. Add a button of your own

The new button *Night light* turns on the lamp at 5 percent. A button has three parts: its picture, its hit area and what it does.

### The picture

Open the tab **Editor** of the window. **Active Screen** is *Main* and the active frame is *Lamp Off*.

![A color fill layer named Night Button](images/panel-night-layer.png)

1. Press **Add Layer** (1). The new layer is at the end of the list. Set (2)
   - **Name**: `Night Button`
   - **Source Type**: Color Fill
   - **Color**: `#2B3650`
   - **Rect in Screen**: X 480, Y 48, W 464, H 72
2. Press **Add Layer** again for the label. Set **Name** to `Night Label` and **Source Type** to Text. Then set

   ![The text layer Night Label](images/panel-night-text.png)

   - **String** (1): `Night light`
   - **TMP Font** (2): `LiberationSans SDF`. Without a font the text stays empty.
   - **Font Size**: 36
   - **Rect in Screen** (3): the same numbers as for the button

3. The frame *Lamp On* needs both layers too. Press **Select Layer** on `Night Button`, then **Clone to Frame...** (4) and choose **Main > Lamp On**. Do the same with `Night Label`. Later layers cover earlier ones, so the button has to come first.

### The hit area

![The interactable Night](images/panel-night-interactable.png)

In the right column, press **Add** (1). Name the new interactable `Night` (2) and give it the same rect (3). It belongs to the whole screen, so both frames have it.

### What it does

Open `Assets/Starter Panel/Lamp Panel/Lamp Panel App.sbn` in a text editor. It is the part of the script that you write yourself. Add a case for the new button to `_u_OnButton`:

```csharp
        case "Night":
            _lampOn = true;
            _brightness = 0.05f;
            _u_ShareLamp();
            break;
```

Save the file. In the tab **Builder & Settings**, tick all three steps again and press **Build**.

![The finished panel with the new button](images/panel-night.png)

Don't change `LampPanel.cs`. The builder writes this file anew with every build; your code belongs in the template.

## 7. Start a panel of your own

The quickest way is a copy of the lamp panel's layout.

1. Create a folder for the new panel, for example `Assets/My Panel`.
2. Duplicate `Lamp Panel` (the layout), `Lamp Panel App` and `Lamp Panel` (the material) with **Ctrl + D**, move the copies into the folder and rename them.
3. Select the new layout and change these fields in the Inspector:

![The layout asset in the Inspector](images/panel-layout-asset.png)

| Field | Value |
|---|---|
| **Main Script File Name** | a new name, for example `MyPanel`. It becomes the name of the class, so no other script may have it. |
| **Output Folder**, **Main Script Output Folder** (1) | your folder |
| **Canonical Program Asset Guid** | change a few of the characters. It has to stay 32 characters long, made of 0-9 and a-f. |
| **Application Scriban Template** (2) | your copy of `Lamp Panel App` |
| **Render Quad Material** | your copy of the material |

   The templates for the main script (2) and for the buttons and fields (3) stay the ones of the starter panel.

4. Rename the screens and frames, replace the layers and interactables, and write your own template to match. The names in the template come from the layout: the frame *Lamp On* is `lampOnFrameIndex`, the output field *Percent* on the screen *Main* is `Main_Percent_Field`. [Names](Templates.md#names) has the rules.
5. Place a second screen in the scene as in step 3 and build it as in step 4. After the first build, drag the new texture into the **Atlas** slot of your material.

You can also start from nothing with **Assets > Create > OTT Labs > UI Builder > Atlas Layout** and fill in the fields above yourself. Tick **Generate Script** then, and enter a **Canonical Program Asset Guid** before the first build ([why](Troubleshooting.md#known-faults-in-130)).

## Where to go next

- [Layout editor](Layout%20Editor.md): every setting of layers, frames and screens
- [Interactables](Interactables.md): sliders, input fields and URL fields, with code
- [Templates and the generated script](Templates.md): what happens between the layout and the script
