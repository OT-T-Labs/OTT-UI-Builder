# Changelog

## 1.3.1

- The first build of a new layout no longer stops with *Unable to find valid U# program asset*. The builder creates the UdonSharp program asset for every script. **Canonical Program Asset Guid** is optional again, as intended.
- A panel whose first build stopped there in an earlier version is repaired by the next **Build**.
- **Scroll Vertical** and **Scroll Horizontal** can be built. They call the script on every change and fill the field `<Screen>_<Name>_Scrollbar`. New settings: steps, handle size and colors.
- An interactable can change its type and keep its name. Before, the canvas build stopped at it, or an input field that had been an output field could not be used.
- A turned **Color Fill** is baked turned, like in the preview.
- Turned textures, sprites and texts are baked as the preview shows them. Before, they were cut off at their rect, and skewed if the rect was not square. Turned patterns made with **Repeat** look the same as before.
- The preview of turned and repeated layers is painted by the same code as the texture, so the two always match.
- The starter panel is a sample now: **Window > Package Manager > OTT UI Builder > Samples**. It has a template for scrollbars and no fixed GUID any more.

## 1.3.0

- **Build** and **Bake All** finish in one go. If the script is new or has changed, attaching it and building the canvas wait until Unity has compiled it, then run by themselves. Before, the first build ended with *Could not resolve controller script type*.
- An UdonMQTT Manager, connection ID or topic prefix that is set on the Canvas Builder in the scene replaces the value in the script, with a line in the Console. A value that only comes from a prefab still fills empty fields only.
- New option **Scale With Object**: the texts grow and shrink with the object that has the Canvas Builder. Off by default.

## 1.2.1

- Comments in the code revised. No change in behaviour.

## 1.2.0

- New interactable **URL Input Field**, a VRChat `VRCUrlInputField` for links that a player types or pastes, with its own template in the layout.
- Output fields let clicks through to what is under them. **Block Raycasts** brings the old behaviour back for a single field.
- The invisible hit areas are no longer drawn.
- Rebuild the canvas of an existing panel to get the last two changes. Layouts and templates keep working as they are.

## 1.1.0

- New interactable **Slider** with a live bar and handle over a baked track, with its own template in the layout and the template variables `slider_min`, `slider_max`, `slider_default` and `slider_whole`.
- Existing layouts and templates are not affected.

## 1.0.1

- An error while a text is baked no longer leaves invisible helper objects behind, which showed up as giant text in the Scene view. Leftovers of earlier errors are removed.
- A text style without a material uses the material of its font.
- An error in one text field is reported with the name of the field, and the canvas build goes on.

## 1.0.0

- First version as a package of its own. Up to its version 2.0.1, VR Phone World Edition contained the builder. The history of the files was kept.
