# Reference

- [The Canvas Builder component](#the-canvas-builder-component)
- [The built canvas](#the-built-canvas)
- [What ends up in the world](#what-ends-up-in-the-world)
- [Building from a script](#building-from-a-script)
- [Fixed asset GUIDs](#fixed-asset-guids)
- [Moving from VR Phone World Edition 2.x](#moving-from-vr-phone-world-edition-2x)
- [Files](#files)

## The Canvas Builder component

`OTTUICanvasBuilder` links a layout to the objects in the scene, one for each panel. **Builder & Settings** shows the same fields.

| Field | Default | Meaning |
|---|---|---|
| `atlasLayout` | | The layout asset. Its type is `ScriptableObject`, because the class of the layout only exists in the editor. |
| `renderQuadRenderer` | | The screen. It does not have to be a quad: the canvas is aligned with the face of the mesh whose UV coordinates are closest to the middle of the texture. |
| `targetScreenController` | | The UdonBehaviour of the script. |
| `canvasRoot` | | The object that becomes the canvas. If it is empty, a build from a script looks for a child of the screen named `UICanvasRoot` or `VRPhoneCanvasRoot` and creates it if there is none. The window needs an existing one. |
| `canvasForwardOffsetMeters` | -0.0015 | Distance from the screen. |
| `uiUnitsPerMeter` | 1000 | Units of the canvas in one meter. |
| `scaleWithObject` | off | On: the units follow the scale of the object that has this component. Use it for a prop that is scaled as a whole, not for an object whose scale is the size of its screen. |
| `deleteOrphans` | on | Removes canvas objects that are no longer in the layout. |
| `mqttManager`, `connectionId`, `mqttTopicPrefix` | none, -1, empty | Copied into the script if it has [fields with these names](Templates.md#what-the-script-has-to-provide). |

If the material of the screen has a property `_Screen_ScreenRect`, `_ScreenRect` or `_DisplayRect`, the canvas covers only this part of the face: x, y, width and height, from 0 to 1.

## The built canvas

```
UICanvasRoot              Canvas (world space), GraphicRaycaster, VRC UI Shape, BoxCollider (trigger)
└── Screens
    └── <Screen>          one for each screen, only the open one is active
        ├── <Screen>_<Name>_<Value>     Button on a transparent image
        ├── <Screen>_<Name>             Slider: Fill Area/Fill, Handle Slide Area/Handle
        ├── <Screen>_<Name>             Scrollbar: Handle
        ├── <Screen>_<Name>             Input field: Text Area, Placeholder
        ├── <Screen>_<Name>             Output field: the same, and clicks go through it
        └── <Screen>_<Name>             URL field: Text, Placeholder
```

- Colliders on the screen itself that are not triggers are removed, since they would catch the pointer.
- Hit areas are transparent images that Unity does not draw.
- A build keeps objects that are still in the layout and sets them up again. Changes that you make to them by hand can be lost.

## What ends up in the world

The texture, the material, the generated script and the canvas. The Canvas Builder component is removed from the scene while the world is packed, so the layout, its source images and the templates stay out of the upload.

## Building from a script

Editor scripts can use these members. Other tools of OT&T Labs find them by name, so their names and parameters stay as they are.

| Type | Members |
|---|---|
| `OTTLabs.UIBuilder.Editor.OTTUIAtlasBaker` | `BakeTexture(layout, folder, baseName, out texture)`, `BakeScript(layout, folder, baseName)`, `BakeAtlas(layout, folder, baseName, out texture)`, `IsPackagesPath(path)`, `CheckoutAtlas(layout)`, `CheckoutAtlas(layout, folder)`, `FindExistingCheckout(layout)`, `EnsureEditableLayout(layout)`, `AutoCheckoutFolder` |
| `OTTLabs.UIBuilder.Editor.OTTUICanvasBuildPipeline` (internal, reached by reflection) | `Build(OTTUICanvasBuilder, bool logVerbose)`, and `Build` with layout, renderer, canvas root, controller, forward offset, units per meter, delete orphans and verbose log |
| `OTTLabs.UIBuilder.Editor.OTTUIAtlasLayoutWindow` | `Open()`, `SelectSceneRef(OTTUICanvasBuilder)`, private field `layout` |
| `OTTLabs.UIBuilder.OTTUIAtlasLayout` | all public fields, the nested types and enums, `Interactable.EnsureOptionsType()` |
| `OTTLabs.UIBuilder.OTTUICanvasBuilder` | all public fields |

- `BakeAtlas` writes the texture, and the script if **Generate Script** is on.
- `BakeScript` and `BakeAtlas` copy a layout from a package to `Assets/OTT UI Generated/<layout>` first and use that copy from then on.
- A new script has to be compiled before the canvas can be built.
- `AssetDatabase.FindAssets("t:OTTUIAtlasLayout")` finds all layouts of a project.

## Fixed asset GUIDs

Scenes, prefabs and layouts refer to these files. Their GUIDs never change.

| GUID | File |
|---|---|
| `3035995a3de1c3b4b9135b5ff2a26fcc` | `Layout/OTTUIAtlasLayout.cs` |
| `306ed8a04753b5447a062cfd85382aab` | `SceneComponents/OTTUICanvasBuilder.cs` |
| `3dd42f8132c82ba4399346568d2b797b` | `Templates/Screens/Screen.sbn` |

## Moving from VR Phone World Edition 2.x

Up to version 2.0.1, the builder was a part of VR Phone World Edition. From 3.0.0 on, VR Phone uses this package.

- **Don't install both side by side.** VR Phone 2.x contains files with the same GUIDs. Update VR Phone to 3.x; it brings this package along.
- **Layouts:** open a layout from the old version once and save it. Unity then stores its interactables under the new class names.
- **Editor scripts:** replace `using VRPhoneUI;` with `using OTTLabs.UIBuilder;`, `VRPhoneUIAtlasLayout` with `OTTUIAtlasLayout` and `VRPhoneUICanvasBuilder` with `OTTUICanvasBuilder`. The assemblies are `OTTLabs.UIBuilder.Layout`, `OTTLabs.UIBuilder.Editor` and `OTTLabs.UIBuilder.SceneComponents`.

## Files

| Folder | Contents |
|---|---|
| `Layout` | the layout asset |
| `SceneComponents` | the Canvas Builder component |
| `Editor` | the window, the bake of texture and script, the canvas build, the removal of the component from builds |
| `Templates/Screens` | the template for screens |
| `Samples~/Starter Panel` | the templates, shader and example that [Getting started](Getting%20Started.md) uses |
| `Documentation~` | these pages |
