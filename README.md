# OTT UI Builder

Touch panels for VRChat worlds, designed in a Unity editor window and built with one button: screens with buttons, sliders and text fields that are drawn from a single texture.

![A desk at night with a reading lamp and a panel that switches it](Documentation~/images/panel-hero.png)

*The panel of the starter sample. It switches the lamp for everyone in the instance and sets its brightness. [Getting started](Documentation~/Getting%20Started.md) builds it step by step.*

## How it works

You describe the panel in a **layout asset**. From it, the builder makes

- **a texture** with every screen of the panel, the atlas
- **an UdonSharp script** that knows the screens and receives the presses, generated from templates
- **a canvas** over the screen with the invisible hit areas and the few parts that have to move: text fields and sliders

![The texture of the lamp panel, with three frames in it](Documentation~/images/panel-atlas.png)

In the world, the panel is one quad that shows one part of this texture. To change the screen, the script moves the texture. The builder itself stays in the editor: only the texture, the script and the canvas get into the uploaded world.

| Word | Meaning |
|---|---|
| **Screen** | A page of the panel, with its own hit areas. The lamp panel has two: *Main* and *Info*. |
| **Frame** | One picture of a screen. *Main* has two frames, *Lamp Off* and *Lamp On*, that share the same buttons. |
| **Layer** | A piece of a frame's picture: a texture, a sprite, a text or a color fill. |
| **Interactable** | An area that a visitor can use, or a text that the script writes: button, slider, input field, output field, URL field. |

## Installation

Add the listing **https://ot-t-labs.github.io/vpm/** to the VRChat Creator Companion or ALCOM (the page has a button for it), then add **OTT UI Builder** to your world project. ScribanGen, the template engine it uses, comes along.

| Needs | Version |
|---|---|
| Unity | 2022.3 or 6000.0 |
| VRChat Worlds SDK (`com.vrchat.worlds`) | 3.7.0 or later |
| ScribanGen (`de.ott-labs.scriban-gen`) | 1.0.4 or later, installed automatically |
| TextMesh Pro | the version that comes with Unity |

The package has no ready-made panel in it. Take the [starter panel](Samples~/Starter%20Panel) as well: a set of templates, a shader and a finished example. [Getting started](Documentation~/Getting%20Started.md) shows how.

## Documentation

| Page | Read it to |
|---|---|
| [Getting started](Documentation~/Getting%20Started.md) | install the package, build the lamp panel, add a button of your own, start your own panel |
| [Layout editor](Documentation~/Layout%20Editor.md) | look up what a setting in the window or in the layout asset does |
| [Interactables](Documentation~/Interactables.md) | use buttons, sliders, text fields and URL fields, with the code for each |
| [Templates and the generated script](Documentation~/Templates.md) | write templates, or understand the script that comes out |
| [Troubleshooting](Documentation~/Troubleshooting.md) | find out what a message means or why nothing reacts |
| [Reference](Documentation~/Reference.md) | see the scene component, the built canvas, the names that other tools rely on, and the move from VR Phone 2.x |
| [Changelog](CHANGELOG.md) | see what changed in which version |

**Version 1.3.0 has known faults:** a layout made from nothing needs one extra setting before its first build, and the two scroll types cannot be built. [Troubleshooting](Documentation~/Troubleshooting.md#known-faults-in-130) has the details.

## In use

[VR Phone World Edition](https://github.com/Eurofurence-VR/VR-Phone-World-Edition), a working phone for VRChat worlds, is built with this package. Its templates show a larger panel that is driven over MQTT.

## License

[MIT](LICENSE.md)
