#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEngine;
using TMPro;
using Scriban;
using Scriban.Runtime;
using ScribanGen;
using UnityEditor.SceneManagement;
using UnityEngine.SceneManagement;

namespace OTTLabs.UIBuilder.Editor
{
    public static class OTTUIAtlasBaker
    {
        private const string LogTag = "[OTTUIAtlasBaker]";

        // -------------------- Canonical controller GUIDs --------------------
        // A shipping prefab references the GENERATED controller by GUID (UdonSharp proxy
        // component -> the .cs, UdonBehaviour programSource -> the .asset), but a release ZIP
        // excludes both generated files. A layout can pin the GUIDs its prefab references
        // (canonicalScriptGuid / canonicalProgramAssetGuid); emitting them on the first bake
        // lets the prefab heal itself on a fresh install with no manual rewiring.
        // UdonSharpProgramAsset script GUID (ships with the VRChat Worlds SDK).
        private const string UDONSHARP_PROGRAM_ASSET_SCRIPT_GUID = "c333ccfdd0cbdbc4ca30cef2dd6e6b9b";

        private const string DefaultScriptNamespace = "OTTUI";

        /// <summary>Trimmed lower-case GUID when the value is 32 hex chars, else null (feature off).</summary>
        private static string NormalizeGuid(string guid)
        {
            if (string.IsNullOrWhiteSpace(guid)) return null;
            guid = guid.Trim();
            if (guid.Length != 32) return null;
            foreach (var c in guid)
            {
                bool hex = (c >= '0' && c <= '9') || (c >= 'a' && c <= 'f') || (c >= 'A' && c <= 'F');
                if (!hex) return null;
            }
            return guid.ToLowerInvariant();
        }

        private static string ResolveScriptNamespace(OTTUIAtlasLayout layout) =>
            layout != null && !string.IsNullOrWhiteSpace(layout.scriptNamespace)
                ? layout.scriptNamespace.Trim()
                : DefaultScriptNamespace;

        private static string ResolveBaseName(OTTUIAtlasLayout layout, string baseName)
        {
            if (!string.IsNullOrWhiteSpace(baseName)) return baseName.Trim();
            if (layout != null && !string.IsNullOrWhiteSpace(layout.atlasBaseName)) return layout.atlasBaseName.Trim();
            return layout != null && !string.IsNullOrWhiteSpace(layout.name) ? layout.name : DefaultScriptNamespace;
        }

        // -------------------- Scriban rendering --------------------

        private static bool TryRenderTemplateText(string templateText, object model, out string rendered, out string error, Dictionary<string, object> extra = null)
        {
            rendered = null;
            error = null;

            templateText ??= string.Empty;

            var parsed = Template.Parse(templateText);
            if (parsed.HasErrors)
            {
                var sb = new StringBuilder();
                foreach (var msg in parsed.Messages)
                    sb.AppendLine(msg.ToString());
                error = sb.ToString();
                return false;
            }

            var ctx = new TemplateContext();
            var so = new ScriptObject();

            // Provide both 'model' and flattened convenience fields for templates.
            so.SetValue("model", model, true);
            // Backwards/compat convenience: many templates expect the current object under 'item' or 'it'.
            so.SetValue("item", model, true);
            so.SetValue("it", model, true);

            // Common helpers used across ScribanGen templates.
            so.SetValue("cs", new ScribanGenerator.CsHelpers(), true);

            if (extra != null)
            {
                foreach (var kvp in extra)
                    so.SetValue(kvp.Key, kvp.Value, true);
            }

            ctx.PushGlobal(so);

            try
            {
                rendered = parsed.Render(ctx);
                return true;
            }
            catch (Exception ex)
            {
                error = ex.ToString();
                rendered = null;
                return false;
            }
        }

        private static bool TryRenderTemplate(ScribanTemplate tpl, object model, out string rendered, out string error, Dictionary<string, object> extra = null)
        {
            rendered = null;
            error = null;

            if (tpl == null)
            {
                error = "Template asset is null.";
                return false;
            }

            return TryRenderTemplateText(tpl.TemplateText, model, out rendered, out error, extra);
        }

        // -------------------- Interactable templating --------------------

        private static ScribanTemplate ResolveScreenTemplate(OTTUIAtlasLayout layout, OTTUIAtlasLayout.Screen screen)
        {
            if (screen?.scribanTemplate != null) return screen.scribanTemplate;
            return layout?.screenScribanTemplate;
        }

        private static ScribanTemplate ResolveInteractableTemplate(OTTUIAtlasLayout layout, OTTUIAtlasLayout.Interactable it)
        {
            if (it == null) return null;

            // 1) Explicit override on the interactable.
            var overrideTpl = it.scribanTemplate as ScribanTemplate;
            if (overrideTpl != null)
                return overrideTpl;

            // 2) Fallback to layout defaults by type.
            if (layout != null)
            {
                switch (it.type)
                {
                    case OTTUIAtlasLayout.Interactable.InteractableType.Button:
                        return layout.buttonScribanTemplate;
                    case OTTUIAtlasLayout.Interactable.InteractableType.InputField:
                        return layout.inputFieldScribanTemplate;
                    case OTTUIAtlasLayout.Interactable.InteractableType.OutputField:
                        return layout.outputFieldScribanTemplate;
                    case OTTUIAtlasLayout.Interactable.InteractableType.ScrollVertical:
                        return layout.scrollVerticalScribanTemplate;
                    case OTTUIAtlasLayout.Interactable.InteractableType.ScrollHorizontal:
                        return layout.scrollHorizontalScribanTemplate;
                    case OTTUIAtlasLayout.Interactable.InteractableType.Slider:
                        return layout.sliderScribanTemplate;
                    case OTTUIAtlasLayout.Interactable.InteractableType.UrlInputField:
                        return layout.urlInputFieldScribanTemplate;
                }
            }

            return null;
        }

        private static string ResolveInteractableScriban(OTTUIAtlasLayout layout, OTTUIAtlasLayout.Interactable it, string screenName, string baseName, string className)
        {
            if (it == null) return string.Empty;

            var tpl = ResolveInteractableTemplate(layout, it);
            if (tpl == null)
                return string.Empty;

            var extra = new Dictionary<string, object>
            {
                { "screen_name", screenName },
                { "screenName", screenName },
                { "layout", layout },
                { "base_name", baseName },
                { "baseName", baseName },
                { "class_name", className },
                { "className", className },
                { "namespace", ResolveScriptNamespace(layout) }
            };

            if (TryRenderTemplate(tpl, BuildInteractableTemplateModel(it, screenName, baseName, className, layout), out var rendered, out var err, extra))
                return rendered ?? string.Empty;

            Debug.LogError($"{LogTag} Failed to render interactable template '{tpl.name}' for '{it.name}':\n{err}");
            return string.Empty;
        }

        // -------------------- Public entry points --------------------

        public static void BakeTexture(
            OTTUIAtlasLayout layout,
            string outputFolderAssetPath,
            string baseName,
            out Texture2D bakedAtlas)
        {
            bakedAtlas = null;

            if (layout == null)
            {
                Debug.LogError($"{LogTag} Layout is null.");
                return;
            }

            if (layout.screens == null || layout.screens.Count == 0)
            {
                Debug.LogError($"{LogTag} Layout has no screens.");
                return;
            }

            // Be forgiving: if a file path was passed by accident, use its directory.
            outputFolderAssetPath = GetFolderAssetPath(outputFolderAssetPath);

            if (string.IsNullOrWhiteSpace(outputFolderAssetPath) || !outputFolderAssetPath.StartsWith("Assets", StringComparison.OrdinalIgnoreCase))
            {
                Debug.LogError($"{LogTag} Output folder must be inside the project (Assets/...). Got: '{outputFolderAssetPath}'");
                return;
            }

            if (!AssetDatabase.IsValidFolder(outputFolderAssetPath))
            {
                Debug.LogError($"{LogTag} Output folder does not exist: '{outputFolderAssetPath}'");
                return;
            }

            baseName = ResolveBaseName(layout, baseName);

            int aw = layout.atlasWidth;
            int ah = layout.atlasHeight;

            var atlas = new Texture2D(aw, ah, TextureFormat.RGBA32, false, false)
            {
                name = baseName + "_Atlas"
            };

            // Clear atlas
            var clear = new Color32[aw * ah];
            for (int i = 0; i < clear.Length; i++)
                clear[i] = new Color32(0, 0, 0, 0);
            atlas.SetPixels32(clear);

            // Ensure textures are readable (one texture per layer)
            foreach (var s in layout.screens)
            {
                if (s == null || !s.enabled) continue;

                foreach (var f in EnumerateFrames(s))
                {
                    if (f == null || f.layers == null) continue;
                    foreach (var l in f.layers)
                    {
                        if (l == null) continue;
                        if (l.sourceType == OTTUIAtlasLayout.Layer.LayerSourceType.Sprite)
                        {
                            if (l.sprite != null && l.sprite.texture != null)
                                MakeTextureReadable(l.sprite.texture);
                        }
                        else
                        {
                            if (l.texture != null)
                                MakeTextureReadable(l.texture);
                        }
                    }
                }
            }

            // Compose atlas
            foreach (var s in layout.screens)
            {
                if (s == null || !s.enabled) continue;

                foreach (var f in EnumerateFrames(s))
                {
                    if (f == null) continue;

                    var sr = f.atlasRectPx;
                    if (sr.width <= 0 || sr.height <= 0) continue;

                    if (sr.x < 0 || sr.y < 0 || sr.x + sr.width > aw || sr.y + sr.height > ah)
                        Debug.LogWarning($"{LogTag} Frame '{f.name}' rect {sr} extends outside the atlas ({aw}x{ah}). Pixels will be clipped.");

                    var screenTex = new Texture2D(sr.width, sr.height, TextureFormat.RGBA32, false, false);

                    // Clear screen buffer
                    var sc = new Color32[sr.width * sr.height];
                    for (int i = 0; i < sc.Length; i++)
                        sc[i] = new Color32(0, 0, 0, 0);
                    screenTex.SetPixels32(sc);

                    // Draw layers in bake order (ascending order field, matching editor preview)
                    if (f.layers != null)
                    {
                        foreach (var l in f.layers.Where(x => x != null && x.enabled).OrderBy(x => x.order))
                        {
                            PaintLayer(screenTex, l, l.preserveAlpha);
                        }
                    }

                    screenTex.Apply(false, false);
                    BlitOpaque(atlas, screenTex, sr);
                    UnityEngine.Object.DestroyImmediate(screenTex);
                }
            }

            atlas.Apply(false, false);

            // Save PNG (atlas stays in outputFolderAssetPath)
            var atlasAbsPath = Path.Combine(ToAbsolutePath(outputFolderAssetPath), baseName + ".png").Replace('\\', '/');
            File.WriteAllBytes(atlasAbsPath, atlas.EncodeToPNG());
            AssetDatabase.ImportAsset(ToAssetPath(atlasAbsPath));

            bakedAtlas = AssetDatabase.LoadAssetAtPath<Texture2D>(ToAssetPath(atlasAbsPath));

            // Determine class name from layout.mainScriptFileName (used for scriban context even if we don't generate script)
            var fileNameForClass = string.IsNullOrWhiteSpace(layout.mainScriptFileName) ? (baseName + ".cs") : layout.mainScriptFileName.Trim();
            if (!fileNameForClass.EndsWith(".cs", StringComparison.OrdinalIgnoreCase))
                fileNameForClass += ".cs";
            var classNameForTemplates = Path.GetFileNameWithoutExtension(fileNameForClass);
        }

        /// <summary>True when a layer is turned or repeated. A Color Fill has no repeat, but it can hold values from an earlier source type.</summary>
        internal static bool IsTransformed(OTTUIAtlasLayout.Layer l) =>
            Mathf.Abs(l.rotationDeg) > 0.001f ||
            (l.sourceType != OTTUIAtlasLayout.Layer.LayerSourceType.ColorFill && (l.repeatX > 1 || l.repeatY > 1));

        /// <summary>One layer alone on a transparent frame, painted like in the bake, for the preview of the layout window. The caller owns the texture.</summary>
        internal static Texture2D RenderLayer(OTTUIAtlasLayout.Layer l, int frameWidth, int frameHeight)
        {
            var tex = new Texture2D(Mathf.Max(1, frameWidth), Mathf.Max(1, frameHeight), TextureFormat.RGBA32, false, false)
            {
                hideFlags = HideFlags.HideAndDontSave,
                wrapMode = TextureWrapMode.Clamp
            };
            tex.SetPixels32(new Color32[tex.width * tex.height]);
            PaintLayer(tex, l, false);
            tex.Apply(false, false);
            return tex;
        }

        private static void PaintLayer(Texture2D screenTex, OTTUIAtlasLayout.Layer l, bool preserveAlpha)
        {
            var r = l.rectPx;
            if (r.width <= 0 || r.height <= 0) return;

            bool needsTransform = IsTransformed(l);

            if (l.sourceType == OTTUIAtlasLayout.Layer.LayerSourceType.Text)
            {
                var ts = l.textSource;
                if (ts == null) return;

                bool useGradTint = l.useTintGradient && l.tintGradient != null;
                var textTex = RenderTextTexture(ts, r.width, r.height, useGradTint ? (Color?)Color.white : null);
                if (textTex != null)
                {
                    if (needsTransform)
                        BlitLayerTransformed(screenTex, textTex, null, Color.white, r, l.rotationDeg, l.repeatX, l.repeatY, l.repeatSpacingX, l.repeatSpacingY, null,
                            useGradTint ? l.tintGradient : null, l.tintGradientDirection, preserveAlpha);
                    else if (useGradTint)
                        BlitAlphaOver(screenTex, textTex, r, l.tintGradient, l.tintGradientDirection, null, preserveAlpha);
                    else
                        BlitAlphaOver(screenTex, textTex, r, null, preserveAlpha);
                    UnityEngine.Object.DestroyImmediate(textTex);
                }
                return;
            }

            if (l.sourceType == OTTUIAtlasLayout.Layer.LayerSourceType.ColorFill)
            {
                var fillGradient = l.colorFillMode == OTTUIAtlasLayout.Layer.ColorFillMode.Gradient ? l.colorFillGradient : null;
                if (Mathf.Abs(l.rotationDeg) > 0.001f)
                    FillRotatedAlphaOver(screenTex, r, l.rotationDeg, l.solidColor, fillGradient, l.gradientDirection, preserveAlpha);
                else if (fillGradient != null)
                    FillGradientAlphaOver(screenTex, r, l.colorFillGradient, l.gradientDirection, preserveAlpha);
                else
                    FillAlphaOver(screenTex, r, l.solidColor, preserveAlpha);
                return;
            }

            RectInt? layerClip = l.clipToRect ? (RectInt?)l.clipRectPx : null;

            if (l.sourceType == OTTUIAtlasLayout.Layer.LayerSourceType.Sprite)
            {
                var spr = l.sprite;
                if (spr == null || spr.texture == null) return;

                bool useGradTint = l.useTintGradient && l.tintGradient != null;
                if (needsTransform)
                {
                    BlitLayerTransformed(screenTex, spr.texture, spr, l.tint, r, l.rotationDeg, l.repeatX, l.repeatY, l.repeatSpacingX, l.repeatSpacingY, layerClip,
                        useGradTint ? l.tintGradient : null, l.tintGradientDirection, preserveAlpha);
                }
                else
                {
                    var tex = spr.texture;
                    var tr = spr.textureRect;
                    var uv = new Rect(
                        tr.x / tex.width,
                        tr.y / tex.height,
                        tr.width / tex.width,
                        tr.height / tex.height
                    );
                    if (useGradTint)
                        BlitAlphaOver(screenTex, tex, r, uv, l.tintGradient, l.tintGradientDirection, layerClip, preserveAlpha);
                    else
                        BlitAlphaOver(screenTex, tex, r, uv, l.tint, layerClip, preserveAlpha);
                }
                return;
            }

            // Default / Texture
            if (l.texture == null) return;
            bool useGradTintTex = l.useTintGradient && l.tintGradient != null;
            if (needsTransform)
                BlitLayerTransformed(screenTex, l.texture, null, l.tint, r, l.rotationDeg, l.repeatX, l.repeatY, l.repeatSpacingX, l.repeatSpacingY, layerClip,
                    useGradTintTex ? l.tintGradient : null, l.tintGradientDirection, preserveAlpha);
            else if (useGradTintTex)
                BlitAlphaOver(screenTex, l.texture, r, l.tintGradient, l.tintGradientDirection, layerClip, preserveAlpha);
            else
                BlitAlphaOver(screenTex, l.texture, r, l.tint, layerClip, preserveAlpha);
        }

        public static void BakeScript(
            OTTUIAtlasLayout layout,
            string outputFolderAssetPath,
            string baseName)
        {
            if (layout == null)
            {
                Debug.LogError($"{LogTag} Layout is null.");
                return;
            }

            // A packaged layout is auto-checked-out to Assets/ first, so the layout, the baked
            // atlas, and the generated controller all live together in one editable folder.
            var editable = EnsureEditableLayout(layout);
            if (!ReferenceEquals(editable, layout))
            {
                layout = editable;
                var checkoutFolder = layout.outputFolder != null ? AssetDatabase.GetAssetPath(layout.outputFolder) : null;
                if (!string.IsNullOrEmpty(checkoutFolder))
                    outputFolderAssetPath = checkoutFolder;
            }

            // Be forgiving: if a file path was passed by accident, use its directory.
            outputFolderAssetPath = GetFolderAssetPath(outputFolderAssetPath);

            if (string.IsNullOrWhiteSpace(outputFolderAssetPath) || !outputFolderAssetPath.StartsWith("Assets", StringComparison.OrdinalIgnoreCase))
            {
                if (IsPackagesPath(outputFolderAssetPath))
                {
                    outputFolderAssetPath = GetAutoCheckoutFolder(layout);
                    Debug.LogWarning($"{LogTag} Output folder is in read-only Packages/; redirecting output to '{outputFolderAssetPath}'. Use 'Checkout Atlas to Assets/' in the Settings tab to make this permanent.");
                }
                else
                {
                    Debug.LogError($"{LogTag} Output folder must be inside the project (Assets/...). Got: '{outputFolderAssetPath}'");
                    return;
                }
            }

            if (!AssetDatabase.IsValidFolder(outputFolderAssetPath))
            {
                // The Packages/ redirect target (or a configured folder) may not exist yet
                // (first bake after a fresh install). Create it instead of failing.
                EnsureFolderExists(outputFolderAssetPath);
                if (!AssetDatabase.IsValidFolder(outputFolderAssetPath))
                {
                    Debug.LogError($"{LogTag} Output folder does not exist and could not be created: '{outputFolderAssetPath}'");
                    return;
                }
            }

            baseName = ResolveBaseName(layout, baseName);

            TryGenerateInteractablesScript(layout, outputFolderAssetPath, baseName);
        }

        public static void BakeAtlas(
            OTTUIAtlasLayout layout,
            string outputFolderAssetPath,
            string baseName,
            out Texture2D bakedAtlas)
        {
            // Auto-checkout packaged layouts before any baking (see BakeScript).
            var editable = EnsureEditableLayout(layout);
            if (!ReferenceEquals(editable, layout))
            {
                layout = editable;
                var checkoutFolder = layout != null && layout.outputFolder != null ? AssetDatabase.GetAssetPath(layout.outputFolder) : null;
                if (!string.IsNullOrEmpty(checkoutFolder))
                    outputFolderAssetPath = checkoutFolder;
            }

            BakeTexture(layout, outputFolderAssetPath, baseName, out bakedAtlas);

            if (layout != null && layout.generateScript)
                BakeScript(layout, outputFolderAssetPath, baseName);
        }

        // -------------------- Atlas Checkout --------------------

        public static bool IsPackagesPath(string assetPath) =>
            !string.IsNullOrEmpty(assetPath) &&
            assetPath.StartsWith("Packages/", StringComparison.OrdinalIgnoreCase);

        /// <summary>Root folder for non-interactive (automatic) checkouts. Each layout is checked
        /// out to its own subfolder named after the layout asset.</summary>
        public const string AutoCheckoutFolder = "Assets/OTT UI Generated";

        /// <summary>Automatic checkout destination for a layout: AutoCheckoutFolder/[layout name].</summary>
        private static string GetAutoCheckoutFolder(OTTUIAtlasLayout layout)
        {
            var name = layout != null ? layout.name : null;
            return string.IsNullOrWhiteSpace(name) ? AutoCheckoutFolder : AutoCheckoutFolder + "/" + name.Trim();
        }

        /// <summary>
        /// Copies a layout asset from Packages/ into a user-chosen Assets/ folder, rewires
        /// outputFolder and mainScriptOutputFolder to that destination, and returns the
        /// checked-out layout. Returns null if cancelled or on error.
        /// </summary>
        public static OTTUIAtlasLayout CheckoutAtlas(OTTUIAtlasLayout layout)
        {
            if (layout == null) return null;

            var srcPath = AssetDatabase.GetAssetPath(layout);
            if (!IsPackagesPath(srcPath))
                return layout;

            var absDestDir = EditorUtility.OpenFolderPanel(
                "Checkout Atlas - Choose Destination in Assets/", "Assets", "");
            if (string.IsNullOrEmpty(absDestDir)) return null;

            absDestDir = absDestDir.Replace('\\', '/');
            var dataPath = Application.dataPath.Replace('\\', '/'); // <project>/Assets

            if (!absDestDir.Equals(dataPath, StringComparison.OrdinalIgnoreCase) &&
                !absDestDir.StartsWith(dataPath + "/", StringComparison.OrdinalIgnoreCase))
            {
                EditorUtility.DisplayDialog("Invalid Destination",
                    "Choose a folder inside this project's Assets/ directory.", "OK");
                return null;
            }

            // Map the absolute pick onto an AssetDatabase path ("Assets" or "Assets/Sub/Dir").
            var destDir  = "Assets" + absDestDir.Substring(dataPath.Length);
            var destPath = CombineAssetPath(destDir, Path.GetFileName(srcPath));

            if (!AssetDatabase.IsValidFolder(destDir))
                AssetDatabase.Refresh(); // a folder created inside the OS picker is not imported yet

            if (!AssetDatabase.IsValidFolder(destDir))
            {
                EditorUtility.DisplayDialog("Invalid Destination",
                    $"Folder not found in AssetDatabase:\n{destDir}", "OK");
                return null;
            }

            if (AssetDatabase.LoadAssetAtPath<OTTUIAtlasLayout>(destPath) != null &&
                !EditorUtility.DisplayDialog("File Exists",
                    $"An atlas already exists at:\n{destPath}\n\nOverwrite?", "Overwrite", "Cancel"))
                return null;

            return CheckoutAtlas(layout, destDir);
        }

        /// <summary>
        /// Non-interactive checkout core: copies the packaged layout into destDir (created if
        /// missing), stamps sourceLayoutGuid for checkout discovery, rewires the output folders,
        /// and repoints any scene OTTUICanvasBuilder that referenced the packaged layout.
        /// </summary>
        public static OTTUIAtlasLayout CheckoutAtlas(OTTUIAtlasLayout layout, string destDir)
        {
            if (layout == null) return null;

            var srcPath = AssetDatabase.GetAssetPath(layout);
            if (!IsPackagesPath(srcPath))
                return layout;

            EnsureFolderExists(destDir);
            if (!AssetDatabase.IsValidFolder(destDir))
            {
                Debug.LogError($"{LogTag} Checkout failed: destination folder could not be created: '{destDir}'");
                return null;
            }

            var destPath = CombineAssetPath(destDir, Path.GetFileName(srcPath));

            if (!AssetDatabase.CopyAsset(srcPath, destPath))
            {
                Debug.LogError($"{LogTag} Checkout failed: could not copy {srcPath} -> {destPath}");
                return null;
            }

            AssetDatabase.ImportAsset(destPath, ImportAssetOptions.ForceUpdate);
            var newLayout = AssetDatabase.LoadAssetAtPath<OTTUIAtlasLayout>(destPath);
            if (newLayout == null)
            {
                Debug.LogError($"{LogTag} Checkout failed: could not load the copied atlas.");
                return null;
            }

            // Provenance: lets EnsureEditableLayout find and reuse this checkout later.
            newLayout.sourceLayoutGuid = AssetDatabase.AssetPathToGUID(srcPath);

            // Rewire outputFolder if it points into Packages/ or is unset
            var outFolderPath = newLayout.outputFolder != null
                ? AssetDatabase.GetAssetPath(newLayout.outputFolder) : null;
            if (string.IsNullOrEmpty(outFolderPath) || IsPackagesPath(outFolderPath))
                newLayout.outputFolder = AssetDatabase.LoadAssetAtPath<DefaultAsset>(destDir);

            // Script output follows the checkout; an explicit Assets/ folder chosen by the user
            // is left alone. The bake's class-name guard keeps one generated controller per
            // project even when several checkouts exist.
            var scriptFolderPath = newLayout.mainScriptOutputFolder != null
                ? AssetDatabase.GetAssetPath(newLayout.mainScriptOutputFolder) : null;
            if (string.IsNullOrEmpty(scriptFolderPath) || IsPackagesPath(scriptFolderPath))
                newLayout.mainScriptOutputFolder = AssetDatabase.LoadAssetAtPath<DefaultAsset>(destDir);

            EditorUtility.SetDirty(newLayout);
            AssetDatabase.SaveAssets();

            RewireSceneBuilders(layout, newLayout);

            Debug.Log($"{LogTag} Checked out atlas to {destPath}");
            return newLayout;
        }

        /// <summary>Repoints OTTUICanvasBuilder components in loaded scenes from the packaged
        /// layout to its checkout, so canvas builds and bakes target the editable copy.</summary>
        private static void RewireSceneBuilders(OTTUIAtlasLayout from, OTTUIAtlasLayout to)
        {
            if (from == null || to == null) return;
            foreach (var builder in UnityEngine.Object.FindObjectsOfType<OTTUICanvasBuilder>(true))
            {
                if (builder.atlasLayout == from)
                {
                    Undo.RecordObject(builder, "Rewire Atlas Layout to Checkout");
                    builder.atlasLayout = to;
                    EditorUtility.SetDirty(builder);
                    Debug.Log($"{LogTag} Rewired '{builder.name}' canvas builder to the checked-out atlas.", builder);
                }
            }
        }

        /// <summary>Finds an existing checkout of the given packaged layout (an Assets/ layout
        /// whose sourceLayoutGuid matches), or null.</summary>
        public static OTTUIAtlasLayout FindExistingCheckout(OTTUIAtlasLayout packagedLayout)
        {
            if (packagedLayout == null) return null;
            var srcGuid = AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(packagedLayout));
            if (string.IsNullOrEmpty(srcGuid)) return null;

            foreach (var guid in AssetDatabase.FindAssets("t:" + nameof(OTTUIAtlasLayout)))
            {
                var path = AssetDatabase.GUIDToAssetPath(guid);
                if (IsPackagesPath(path)) continue;
                var candidate = AssetDatabase.LoadAssetAtPath<OTTUIAtlasLayout>(path);
                if (candidate != null && candidate.sourceLayoutGuid == srcGuid)
                    return candidate;
            }
            return null;
        }

        /// <summary>
        /// Returns an editable (Assets/) layout for the given one. Layouts already in Assets/ are
        /// returned as-is. For packaged layouts this reuses an existing checkout (via
        /// sourceLayoutGuid) or performs an automatic checkout to a subfolder of
        /// <see cref="AutoCheckoutFolder"/> named after the layout.
        /// Returns the original layout if checkout fails. Also callable via reflection from the
        /// OTT Labs MCP handlers, which guard their layout mutations with it.
        /// </summary>
        public static OTTUIAtlasLayout EnsureEditableLayout(OTTUIAtlasLayout layout)
        {
            if (layout == null) return null;

            var path = AssetDatabase.GetAssetPath(layout);
            if (!IsPackagesPath(path))
                return layout;

            var existing = FindExistingCheckout(layout);
            if (existing != null)
            {
                Debug.Log($"{LogTag} Using existing checkout '{AssetDatabase.GetAssetPath(existing)}' for packaged layout '{path}'.");
                RewireSceneBuilders(layout, existing);
                return existing;
            }

            var checkedOut = CheckoutAtlas(layout, GetAutoCheckoutFolder(layout));
            if (checkedOut == null)
            {
                Debug.LogWarning($"{LogTag} Auto-checkout of '{path}' failed; continuing with the packaged (read-only) layout.");
                return layout;
            }

            Debug.Log($"{LogTag} Auto-checked-out packaged layout '{path}' to '{AssetDatabase.GetAssetPath(checkedOut)}'.");
            return checkedOut;
        }

        // -------------------- Script generation --------------------

        private static string CombineAssetPath(string folderAssetPath, string fileOrSubpath)
        {
            folderAssetPath = (folderAssetPath ?? string.Empty).Replace('\\', '/').TrimEnd('/');
            fileOrSubpath = (fileOrSubpath ?? string.Empty).Replace('\\', '/').TrimStart('/');
            return string.IsNullOrEmpty(folderAssetPath) ? fileOrSubpath : $"{folderAssetPath}/{fileOrSubpath}";
        }

        private static void EnsureFolderExists(string folderAssetPath)
        {
            folderAssetPath = (folderAssetPath ?? string.Empty).Replace('\\', '/').TrimEnd('/');
            if (string.IsNullOrEmpty(folderAssetPath) || AssetDatabase.IsValidFolder(folderAssetPath))
                return;

            if (!folderAssetPath.StartsWith("Assets", StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException($"Folder must be under Assets/. Got: {folderAssetPath}");

            var parent = Path.GetDirectoryName(folderAssetPath)?.Replace('\\', '/');
            var name = Path.GetFileName(folderAssetPath);

            if (string.IsNullOrEmpty(parent))
                return;

            if (!AssetDatabase.IsValidFolder(parent))
                EnsureFolderExists(parent);

            if (!AssetDatabase.IsValidFolder(folderAssetPath))
                AssetDatabase.CreateFolder(parent, name);
        }

        
        private static ScriptObject BuildInteractableTemplateModel(
            OTTUIAtlasLayout.Interactable it,
            string screenName,
            string baseName,
            string className,
            OTTUIAtlasLayout layout)
        {
            var so = new ScriptObject();

            // Core fields expected by templates
            so.SetValue("name", it?.name ?? string.Empty, true);
            so.SetValue("value", it?.value ?? string.Empty, true);
            so.SetValue("type", it != null ? it.type.ToString() : string.Empty, true);

            // Screen context
            so.SetValue("screen_name", screenName ?? string.Empty, true);
            so.SetValue("screenName", screenName ?? string.Empty, true);

            // Method name (either user-provided on the interactable via reflection, or generated)
            var methodName = GetInteractableMethodName(it, screenName);
            so.SetValue("method_name", methodName, true);
            so.SetValue("methodName", methodName, true);

            // Useful context for advanced templates
            so.SetValue("base_name", baseName ?? string.Empty, true);
            so.SetValue("baseName", baseName ?? string.Empty, true);
            so.SetValue("class_name", className ?? string.Empty, true);
            so.SetValue("className", className ?? string.Empty, true);
            so.SetValue("layout", layout, true);

            // Expose original object in case templates want to access Unity fields directly
            so.SetValue("source", it, true);

            // Normalized rect within the primary frame (0..1), computed directly from layout.
            // These drive _u_FlashButton and any template that needs per-button UV rects.
            if (it != null)
            {
                var layoutScreen = layout?.screens?.FirstOrDefault(s => s?.name == screenName);
                var frames = layoutScreen != null ? EnumerateFrames(layoutScreen).Where(f => f != null).ToList() : null;
                var primaryFrame = (frames != null && frames.Count > 0) ? frames[0] : null;
                int pw = primaryFrame != null ? Mathf.Max(1, primaryFrame.atlasRectPx.width) : 1;
                int ph = primaryFrame != null ? Mathf.Max(1, primaryFrame.atlasRectPx.height) : 1;

                so.SetValue("nx", (float)it.rectPx.x / pw, true);
                so.SetValue("ny", (float)it.rectPx.y / ph, true);
                so.SetValue("nw", (float)it.rectPx.width / pw, true);
                so.SetValue("nh", (float)it.rectPx.height / ph, true);
                so.SetValue("x",  it.rectPx.x, true);
                so.SetValue("y",  it.rectPx.y, true);
                so.SetValue("w",  it.rectPx.width, true);
                so.SetValue("h",  it.rectPx.height, true);
            }

            // Slider range, so a template can map the raw value or declare a matching default.
            var sliderOpts = it?.options as OTTUIAtlasLayout.SliderOptions;
            so.SetValue("slider_min",     sliderOpts != null ? sliderOpts.minValue : 0f, true);
            so.SetValue("slider_max",     sliderOpts != null ? sliderOpts.maxValue : 1f, true);
            so.SetValue("slider_default", sliderOpts != null ? sliderOpts.defaultValue : 0f, true);
            so.SetValue("slider_whole",   sliderOpts != null && sliderOpts.wholeNumbers, true);

            // dtmf_digit: DTMF symbol for this button (Star->*, Hash->#, Plus->+, others pass through)
            var dtmfVal = it?.value ?? string.Empty;
            so.SetValue("dtmf_digit",
                dtmfVal == "Star" ? "*" : dtmfVal == "Hash" ? "#" : dtmfVal == "Plus" ? "+" : dtmfVal,
                true);

            return so;
        }

        private static string GetInteractableMethodName(OTTUIAtlasLayout.Interactable it, string screenName)
        {
            if (it == null) return "";

            // If the user added a field/property like methodName / method_name, use it.
            var t = it.GetType();
            string ReadMember(params string[] names)
            {
                foreach (var n in names)
                {
                    var f = t.GetField(n);
                    if (f != null && f.FieldType == typeof(string))
                    {
                        var v = f.GetValue(it) as string;
                        if (!string.IsNullOrWhiteSpace(v)) return v;
                    }

                    var p = t.GetProperty(n);
                    if (p != null && p.PropertyType == typeof(string) && p.GetIndexParameters().Length == 0)
                    {
                        var v = p.GetValue(it, null) as string;
                        if (!string.IsNullOrWhiteSpace(v)) return v;
                    }
                }
                return null;
            }

            var user = ReadMember("methodName", "method_name", "MethodName", "Method");
            if (!string.IsNullOrWhiteSpace(user))
                return SanitizeIdentifier(user);

            // Fallback: derive from interactable name.
            // (Optionally prefix with screen to reduce collisions if you reuse names across screens.)
            // Buttons, sliders, scrollbars and URL fields carry their value in the name, exactly like the canvas builder's event name.
            string raw;
            if (it.type == OTTUIAtlasLayout.Interactable.InteractableType.Button ||
                it.type == OTTUIAtlasLayout.Interactable.InteractableType.Slider ||
                it.type == OTTUIAtlasLayout.Interactable.InteractableType.ScrollVertical ||
                it.type == OTTUIAtlasLayout.Interactable.InteractableType.ScrollHorizontal ||
                it.type == OTTUIAtlasLayout.Interactable.InteractableType.UrlInputField)
            {
                raw = string.IsNullOrEmpty(it.value)
                    ? it.screenName + "_" + it.name
                    : it.screenName + "_" + it.name + "_" + it.value;
            }
            else
            {
                raw = it.screenName + "_" + it.name;
            }
            var sanitized = SanitizeIdentifier(raw);
            if (string.IsNullOrWhiteSpace(sanitized))
                sanitized = SanitizeIdentifier($"{it.type}");

            return sanitized;
        }

        private static string SanitizeIdentifier(string s)
        {
            if (string.IsNullOrWhiteSpace(s)) return string.Empty;

            // Replace invalid chars with underscores
            var chars = s.Trim().ToCharArray();
            for (int i = 0; i < chars.Length; i++)
            {
                var c = chars[i];
                bool ok = (c == '_') || (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9');
                chars[i] = ok ? c : '_';
            }

            var cleaned = new string(chars);

            // Identifiers can't start with a digit
            if (cleaned.Length > 0 && cleaned[0] >= '0' && cleaned[0] <= '9')
                cleaned = "_" + cleaned;

            // Collapse multiple underscores
            while (cleaned.Contains("__"))
                cleaned = cleaned.Replace("__", "_");

            return cleaned;
        }

        internal static string ToCamelCaseFieldName(string s)
        {
            if (string.IsNullOrWhiteSpace(s)) return s ?? string.Empty;
            var parts = s.Trim().Split(new[] { ' ', '-', '_' }, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 0) return string.Empty;
            var sb = new StringBuilder();
            for (int i = 0; i < parts.Length; i++)
            {
                var p = parts[i];
                sb.Append(i == 0 ? char.ToLower(p[0]) : char.ToUpper(p[0]));
                if (p.Length > 1) sb.Append(p, 1, p.Length - 1);
            }
            return sb.ToString();
        }

        internal static string DeriveFieldName(string fieldNameOverride, string name)
        {
            return !string.IsNullOrWhiteSpace(fieldNameOverride)
                ? fieldNameOverride.Trim()
                : ToCamelCaseFieldName(name);
        }

        // Marks a template that generates class-level members (UdonSynced vars, NetworkCallables).
        // The baker strips this line from rendered output and errors if the template is used more than once.
        private const string SectionSingleton = "//[SINGLETON]";

        // Splits rendered template output on //[KEY] markers.
        // Returns a dict keyed by section name (FIELDS, DISPATCH, METHODS, UPDATE, IMPORTS, ...).
        // Any //[KEY] marker is recognised, making the section system open-ended.
        // Templates with no markers have their entire content placed under "METHODS" (backwards-compat).
        private static Dictionary<string, string> SplitSections(string rendered)
        {
            var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (string.IsNullOrEmpty(rendered))
            {
                result["METHODS"] = string.Empty;
                return result;
            }

            var builders = new Dictionary<string, StringBuilder>(StringComparer.OrdinalIgnoreCase);
            // null = preamble before the first section marker; discarded (template header comments etc.)
            StringBuilder current = null;
            bool hasSections = false;

            foreach (var rawLine in rendered.Split('\n'))
            {
                var marker = rawLine.Trim();
                if (marker == SectionSingleton) continue; // stripped; detected separately via IsTemplateSingleton
                if (marker.Length > 4 && marker.StartsWith("//[") && marker.EndsWith("]"))
                {
                    var key = marker.Substring(3, marker.Length - 4);
                    if (!builders.ContainsKey(key))
                        builders[key] = new StringBuilder();
                    current = builders[key];
                    hasSections = true;
                    continue;
                }
                current?.AppendLine(rawLine.TrimEnd('\r'));
            }

            if (!hasSections)
            {
                result["METHODS"] = rendered;
                return result;
            }

            // TrimEnd preserves leading whitespace on each section's first line so
            // template indentation (e.g. 20-space dispatch cases, 8-space field decls) survives.
            foreach (var kvp in builders)
                result[kvp.Key] = kvp.Value.ToString().TrimEnd();
            return result;
        }

        // Checks the raw template text (before Scriban rendering) for the //[SINGLETON] marker.
        // Faster than checking rendered output and avoids any false positives from generated content.
        private static bool IsTemplateSingleton(ScribanTemplate tpl)
        {
            var text = tpl?.TemplateText;
            if (string.IsNullOrEmpty(text)) return false;
            foreach (var line in text.Split('\n'))
                if (line.Trim() == SectionSingleton) return true;
            return false;
        }

        // Prepends `indent` spaces to every non-empty line. Used to bring methods content
        // from template-file indentation (0) up to class-member indentation (8) before
        // the baker injects it into the main template at column 0.
        private static string IndentCode(string code, int spaces)
        {
            if (string.IsNullOrEmpty(code) || spaces <= 0) return code;
            var prefix = new string(' ', spaces);
            var lines = code.Split('\n');
            for (int i = 0; i < lines.Length; i++)
                if (lines[i].Length > 0)
                    lines[i] = prefix + lines[i];
            return string.Join("\n", lines);
        }

        // Builds the 'api' context object injected into every template render.
        // Provides canonical names for all main-template methods, events, fields, and state flags
        // so templates never hardcode strings that could silently break on rename.
        private static ScriptObject BuildApiContext()
        {
            var api = new ScriptObject();
            // callable methods on the main class
            api.SetValue("flash_button",              "_u_FlashButton",               true);
            api.SetValue("input_dispatch",            "_u_InputDispatch",             true);
            api.SetValue("sent_input",                "_u_SentInput",                 true);
            api.SetValue("get_number",                "_u_Get_NumberField",           true);
            api.SetValue("set_number",                "_u_Set_NumberField",           true);
            api.SetValue("add_digit",                 "_u_Add_DigitToNumberField",    true);
            api.SetValue("get_status",                "_u_Get_StatusField",           true);
            api.SetValue("set_status",                "_u_Set_StatusField",           true);
            api.SetValue("add_to_status",             "_u_AddTo_StatusField",         true);
            // NetworkCallable event names (use as string literals: "{{ api.ev_receive_input }}")
            api.SetValue("ev_receive_input",          "ReceiveInput",                 true);
            api.SetValue("ev_receive_digit",          "ReceiveDigit",                 true);
            api.SetValue("ev_receive_clear",          "ReceiveClear",                 true);
            api.SetValue("ev_sync_state",             "SyncCallState",                true);
            // UdonSynced field names
            api.SetValue("synced_number",             "_syncedNumberField",           true);
            api.SetValue("synced_status",             "_syncedStatusField",           true);
            // runtime state flags
            api.SetValue("flag_in_call",              "inCall",                       true);
            api.SetValue("flag_incoming_call",        "incomingCall",                 true);
            api.SetValue("flag_is_ringing",           "isRinging",                    true);
            api.SetValue("flag_dial_enabled",         "_dialEnabled",                 true);
            api.SetValue("number_value",              "_syncedNumberField",            true);
            api.SetValue("status_value",              "_syncedStatusField",            true);
            // screen index variables
            api.SetValue("idx_main_screen",           "mainScreenIndex",              true);
            api.SetValue("idx_call_screen",           "callscreenIndex",              true);
            api.SetValue("idx_maintenance_screen",    "maintenanceModeScreenIndex",   true);
            api.SetValue("idx_phonebook_screen",      "phonebookScreenIndex",         true);
            api.SetValue("idx_credits_screen",        "creditsScreenIndex",           true);
            // frame index variables
            api.SetValue("idx_idle_frame",            "idleFrameIndex",               true);
            api.SetValue("idx_dialing_frame",         "dialingFrameIndex",            true);
            api.SetValue("idx_incoming_frame",        "incomingFrameIndex",           true);
            api.SetValue("idx_in_call_frame",         "inCallFrameIndex",             true);
            api.SetValue("idx_call_ended_frame",      "callEndedFrameIndex",          true);
            api.SetValue("idx_maintenance_frame",     "maintenanceModeFrameIndex",    true);
            api.SetValue("idx_phonebook_frame",       "phonebookFrameIndex",          true);
            api.SetValue("idx_credits_frame",         "creditsFrameIndex",            true);
            // navigation state fields
            api.SetValue("field_pre_credits_screen",  "_preCreditsScreenIndex",       true);
            api.SetValue("field_pre_credits_frame",   "_preCreditsFrameIndex",        true);
            return api;
        }

        private static void TryGenerateInteractablesScript(
            OTTUIAtlasLayout layout,
            string defaultOutputFolderAssetPath,
            string baseName)
        {
            try
            {
                if (layout == null)
                    return;

                if (layout.mainScribanTemplate == null)
                {
                    Debug.LogWarning($"{LogTag} generateScript is enabled but mainScribanTemplate is not assigned.");
                    return;
                }

                // Script output folder from layout.mainScriptOutputFolder (DefaultAsset expected
                // to be a folder). Unset -> the atlas output folder.
                string scriptFolderAssetPath = defaultOutputFolderAssetPath;

                if (layout.mainScriptOutputFolder != null)
                {
                    var folderPath = AssetDatabase.GetAssetPath(layout.mainScriptOutputFolder);
                    if (!string.IsNullOrEmpty(folderPath))
                        scriptFolderAssetPath = GetFolderAssetPath(folderPath);
                }

                scriptFolderAssetPath = GetFolderAssetPath(scriptFolderAssetPath);

                if (string.IsNullOrWhiteSpace(scriptFolderAssetPath) || !scriptFolderAssetPath.StartsWith("Assets", StringComparison.OrdinalIgnoreCase))
                {
                    if (IsPackagesPath(scriptFolderAssetPath))
                        scriptFolderAssetPath = defaultOutputFolderAssetPath; // already redirected by caller
                    else
                    {
                        Debug.LogError($"{LogTag} Script output folder must be inside the project (Assets/...). Got: '{scriptFolderAssetPath}'");
                        return;
                    }
                }

                // Output filename + class name.
                var fileName = string.IsNullOrWhiteSpace(layout.mainScriptFileName) ? (baseName + ".cs") : layout.mainScriptFileName.Trim();
                if (!fileName.EndsWith(".cs", StringComparison.OrdinalIgnoreCase))
                    fileName += ".cs";

                var className = Path.GetFileNameWithoutExtension(fileName);
                var scriptNs  = ResolveScriptNamespace(layout);

                // Never produce a second generated controller: if a script with this class name
                // already exists in the project, bake over that file regardless of the configured
                // folder. Two UdonSharp scripts with the same class name do not compile.
                var owner = FindExistingScriptPath(className, scriptNs);
                if (!string.IsNullOrEmpty(owner))
                {
                    if (IsPackagesPath(owner))
                    {
                        Debug.LogError($"{LogTag} A script named '{className}.cs' already ships read-only at '{owner}'. Baking another copy into Assets/ would create a duplicate UdonSharp class; aborting script generation.");
                        return;
                    }
                    var ownerDir = Path.GetDirectoryName(owner)?.Replace('\\', '/');
                    if (!string.IsNullOrEmpty(ownerDir) && !string.Equals(ownerDir, scriptFolderAssetPath, StringComparison.OrdinalIgnoreCase))
                    {
                        Debug.LogWarning($"{LogTag} Generated controller already exists at '{owner}'; baking there instead of '{scriptFolderAssetPath}' so the project keeps a single '{className}' class. Move or delete that file first if you want to relocate it.");
                        scriptFolderAssetPath = ownerDir;
                    }
                }

                EnsureFolderExists(scriptFolderAssetPath);

                // Build partials by interactable type, split into three sections per template:
                //   Fields   -> [SerializeField] / [UdonSynced] declarations  -> partials.Fields.*
                //   Dispatch -> else-if cases for _u_InputDispatch             -> partials.Dispatch.*
                //   Methods  -> public/private method implementations           -> partials.Methods.*
                // Templates with no //[FIELDS]/[DISPATCH]/[METHODS] markers go entirely to Methods
                // (backward compatible with existing templates that have no section markers).
                var apiContext = BuildApiContext();
                var fieldsPartials        = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                var dispatchPartials      = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                var methodsPartials       = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                var updatePartials        = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                var importsPartials       = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                var editorRefreshPartials = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

                void AppendTo(Dictionary<string, string> dict, string key, string code)
                {
                    if (string.IsNullOrWhiteSpace(code)) return;
                    if (dict.TryGetValue(key, out var existing) && !string.IsNullOrWhiteSpace(existing))
                        dict[key] = existing + "\n\n" + code.TrimEnd();
                    else
                        dict[key] = code.TrimEnd();
                }

                void AddSectioned(string key, string code)
                {
                    if (string.IsNullOrWhiteSpace(code)) return;
                    var sections = SplitSections(code);
                    if (sections.TryGetValue("FIELDS",   out var f)) AppendTo(fieldsPartials,   key, f);
                    if (sections.TryGetValue("DISPATCH", out var d)) AppendTo(dispatchPartials, key, d);
                    if (sections.TryGetValue("METHODS",  out var m)) AppendTo(methodsPartials,  key, IndentCode(m, 8));
                    // //[UPDATE] content goes inside the authorized block in _u_UpdateLoop (16 spaces deep).
                    if (sections.TryGetValue("UPDATE",          out var u)) AppendTo(updatePartials,        key, IndentCode(u, 16));
                    if (sections.TryGetValue("IMPORTS",         out var i)) AppendTo(importsPartials,       key, i);
                    // //[EDITOR_REFRESH] content runs inside _u_EditorRefreshState() (12 spaces deep, inside method body).
                    if (sections.TryGetValue("EDITOR_REFRESH",  out var e)) AppendTo(editorRefreshPartials, key, IndentCode(e, 12));
                }

                // Tracks which singleton template paths have been seen -- errors if the same path appears twice.
                var seenSingletonTemplatePaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

                // Index field names the built-in templates reference through the 'api' context.
                // Disabling a screen/frame that provides one of these leaves the generated script
                // with dangling references -- warn loudly instead of failing with a compile error only.
                var apiIndexFieldNames = new HashSet<string>(StringComparer.Ordinal);
                foreach (var kv in apiContext)
                {
                    if (kv.Key.StartsWith("idx_", StringComparison.Ordinal) && kv.Value is string apiField && !string.IsNullOrEmpty(apiField))
                        apiIndexFieldNames.Add(apiField);
                }

                void WarnIfApiReferenced(string fieldName, string what)
                {
                    if (apiIndexFieldNames.Contains(fieldName))
                        Debug.LogWarning($"{LogTag} {what} provides the field '{fieldName}' which built-in templates reference; the generated script may not compile until it is re-enabled.");
                }

                if (layout.screens != null)
                {
                    int screenIdx = 0;
                    foreach (var s in layout.screens)
                    {
                        if (s == null) continue;

                        if (!IsScreenBakeable(s))
                        {
                            // Excluded from the bake: no index fields, no interactable partials, no index slot.
                            if (s.enabled)
                                Debug.LogWarning($"{LogTag} Screen '{s.name}' has no enabled frames and is excluded from the bake.");
                            WarnIfApiReferenced(DeriveFieldName(s.fieldName, s.name) + "ScreenIndex", $"Excluded screen '{s.name}'");
                            if (s.frames != null)
                                foreach (var fr in s.frames)
                                    if (fr != null)
                                        WarnIfApiReferenced(DeriveFieldName(fr.fieldName, fr.name) + "FrameIndex", $"Frame '{fr.name}' on excluded screen '{s.name}'");
                            continue;
                        }

                        // Render per-screen template (per-screen override or layout-level fallback).
                        var screenTpl = ResolveScreenTemplate(layout, s);
                        if (screenTpl != null)
                        {
                            var screenFieldName = DeriveFieldName(s.fieldName, s.name);
                            var framesMeta = new List<object>();
                            int frameIdx = 0;
                            for (int j = 0; j < (s.frames?.Count ?? 0); j++)
                            {
                                var frame = s.frames[j];
                                if (frame == null) continue;
                                if (!frame.enabled)
                                {
                                    WarnIfApiReferenced(DeriveFieldName(frame.fieldName, frame.name) + "FrameIndex", $"Disabled frame '{frame.name}' on screen '{s.name}'");
                                    continue;
                                }
                                var frameSO = new ScriptObject();
                                string frameFieldName = DeriveFieldName(frame.fieldName, frame.name);
                                frameSO.SetValue("name",       frame.name ?? "",  true);
                                frameSO.SetValue("field_name", frameFieldName,    true);
                                frameSO.SetValue("fieldName",  frameFieldName,    true);
                                frameSO.SetValue("index",      frameIdx,          true);
                                framesMeta.Add(frameSO);
                                frameIdx++;
                            }

                            if (TryRenderTemplate(screenTpl, s, out var screenCode, out var screenErr, new Dictionary<string, object>
                            {
                                { "layout",            layout           },
                                { "base_name",         baseName         },
                                { "baseName",          baseName         },
                                { "class_name",        className        },
                                { "className",         className        },
                                { "namespace",         scriptNs         },
                                { "screen_index",      screenIdx        },
                                { "screenIndex",       screenIdx        },
                                { "screen_field_name", screenFieldName  },
                                { "screenFieldName",   screenFieldName  },
                                { "frames_meta",       framesMeta       },
                                { "framesMeta",        framesMeta       },
                            }))
                            {
                                AddSectioned("Screen", screenCode);
                            }
                            else
                            {
                                Debug.LogError($"{LogTag} Failed to render screen template '{screenTpl.name}' for screen '{s.name}':\n{screenErr}");
                            }
                        }

                        screenIdx++;
                        if (s.interactables == null) continue;

                        foreach (var it in s.interactables)
                        {
                            if (it == null || !it.enabled) continue;

                            var tpl = ResolveInteractableTemplate(layout, it);
                            if (tpl == null) continue;

                            if (IsTemplateSingleton(tpl))
                            {
                                var tplPath = AssetDatabase.GetAssetPath(tpl);
                                if (!seenSingletonTemplatePaths.Add(tplPath))
                                {
                                    Debug.LogError($"{LogTag} Singleton template '{tpl.name}' is used by more than one interactable (duplicate: '{it.name}'). Only one interactable per canvas may use a singleton template. Skipping '{it.name}'.");
                                    continue;
                                }
                            }

                            var extra = new Dictionary<string, object>
                            {
                                { "screen_name", s.name },
                                { "screenName", s.name },
                                { "layout", layout },
                                { "base_name", baseName },
                                { "baseName", baseName },
                                { "class_name", className },
                                { "className", className },
                                { "namespace", scriptNs },
                                { "api", apiContext }
                            };

                            var modelSo = BuildInteractableTemplateModel(it, s.name, baseName, className, layout);

                            // Some templates use model.*; others use item.* / it.*. Provide both.
                            extra["item"] = modelSo;
                            extra["it"] = modelSo;

                            if (!TryRenderTemplate(tpl, modelSo, out var code, out var err, extra))
                            {
                                Debug.LogError($"{LogTag} Failed to render interactable template '{tpl.name}' for '{it.name}':\n{err}");
                                continue;
                            }

                            AddSectioned(it.type.ToString(), code);
                        }
                    }
                }

                // Derive sync mode / execution order from layout fields (with fallbacks).
                var scriptSync = !string.IsNullOrWhiteSpace(layout.syncMode)        ? layout.syncMode        : "Manual";
                var scriptExec = layout.executionOrder > 0 ? layout.executionOrder : 9999;

                // Render layout-level application template (once, after all screens/interactables).
                if (layout.applicationScribanTemplate != null)
                {
                    var appExtra = new Dictionary<string, object>
                    {
                        { "layout",     layout     },
                        { "base_name",  baseName   },
                        { "baseName",   baseName   },
                        { "class_name", className  },
                        { "className",  className  },
                        { "namespace",  scriptNs   },
                        { "api",        apiContext  },
                    };
                    if (TryRenderTemplate(layout.applicationScribanTemplate, layout, out var appCode, out var appErr, appExtra))
                        AddSectioned("Application", appCode);
                    else
                        Debug.LogError($"{LogTag} Failed to render application template '{layout.applicationScribanTemplate.name}':\n{appErr}");
                }

                // Render layout-level connection template (once, after application template).
                if (layout.connectionScribanTemplate != null)
                {
                    var connExtra = new Dictionary<string, object>
                    {
                        { "layout",     layout     },
                        { "base_name",  baseName   },
                        { "baseName",   baseName   },
                        { "class_name", className  },
                        { "className",  className  },
                        { "namespace",  scriptNs   },
                        { "api",        apiContext  },
                    };
                    if (TryRenderTemplate(layout.connectionScribanTemplate, layout, out var connCode, out var connErr, connExtra))
                        AddSectioned("Connection", connCode);
                    else
                        Debug.LogError($"{LogTag} Failed to render connection template '{layout.connectionScribanTemplate.name}':\n{connErr}");
                }

                // Generate _u_NavigateByMQTTState from frames with mqttState set.
                {
                    var navSb = new StringBuilder();
                    bool hasCases = false;
                    if (layout.screens != null)
                    {
                        foreach (var s in layout.screens)
                        {
                            if (!IsScreenBakeable(s) || s.frames == null) continue;
                            var screenFN = DeriveFieldName(s.fieldName, s.name);
                            foreach (var frame in s.frames)
                            {
                                if (frame == null || !frame.enabled || string.IsNullOrWhiteSpace(frame.mqttState)) continue;
                                var frameFN = DeriveFieldName(frame.fieldName, frame.name);
                                foreach (var rawState in frame.mqttState.Split(','))
                                {
                                    var st = rawState.Trim();
                                    if (string.IsNullOrEmpty(st)) continue;
                                    navSb.AppendLine($"        case \"{st}\": SetActiveByIndex({screenFN}ScreenIndex, {frameFN}FrameIndex); break;");
                                    hasCases = true;
                                }
                            }
                        }
                    }
                    if (hasCases)
                    {
                        var method = new StringBuilder();
                        method.AppendLine("private void _u_NavigateByMQTTState(string state)");
                        method.AppendLine("{");
                        method.AppendLine("    switch (state)");
                        method.AppendLine("    {");
                        method.Append(navSb);
                        method.AppendLine("    }");
                        method.AppendLine("}");
                        AppendTo(methodsPartials, "MQTTNav", IndentCode(method.ToString(), 8));
                    }
                }

                // Build nested partials ScriptObject: partials.Fields.*, partials.Dispatch.*, partials.Methods.*
                // null values (not empty string) so Scriban {{ if partials.X.Y != null }} guards work correctly.
                var partialKeys = new[] { "Screen", "Application", "Connection", "Button", "InputField", "OutputField", "ScrollVertical", "ScrollHorizontal", "Slider", "UrlInputField", "MQTTNav" };

                object GetPartial(Dictionary<string, string> dict, string key) =>
                    dict.TryGetValue(key, out var v) && !string.IsNullOrWhiteSpace(v) ? (object)v : null;

                ScriptObject BuildPartialSO(Dictionary<string, string> dict)
                {
                    var so = new ScriptObject();
                    foreach (var k in partialKeys)
                        so.SetValue(k, GetPartial(dict, k), true);
                    return so;
                }

                var partialsSO = new ScriptObject();
                partialsSO.SetValue("Fields",        BuildPartialSO(fieldsPartials),        true);
                partialsSO.SetValue("Dispatch",      BuildPartialSO(dispatchPartials),      true);
                partialsSO.SetValue("Methods",       BuildPartialSO(methodsPartials),       true);
                partialsSO.SetValue("Update",        BuildPartialSO(updatePartials),        true);
                partialsSO.SetValue("Imports",       BuildPartialSO(importsPartials),       true);
                partialsSO.SetValue("EditorRefresh", BuildPartialSO(editorRefreshPartials), true);

                var mainExtra = new Dictionary<string, object>
                {
                    { "class_name",  className  },
                    { "className",   className  },
                    { "namespace",       scriptNs   },
                    { "sync_mode",       scriptSync },
                    { "execution_order", scriptExec },
                    { "partials",        partialsSO },
                    { "layout",          layout     },
                    { "base_name",       baseName   },
                    { "baseName",        baseName   },
                    { "api",             apiContext  },
                };

                // Use layout as the primary model so templates can do model.screens etc.
                if (!TryRenderTemplate(layout.mainScribanTemplate, layout, out var mainCode, out var mainErr, mainExtra))
                {
                    Debug.LogError($"{LogTag} Failed to render main script template '{layout.mainScribanTemplate.name}':\n{mainErr}");
                    return;
                }

                if (string.IsNullOrWhiteSpace(mainCode))
                {
                    Debug.LogError($"{LogTag} Main script template rendered empty output.");
                    return;
                }

                var outAbsPath = Path.Combine(ToAbsolutePath(scriptFolderAssetPath), fileName).Replace('\\', '/');
                var outAssetPath = CombineAssetPath(scriptFolderAssetPath, fileName);

                var canonicalScriptGuid = NormalizeGuid(layout.canonicalScriptGuid);

                bool unchanged = File.Exists(outAbsPath) && File.ReadAllText(outAbsPath) == mainCode;
                File.WriteAllText(outAbsPath, mainCode, Encoding.UTF8);
                if (canonicalScriptGuid != null)
                    TryPinCanonicalControllerScriptGuid(outAbsPath, canonicalScriptGuid);
                AssetDatabase.ImportAsset(outAssetPath);
                bool newProgramAsset = EnsureControllerProgramAsset(outAssetPath, NormalizeGuid(layout.canonicalProgramAssetGuid));
                if (newProgramAsset && unchanged) CompileUdonSharp();

                Debug.Log($"{LogTag} Generated script: {outAssetPath}");
            }
            catch (Exception ex)
            {
                Debug.LogError($"{LogTag} Script generation failed:\n{ex}");
            }
        }

        // -------------------- Controller self-heal (fresh installs) --------------------

        /// <summary>Asset path of an existing MonoScript file named [className].cs whose class lives in
        /// [scriptNamespace] (or does not compile yet), or null. A Packages/ match wins over Assets/ matches.</summary>
        private static string FindExistingScriptPath(string className, string scriptNamespace)
        {
            if (string.IsNullOrWhiteSpace(className)) return null;

            var fileName = className + ".cs";
            string assetsMatch = null;
            foreach (var guid in AssetDatabase.FindAssets("t:MonoScript " + className))
            {
                var path = AssetDatabase.GUIDToAssetPath(guid);
                if (string.IsNullOrEmpty(path)) continue;
                if (!string.Equals(Path.GetFileName(path), fileName, StringComparison.OrdinalIgnoreCase)) continue;
                if (!File.Exists(ToAbsolutePath(path))) continue;
                var cls = AssetDatabase.LoadAssetAtPath<MonoScript>(path)?.GetClass();
                if (cls != null && !string.Equals(cls.Namespace ?? "", scriptNamespace ?? "", StringComparison.Ordinal)) continue;
                if (IsPackagesPath(path)) return path;
                if (assetsMatch == null) assetsMatch = path;
            }
            return assetsMatch;
        }

        /// <summary>
        /// When the generated controller script is created for the first time (no .meta yet)
        /// and the layout's canonical script GUID is unclaimed in this project, pre-write the
        /// .meta with that GUID so a shipping prefab's proxy component reference resolves.
        /// Must run after the .cs is written but BEFORE AssetDatabase.ImportAsset.
        /// </summary>
        private static void TryPinCanonicalControllerScriptGuid(string csAbsPath, string canonicalScriptGuid)
        {
            if (string.IsNullOrEmpty(canonicalScriptGuid))
                return;

            var metaAbsPath = csAbsPath + ".meta";
            if (File.Exists(metaAbsPath))
                return; // existing file keeps its GUID (e.g. the package source project)

            // GUIDToAssetPath can report stale entries for files deleted outside Unity -
            // only treat the GUID as taken when the mapped file actually exists.
            var owner = AssetDatabase.GUIDToAssetPath(canonicalScriptGuid);
            if (!string.IsNullOrEmpty(owner) && File.Exists(ToAbsolutePath(owner)))
            {
                Debug.LogWarning($"{LogTag} Canonical controller script GUID is already used by '{owner}'; " +
                                 "the generated script gets a fresh GUID and the shipping prefab will not auto-heal.");
                return;
            }

            File.WriteAllText(metaAbsPath,
                "fileFormatVersion: 2\n" +
                $"guid: {canonicalScriptGuid}\n" +
                "MonoImporter:\n" +
                "  externalObjects: {}\n" +
                "  serializedVersion: 2\n" +
                "  defaultReferences: []\n" +
                "  executionOrder: 0\n" +
                "  icon: {instanceID: 0}\n" +
                "  userData: \n" +
                "  assetBundleName: \n" +
                "  assetBundleVariant: \n",
                Encoding.UTF8);
            Debug.Log($"{LogTag} Pinned canonical GUID for generated {Path.GetFileName(csAbsPath)} (prefab self-heal).");
        }

        /// <summary>Script that an UdonSharpProgramAsset compiles, null when the asset has none or is of another type.</summary>
        private static MonoScript ProgramAssetSource(UnityEngine.Object asset, out bool isProgramAsset)
        {
            var type = asset != null ? asset.GetType() : null;
            isProgramAsset = type != null && type.FullName == "UdonSharp.UdonSharpProgramAsset";
            return isProgramAsset ? type.GetField("sourceCsScript")?.GetValue(asset) as MonoScript : null;
        }

        /// <summary>
        /// Ensures that an UdonSharpProgramAsset exists for the generated controller script. UdonSharp creates none for a
        /// script written via the filesystem, and a controller without one cannot be attached. An asset that already
        /// belongs to the script is kept wherever it is. A new one gets the layout's canonical program asset GUID when one
        /// is configured, so the programSource reference of a shipping prefab resolves.
        /// Must run AFTER the .cs has been imported (its GUID must be queryable).
        /// </summary>
        /// <returns>True when the script got a program asset that UdonSharp has not compiled it into yet.</returns>
        private static bool EnsureControllerProgramAsset(string csAssetPath, string canonicalProgramAssetGuid)
        {
            var csGuid = AssetDatabase.AssetPathToGUID(csAssetPath);
            var script = AssetDatabase.LoadAssetAtPath<MonoScript>(csAssetPath);
            if (string.IsNullOrEmpty(csGuid) || script == null)
            {
                Debug.LogWarning($"{LogTag} Could not resolve GUID of the generated script; skipping program asset creation.");
                return false;
            }

            var stem = csAssetPath.Substring(0, csAssetPath.Length - 3);
            var assetPath = stem + ".asset";
            bool nameTaken = File.Exists(ToAbsolutePath(assetPath));
            if (nameTaken)
            {
                var neighbour = AssetDatabase.LoadMainAssetAtPath(assetPath);
                var source = ProgramAssetSource(neighbour, out bool isProgramAsset);
                if (isProgramAsset && source == null)
                {
                    // Its script was deleted and is generated again under a new GUID.
                    var so = new SerializedObject(neighbour);
                    so.FindProperty("sourceCsScript").objectReferenceValue = script;
                    so.ApplyModifiedPropertiesWithoutUndo();
                    AssetDatabase.SaveAssetIfDirty(neighbour);
                    return true;
                }
                if (source == script) return false;
            }

            // UdonSharp allows one program asset per script, so one that was moved or created by hand counts as well.
            foreach (var guid in AssetDatabase.FindAssets("t:UdonSharpProgramAsset"))
                if (ProgramAssetSource(AssetDatabase.LoadMainAssetAtPath(AssetDatabase.GUIDToAssetPath(guid)), out _) == script)
                    return false;

            // Another asset can have the script's name, for example the layout itself.
            if (nameTaken) assetPath = AssetDatabase.GenerateUniqueAssetPath(stem + " Program.asset");
            var assetAbsPath = ToAbsolutePath(assetPath);

            File.WriteAllText(assetAbsPath,
                "%YAML 1.1\n" +
                "%TAG !u! tag:unity3d.com,2011:\n" +
                "--- !u!114 &11400000\n" +
                "MonoBehaviour:\n" +
                "  m_ObjectHideFlags: 0\n" +
                "  m_CorrespondingSourceObject: {fileID: 0}\n" +
                "  m_PrefabInstance: {fileID: 0}\n" +
                "  m_PrefabAsset: {fileID: 0}\n" +
                "  m_GameObject: {fileID: 0}\n" +
                "  m_Enabled: 1\n" +
                "  m_EditorHideFlags: 0\n" +
                $"  m_Script: {{fileID: 11500000, guid: {UDONSHARP_PROGRAM_ASSET_SCRIPT_GUID}, type: 3}}\n" +
                $"  m_Name: {Path.GetFileNameWithoutExtension(assetPath)}\n" +
                "  m_EditorClassIdentifier:\n" +
                "  serializedUdonProgramAsset: {fileID: 0}\n" +
                "  udonAssembly:\n" +
                "  assemblyError:\n" +
                $"  sourceCsScript: {{fileID: 11500000, guid: {csGuid}, type: 3}}\n" +
                "  scriptVersion: 2\n" +
                "  compiledVersion: 2\n" +
                "  behaviourSyncMode: 4\n" +
                "  hasInteractEvent: 0\n" +
                "  scriptID: 0\n" +
                "  serializationData:\n" +
                "    SerializedFormat: 2\n" +
                "    SerializedBytes:\n" +
                "    ReferencedUnityObjects: []\n" +
                "    SerializedBytesString:\n" +
                "    Prefab: {fileID: 0}\n" +
                "    PrefabModificationsReferencedUnityObjects: []\n" +
                "    PrefabModifications: []\n" +
                "    SerializationNodes: []\n",
                Encoding.UTF8);

            if (!string.IsNullOrEmpty(canonicalProgramAssetGuid))
            {
                var assetOwner = AssetDatabase.GUIDToAssetPath(canonicalProgramAssetGuid);
                if (!string.IsNullOrEmpty(assetOwner) && !File.Exists(ToAbsolutePath(assetOwner)))
                    assetOwner = null; // stale mapping to a file deleted outside Unity
                if (string.IsNullOrEmpty(assetOwner))
                {
                    File.WriteAllText(assetAbsPath + ".meta",
                        "fileFormatVersion: 2\n" +
                        $"guid: {canonicalProgramAssetGuid}\n" +
                        "NativeFormatImporter:\n" +
                        "  externalObjects: {}\n" +
                        "  mainObjectFileID: 11400000\n" +
                        "  userData: \n" +
                        "  assetBundleName: \n" +
                        "  assetBundleVariant: \n",
                        Encoding.UTF8);
                }
                else
                {
                    Debug.LogWarning($"{LogTag} Canonical controller program asset GUID is already used by '{assetOwner}'; " +
                                     "the new program asset gets a fresh GUID and the shipping prefab will not auto-heal.");
                }
            }

            AssetDatabase.ImportAsset(assetPath);
            Debug.Log($"{LogTag} Created UdonSharp program asset: {assetPath}");
            return true;
        }

        /// <summary>
        /// Compiles the U# scripts. UdonSharp does this by itself for a script that changed, but not when only its program
        /// asset is new, and a controller with an empty program does nothing in play mode.
        /// </summary>
        private static void CompileUdonSharp()
        {
            var compile = AppDomain.CurrentDomain.GetAssemblies()
                .Select(a => a.GetType("UdonSharp.Compiler.UdonSharpCompilerV1", throwOnError: false))
                .FirstOrDefault(t => t != null)?.GetMethod("CompileSync");
            if (compile != null) compile.Invoke(null, new object[compile.GetParameters().Length]);
            else Debug.LogWarning($"{LogTag} Could not start the UdonSharp compiler. Select the program asset of the controller and compile all programs there.");
        }

        // -------------------- Helpers --------------------

        /// <summary>
        /// True when a screen takes part in baking and canvas builds: enabled with at least one
        /// enabled frame. A screen without enabled frames must not claim an index slot -- its empty
        /// _screenFrameOffsets entry would alias the next screen's UV rects at runtime. The canvas
        /// builder uses the same predicate so script indices and runtime arrays stay in lockstep.
        /// </summary>
        internal static bool IsScreenBakeable(OTTUIAtlasLayout.Screen s)
        {
            if (s == null || !s.enabled) return false;
            if (s.frames != null)
            {
                foreach (var f in s.frames)
                    if (f != null && f.enabled) return true;
            }
            return false;
        }

        private static IEnumerable<OTTUIAtlasLayout.Frame> EnumerateFrames(OTTUIAtlasLayout.Screen screen)
        {
            if (screen == null)
                yield break;

            if (screen.frames != null && screen.frames.Count > 0)
            {
                foreach (var f in screen.frames)
                {
                    if (f != null && !f.enabled) continue; // disabled frames are excluded from baking
                    yield return f;
                }
            }
        }

        /// <summary>
        /// Accepts either a folder or a file path (asset or absolute) and returns a folder asset path (Assets/...).
        /// This fixes cases where code accidentally does Path.Combine(file.cs, "Generated.cs"), yielding invalid AssetDatabase paths.
        /// </summary>
        private static string GetFolderAssetPath(string folderOrFilePath)
        {
            if (string.IsNullOrEmpty(folderOrFilePath)) return folderOrFilePath;

            var assetPath = ToAssetDatabasePath(folderOrFilePath);

            // If it's already a folder, good.
            if (AssetDatabase.IsValidFolder(assetPath))
                return assetPath;

            // If it's a file inside Assets, use its directory.
            if (assetPath.StartsWith("Assets/", StringComparison.OrdinalIgnoreCase))
            {
                var dir = Path.GetDirectoryName(assetPath)?.Replace('\\', '/');
                if (!string.IsNullOrEmpty(dir))
                    return dir;
            }

            // Last resort: if user passed absolute, convert to asset and try again.
            var abs = folderOrFilePath.Replace('\\', '/');
            if (Path.IsPathRooted(abs))
            {
                var absAsset = ToAssetDatabasePath(abs);
                if (AssetDatabase.IsValidFolder(absAsset))
                    return absAsset;

                var dir = Path.GetDirectoryName(absAsset)?.Replace('\\', '/');
                if (!string.IsNullOrEmpty(dir))
                    return dir;
            }

            return assetPath.Replace('\\', '/');
        }

        private static string ToAssetDatabasePath(string pathOrAssetPath)
        {
            if (string.IsNullOrEmpty(pathOrAssetPath)) return pathOrAssetPath;

            // Already an asset path
            if (pathOrAssetPath.StartsWith("Assets/", StringComparison.OrdinalIgnoreCase) || pathOrAssetPath.Equals("Assets", StringComparison.OrdinalIgnoreCase))
                return pathOrAssetPath.Replace('\\', '/');

            // Convert absolute ".../<Project>/Assets/..." -> "Assets/..."
            var abs = pathOrAssetPath.Replace('\\', '/');
            var data = Application.dataPath.Replace('\\', '/'); // ".../<Project>/Assets"
            if (abs.StartsWith(data, StringComparison.OrdinalIgnoreCase))
            {
                var rel = "Assets" + abs.Substring(data.Length);
                return rel.Replace('\\', '/');
            }

            // Fallback: try to locate "/Assets/" in the string
            var idx = abs.IndexOf("/Assets/", StringComparison.OrdinalIgnoreCase);
            if (idx >= 0)
                return abs.Substring(idx + 1).Replace('\\', '/'); // drop leading '/'

            return pathOrAssetPath.Replace('\\', '/');
        }

        private static void MakeTextureReadable(Texture2D tex)
        {
            if (!tex) return;
            var path = AssetDatabase.GetAssetPath(tex);
            var imp = AssetImporter.GetAtPath(path) as TextureImporter;
            if (imp != null && !imp.isReadable)
            {
                imp.isReadable = true;
                imp.SaveAndReimport();
            }
        }

        private static void BlitOpaque(Texture2D dst, Texture2D src, RectInt r)
        {
            // Clamp destination rect to atlas bounds so SetPixels32 never writes out of range.
            int x0 = Mathf.Max(0, r.x);
            int y0 = Mathf.Max(0, r.y);
            int x1 = Mathf.Min(r.x + r.width,  dst.width);
            int y1 = Mathf.Min(r.y + r.height, dst.height);
            int clampedW = x1 - x0;
            int clampedH = y1 - y0;
            if (clampedW <= 0 || clampedH <= 0) return;

            var sp = src.GetPixels32();
            var outPx = new Color32[clampedW * clampedH];

            int sw = src.width;
            int sh = src.height;

            for (int y = 0; y < clampedH; y++)
            {
                int ry = (y0 - r.y) + y;
                int sy = Mathf.Clamp(Mathf.FloorToInt((ry / (float)r.height) * sh), 0, sh - 1);

                for (int x = 0; x < clampedW; x++)
                {
                    int rx = (x0 - r.x) + x;
                    int sx = Mathf.Clamp(Mathf.FloorToInt((rx / (float)r.width) * sw), 0, sw - 1);
                    outPx[x + y * clampedW] = sp[sx + sy * sw];
                }
            }

            dst.SetPixels32(x0, y0, clampedW, clampedH, outPx);
        }
        private static void FillAlphaOver(Texture2D dst, RectInt r, Color color, bool preserveAlpha = false)
        {
            if (dst == null) return;
            if (r.width <= 0 || r.height <= 0) return;

            var s = (Color32)color;
            if (s.a == 0) return;

            var dstPx = dst.GetPixels32();

            if (preserveAlpha)
            {
                float sa = s.a / 255f;
                float sr = s.r / 255f;
                float sg = s.g / 255f;
                float sb = s.b / 255f;

                for (int y = 0; y < r.height; y++)
                {
                    int dy = r.y + y;
                    if (dy < 0 || dy >= dst.height) continue;
                    int row = dy * dst.width;
                    for (int x = 0; x < r.width; x++)
                    {
                        int dx = r.x + x;
                        if (dx < 0 || dx >= dst.width) continue;
                        int di = dx + row;
                        var d = dstPx[di];
                        if (d.a == 0) continue;

                        float da = d.a / 255f;
                        float oa = sa + da * (1f - sa);
                        if (oa <= 0f) continue;

                        dstPx[di] = new Color32(
                            (byte)((sr * sa + (d.r / 255f) * da * (1f - sa)) / oa * 255f),
                            (byte)((sg * sa + (d.g / 255f) * da * (1f - sa)) / oa * 255f),
                            (byte)((sb * sa + (d.b / 255f) * da * (1f - sa)) / oa * 255f),
                            d.a
                        );
                    }
                }

                dst.SetPixels32(dstPx);
                return;
            }

            // Fast path for opaque fills.
            if (s.a == 255)
            {
                for (int y = 0; y < r.height; y++)
                {
                    int dy = r.y + y;
                    if (dy < 0 || dy >= dst.height) continue;

                    int row = dy * dst.width;
                    for (int x = 0; x < r.width; x++)
                    {
                        int dx = r.x + x;
                        if (dx < 0 || dx >= dst.width) continue;

                        dstPx[dx + row] = s;
                    }
                }

                dst.SetPixels32(dstPx);
                return;
            }

            float sa2 = s.a / 255f;
            float sr2 = s.r / 255f;
            float sg2 = s.g / 255f;
            float sb2 = s.b / 255f;

            for (int y = 0; y < r.height; y++)
            {
                int dy = r.y + y;
                if (dy < 0 || dy >= dst.height) continue;

                int row = dy * dst.width;
                for (int x = 0; x < r.width; x++)
                {
                    int dx = r.x + x;
                    if (dx < 0 || dx >= dst.width) continue;

                    int di = dx + row;
                    var d = dstPx[di];

                    float da = d.a / 255f;
                    float oa = sa2 + da * (1f - sa2);

                    if (oa <= 0f)
                    {
                        dstPx[di] = new Color32(0, 0, 0, 0);
                        continue;
                    }

                    float dr = d.r / 255f;
                    float dg = d.g / 255f;
                    float db = d.b / 255f;

                    dstPx[di] = new Color32(
                        (byte)((sr2 * sa2 + dr * da * (1f - sa2)) / oa * 255f),
                        (byte)((sg2 * sa2 + dg * da * (1f - sa2)) / oa * 255f),
                        (byte)((sb2 * sa2 + db * da * (1f - sa2)) / oa * 255f),
                        (byte)(oa * 255f)
                    );
                }
            }

            dst.SetPixels32(dstPx);
        }

        private static float ComputeGradientT(int x, int y, int w, int h, OTTUIAtlasLayout.Layer.GradientDirection dir)
        {
            float nx = w > 1 ? x / (float)(w - 1) : 0f;
            // Texture y=0 is the bottom row; flip so ny=0 means top (matching the preview/GUI convention).
            float ny = h > 1 ? 1f - y / (float)(h - 1) : 0f;
            return GradientT(nx, ny, dir);
        }

        /// <summary>Position in the gradient at a point of the rect: x from the left, y from the top, both 0 to 1.</summary>
        private static float GradientT(float nx, float ny, OTTUIAtlasLayout.Layer.GradientDirection dir)
        {
            switch (dir)
            {
                case OTTUIAtlasLayout.Layer.GradientDirection.Horizontal:   return nx;
                case OTTUIAtlasLayout.Layer.GradientDirection.Vertical:     return ny;
                case OTTUIAtlasLayout.Layer.GradientDirection.DiagonalTLBR: return (nx + ny) * 0.5f;
                case OTTUIAtlasLayout.Layer.GradientDirection.DiagonalBLTR: return (nx + (1f - ny)) * 0.5f;
                case OTTUIAtlasLayout.Layer.GradientDirection.Radial:
                    float cx = nx - 0.5f, cy = ny - 0.5f;
                    return Mathf.Clamp01(Mathf.Sqrt(cx * cx + cy * cy) * 2f);
                default: return nx;
            }
        }

        private static void FillGradientAlphaOver(Texture2D dst, RectInt r, Gradient gradient, OTTUIAtlasLayout.Layer.GradientDirection direction, bool preserveAlpha = false)
        {
            if (dst == null || gradient == null) return;
            if (r.width <= 0 || r.height <= 0) return;

            var dstPx = dst.GetPixels32();

            for (int y = 0; y < r.height; y++)
            {
                int dy = r.y + y;
                if (dy < 0 || dy >= dst.height) continue;
                int row = dy * dst.width;

                for (int x = 0; x < r.width; x++)
                {
                    int dx = r.x + x;
                    if (dx < 0 || dx >= dst.width) continue;

                    float t = ComputeGradientT(x, y, r.width, r.height, direction);
                    Color sc = gradient.Evaluate(t);

                    float sa = sc.a;
                    if (sa <= 0f) continue;

                    int di = dx + row;
                    var d = dstPx[di];

                    if (preserveAlpha)
                    {
                        if (d.a == 0) continue;

                        float da = d.a / 255f;
                        float oa = sa + da * (1f - sa);
                        if (oa <= 0f) continue;

                        dstPx[di] = new Color32(
                            (byte)((sc.r * sa + (d.r / 255f) * da * (1f - sa)) / oa * 255f),
                            (byte)((sc.g * sa + (d.g / 255f) * da * (1f - sa)) / oa * 255f),
                            (byte)((sc.b * sa + (d.b / 255f) * da * (1f - sa)) / oa * 255f),
                            d.a
                        );
                        continue;
                    }

                    if (sa >= 1f)
                    {
                        dstPx[di] = (Color32)sc;
                        continue;
                    }

                    float da2 = d.a / 255f;
                    float oa2 = sa + da2 * (1f - sa);

                    if (oa2 <= 0f) { dstPx[di] = new Color32(0, 0, 0, 0); continue; }

                    dstPx[di] = new Color32(
                        (byte)((sc.r * sa + (d.r / 255f) * da2 * (1f - sa)) / oa2 * 255f),
                        (byte)((sc.g * sa + (d.g / 255f) * da2 * (1f - sa)) / oa2 * 255f),
                        (byte)((sc.b * sa + (d.b / 255f) * da2 * (1f - sa)) / oa2 * 255f),
                        (byte)(oa2 * 255f)
                    );
                }
            }

            dst.SetPixels32(dstPx);
        }

        /// <summary>How far a rect sticks out of its own place on each side when it is turned around its center.</summary>
        private static Vector2Int TurnedMargin(int width, int height, float cos, float sin)
        {
            float w = Mathf.Abs(cos) * width + Mathf.Abs(sin) * height, h = Mathf.Abs(sin) * width + Mathf.Abs(cos) * height;
            return new Vector2Int(Mathf.Max(0, Mathf.CeilToInt((w - width) * 0.5f)), Mathf.Max(0, Mathf.CeilToInt((h - height) * 0.5f)));
        }

        /// <summary>
        /// Fills the rect with a color or gradient, turned clockwise around the center of the rect. The slanted edges are
        /// smoothed over one pixel.
        /// </summary>
        private static void FillRotatedAlphaOver(Texture2D dst, RectInt r, float rotationDeg, Color color, Gradient gradient,
                                                 OTTUIAtlasLayout.Layer.GradientDirection direction, bool preserveAlpha)
        {
            if (dst == null || r.width <= 0 || r.height <= 0) return;

            var dstPx = dst.GetPixels32();
            float cosA = Mathf.Cos(rotationDeg * Mathf.Deg2Rad), sinA = Mathf.Sin(rotationDeg * Mathf.Deg2Rad);
            float halfW = r.width * 0.5f, halfH = r.height * 0.5f;

            var outside = TurnedMargin(r.width, r.height, cosA, sinA);
            for (int y = Mathf.Max(-outside.y, -r.y); y < r.height + outside.y && r.y + y < dst.height; y++)
            {
                for (int x = Mathf.Max(-outside.x, -r.x); x < r.width + outside.x && r.x + x < dst.width; x++)
                {
                    // The pixel's place in the unturned rect, from its center, y up.
                    float px = x + 0.5f - halfW, py = y + 0.5f - halfH;
                    float ux = cosA * px - sinA * py;
                    float uy = sinA * px + cosA * py;

                    float coverage = Mathf.Clamp01(halfW - Mathf.Abs(ux) + 0.5f) * Mathf.Clamp01(halfH - Mathf.Abs(uy) + 0.5f);
                    if (coverage <= 0f) continue;

                    Color s = gradient != null
                        ? gradient.Evaluate(GradientT(Mathf.Clamp01(ux / r.width + 0.5f), Mathf.Clamp01(0.5f - uy / r.height), direction))
                        : color;
                    float sa = s.a * coverage;
                    if (sa <= 0f) continue;

                    int di = r.x + x + (r.y + y) * dst.width;
                    Color d = dstPx[di];
                    if (preserveAlpha && d.a <= 0f) continue;

                    float oa = sa + d.a * (1f - sa);
                    Color o = (s * sa + d * (d.a * (1f - sa))) / oa;
                    o.a = preserveAlpha ? d.a : oa;
                    dstPx[di] = o;
                }
            }

            dst.SetPixels32(dstPx);
        }

        private static void BlitAlphaOver(Texture2D dst, Texture2D src, RectInt r, RectInt? clip = null, bool preserveAlpha = false)
        {
            var readable = EnsureReadableTexture(src, out bool createdCopy);
            try
            {
                var dstPx = dst.GetPixels32();
                var srcPx = readable.GetPixels32();

                int sw = readable.width;
                int sh = readable.height;

                for (int y = 0; y < r.height; y++)
                {
                    int dy = r.y + y;
                    if (dy < 0 || dy >= dst.height) continue;

                    int sy = Mathf.FloorToInt((y / (float)r.height) * sh);
                    sy = Mathf.Clamp(sy, 0, sh - 1);

                    for (int x = 0; x < r.width; x++)
                    {
                        int dx = r.x + x;
                        if (dx < 0 || dx >= dst.width) continue;
                        if (clip.HasValue) { var c = clip.Value; if (dx < c.xMin || dx >= c.xMax || dy < c.yMin || dy >= c.yMax) continue; }

                        int sx = Mathf.FloorToInt((x / (float)r.width) * sw);
                        sx = Mathf.Clamp(sx, 0, sw - 1);

                        var s = srcPx[sx + sy * sw];
                        if (s.a == 0) continue;

                        int di = dx + dy * dst.width;
                        var d = dstPx[di];

                        if (preserveAlpha && d.a == 0) continue;

                        float sa = s.a / 255f;
                        float da = d.a / 255f;
                        float oa = sa + da * (1f - sa);

                        if (oa <= 0f)
                        {
                            dstPx[di] = new Color32(0, 0, 0, 0);
                            continue;
                        }

                        float sr = s.r / 255f;
                        float sg = s.g / 255f;
                        float sb = s.b / 255f;

                        float dr = d.r / 255f;
                        float dg = d.g / 255f;
                        float db = d.b / 255f;

                        dstPx[di] = new Color32(
                            (byte)((sr * sa + dr * da * (1f - sa)) / oa * 255f),
                            (byte)((sg * sa + dg * da * (1f - sa)) / oa * 255f),
                            (byte)((sb * sa + db * da * (1f - sa)) / oa * 255f),
                            preserveAlpha ? d.a : (byte)(oa * 255f)
                        );
                    }
                }

                dst.SetPixels32(dstPx);
            }
            finally
            {
                if (createdCopy && readable != null)
                    UnityEngine.Object.DestroyImmediate(readable);
            }
        }

        

        /// <summary>
        /// Alpha-blend src into dst, sampling only a portion of src defined by uv (normalized 0-1) and scaling to dstRect.
        /// </summary>
        private static void BlitAlphaOver(Texture2D dst, Texture2D src, RectInt dstRect, Rect uv, RectInt? clip = null, bool preserveAlpha = false)
        {
            if (dst == null || src == null) return;
            if (dstRect.width <= 0 || dstRect.height <= 0) return;

			// Textures coming from spritesheets are often not Read/Write enabled. We still want to bake them,
			// so we create a readable CPU copy via a temporary RenderTexture when needed.
			var readable = EnsureReadableTexture(src, out bool createdCopy);
			try
			{

            // Clamp uv to safe range.
            uv.x = Mathf.Clamp01(uv.x);
            uv.y = Mathf.Clamp01(uv.y);
            uv.width = Mathf.Clamp01(uv.width);
            uv.height = Mathf.Clamp01(uv.height);

			int srcW = readable.width;
			int srcH = readable.height;

            int sx0 = Mathf.Clamp(Mathf.RoundToInt(uv.x * srcW), 0, srcW - 1);
            int sy0 = Mathf.Clamp(Mathf.RoundToInt(uv.y * srcH), 0, srcH - 1);
            int sw = Mathf.Clamp(Mathf.RoundToInt(uv.width * srcW), 1, srcW - sx0);
            int sh = Mathf.Clamp(Mathf.RoundToInt(uv.height * srcH), 1, srcH - sy0);

			var dstPx = dst.GetPixels32();
			var srcPx = readable.GetPixels32();

            int dstW = dst.width;
            int dstH = dst.height;

            for (int y = 0; y < dstRect.height; y++)
            {
                int dstY = dstRect.y + y;
                if (dstY < 0 || dstY >= dstH) continue;

                // Nearest sampling in sprite region.
                int srcY = sy0 + (y * sh) / dstRect.height;
                srcY = Mathf.Clamp(srcY, sy0, sy0 + sh - 1);

                for (int x = 0; x < dstRect.width; x++)
                {
                    int dstX = dstRect.x + x;
                    if (dstX < 0 || dstX >= dstW) continue;
                    if (clip.HasValue) { var c = clip.Value; if (dstX < c.xMin || dstX >= c.xMax || dstY < c.yMin || dstY >= c.yMax) continue; }

                    int srcX = sx0 + (x * sw) / dstRect.width;
                    srcX = Mathf.Clamp(srcX, sx0, sx0 + sw - 1);

                    var s = srcPx[srcY * srcW + srcX];
                    float a = s.a / 255f;
                    if (a <= 0.001f) continue;

                    int di = dstY * dstW + dstX;
                    var d = dstPx[di];

                    if (preserveAlpha && d.a == 0) continue;

                    byte r = (byte)Mathf.Clamp(Mathf.RoundToInt(s.r * a + d.r * (1f - a)), 0, 255);
                    byte g = (byte)Mathf.Clamp(Mathf.RoundToInt(s.g * a + d.g * (1f - a)), 0, 255);
                    byte b = (byte)Mathf.Clamp(Mathf.RoundToInt(s.b * a + d.b * (1f - a)), 0, 255);
                    byte oa = preserveAlpha ? d.a : (byte)Mathf.Clamp(Mathf.RoundToInt(255f * (a + (d.a / 255f) * (1f - a))), 0, 255);

                    dstPx[di] = new Color32(r, g, b, oa);
                }
            }

			dst.SetPixels32(dstPx);
			}
			finally
			{
				if (createdCopy && readable != null)
					UnityEngine.Object.DestroyImmediate(readable);
			}
        }

        // Tinted overload for plain textures (multiply-blend tint over source pixels before alpha-compositing).
        private static void BlitAlphaOver(Texture2D dst, Texture2D src, RectInt r, Color tint, RectInt? clip = null, bool preserveAlpha = false)
        {
            if (tint == Color.white) { BlitAlphaOver(dst, src, r, clip, preserveAlpha); return; }

            var readable = EnsureReadableTexture(src, out bool createdCopy);
            try
            {
                var dstPx = dst.GetPixels32();
                var srcPx = readable.GetPixels32();

                int sw = readable.width;
                int sh = readable.height;

                for (int y = 0; y < r.height; y++)
                {
                    int dy = r.y + y;
                    if (dy < 0 || dy >= dst.height) continue;

                    int sy = Mathf.Clamp(Mathf.FloorToInt((y / (float)r.height) * sh), 0, sh - 1);

                    for (int x = 0; x < r.width; x++)
                    {
                        int dx = r.x + x;
                        if (dx < 0 || dx >= dst.width) continue;
                        if (clip.HasValue) { var c = clip.Value; if (dx < c.xMin || dx >= c.xMax || dy < c.yMin || dy >= c.yMax) continue; }

                        int sx = Mathf.Clamp(Mathf.FloorToInt((x / (float)r.width) * sw), 0, sw - 1);

                        var s = srcPx[sx + sy * sw];
                        float sr = (s.r / 255f) * tint.r;
                        float sg = (s.g / 255f) * tint.g;
                        float sb = (s.b / 255f) * tint.b;
                        float sa = (s.a / 255f) * tint.a;
                        if (sa <= 0f) continue;

                        int di = dx + dy * dst.width;
                        var d = dstPx[di];

                        if (preserveAlpha && d.a == 0) continue;

                        float da = d.a / 255f;
                        float oa = sa + da * (1f - sa);
                        if (oa <= 0f) { dstPx[di] = new Color32(0, 0, 0, 0); continue; }

                        float dr = d.r / 255f;
                        float dg = d.g / 255f;
                        float db = d.b / 255f;

                        dstPx[di] = new Color32(
                            (byte)((sr * sa + dr * da * (1f - sa)) / oa * 255f),
                            (byte)((sg * sa + dg * da * (1f - sa)) / oa * 255f),
                            (byte)((sb * sa + db * da * (1f - sa)) / oa * 255f),
                            preserveAlpha ? d.a : (byte)(oa * 255f)
                        );
                    }
                }

                dst.SetPixels32(dstPx);
            }
            finally
            {
                if (createdCopy && readable != null)
                    UnityEngine.Object.DestroyImmediate(readable);
            }
        }

        // Gradient-tinted overload for plain textures.
        private static void BlitAlphaOver(Texture2D dst, Texture2D src, RectInt r, Gradient tintGradient, OTTUIAtlasLayout.Layer.GradientDirection tintDir, RectInt? clip = null, bool preserveAlpha = false)
        {
            var readable = EnsureReadableTexture(src, out bool createdCopy);
            try
            {
                var dstPx = dst.GetPixels32();
                var srcPx = readable.GetPixels32();
                int sw = readable.width;
                int sh = readable.height;

                for (int y = 0; y < r.height; y++)
                {
                    int dy = r.y + y;
                    if (dy < 0 || dy >= dst.height) continue;
                    int sy = Mathf.Clamp(Mathf.FloorToInt((y / (float)r.height) * sh), 0, sh - 1);

                    for (int x = 0; x < r.width; x++)
                    {
                        int dx = r.x + x;
                        if (dx < 0 || dx >= dst.width) continue;
                        if (clip.HasValue) { var c = clip.Value; if (dx < c.xMin || dx >= c.xMax || dy < c.yMin || dy >= c.yMax) continue; }

                        int sx = Mathf.Clamp(Mathf.FloorToInt((x / (float)r.width) * sw), 0, sw - 1);
                        var s = srcPx[sx + sy * sw];

                        Color tint = tintGradient.Evaluate(ComputeGradientT(x, y, r.width, r.height, tintDir));
                        float sr = (s.r / 255f) * tint.r;
                        float sg = (s.g / 255f) * tint.g;
                        float sb = (s.b / 255f) * tint.b;
                        float sa = (s.a / 255f) * tint.a;
                        if (sa <= 0f) continue;

                        int di = dx + dy * dst.width;
                        var d = dstPx[di];

                        if (preserveAlpha && d.a == 0) continue;

                        float da = d.a / 255f;
                        float oa = sa + da * (1f - sa);
                        if (oa <= 0f) { dstPx[di] = new Color32(0, 0, 0, 0); continue; }

                        float dr = d.r / 255f;
                        float dg = d.g / 255f;
                        float db = d.b / 255f;

                        dstPx[di] = new Color32(
                            (byte)((sr * sa + dr * da * (1f - sa)) / oa * 255f),
                            (byte)((sg * sa + dg * da * (1f - sa)) / oa * 255f),
                            (byte)((sb * sa + db * da * (1f - sa)) / oa * 255f),
                            preserveAlpha ? d.a : (byte)(oa * 255f)
                        );
                    }
                }

                dst.SetPixels32(dstPx);
            }
            finally
            {
                if (createdCopy && readable != null)
                    UnityEngine.Object.DestroyImmediate(readable);
            }
        }

        // Tinted overload for sprites (UV-sampled, multiply-blend tint before alpha-compositing).
        private static void BlitAlphaOver(Texture2D dst, Texture2D src, RectInt dstRect, Rect uv, Color tint, RectInt? clip = null, bool preserveAlpha = false)
        {
            if (tint == Color.white) { BlitAlphaOver(dst, src, dstRect, uv, clip, preserveAlpha); return; }
            if (dst == null || src == null) return;
            if (dstRect.width <= 0 || dstRect.height <= 0) return;

            var readable = EnsureReadableTexture(src, out bool createdCopy);
            try
            {
                uv.x = Mathf.Clamp01(uv.x);
                uv.y = Mathf.Clamp01(uv.y);
                uv.width = Mathf.Clamp01(uv.width);
                uv.height = Mathf.Clamp01(uv.height);

                int srcW = readable.width;
                int srcH = readable.height;

                int sx0 = Mathf.Clamp(Mathf.RoundToInt(uv.x * srcW), 0, srcW - 1);
                int sy0 = Mathf.Clamp(Mathf.RoundToInt(uv.y * srcH), 0, srcH - 1);
                int sw  = Mathf.Clamp(Mathf.RoundToInt(uv.width  * srcW), 1, srcW - sx0);
                int sh  = Mathf.Clamp(Mathf.RoundToInt(uv.height * srcH), 1, srcH - sy0);

                var dstPx = dst.GetPixels32();
                var srcPx = readable.GetPixels32();
                int dstW  = dst.width;
                int dstH  = dst.height;

                for (int y = 0; y < dstRect.height; y++)
                {
                    int dstY = dstRect.y + y;
                    if (dstY < 0 || dstY >= dstH) continue;

                    int srcY = Mathf.Clamp(sy0 + (y * sh) / dstRect.height, sy0, sy0 + sh - 1);

                    for (int x = 0; x < dstRect.width; x++)
                    {
                        int dstX = dstRect.x + x;
                        if (dstX < 0 || dstX >= dstW) continue;
                        if (clip.HasValue) { var c = clip.Value; if (dstX < c.xMin || dstX >= c.xMax || dstY < c.yMin || dstY >= c.yMax) continue; }

                        int srcX = Mathf.Clamp(sx0 + (x * sw) / dstRect.width, sx0, sx0 + sw - 1);

                        var s  = srcPx[srcY * srcW + srcX];
                        float sr = (s.r / 255f) * tint.r;
                        float sg = (s.g / 255f) * tint.g;
                        float sb = (s.b / 255f) * tint.b;
                        float sa = (s.a / 255f) * tint.a;
                        if (sa <= 0.001f) continue;

                        int di  = dstY * dstW + dstX;
                        var d   = dstPx[di];

                        if (preserveAlpha && d.a == 0) continue;

                        float da = d.a / 255f;
                        float oa = sa + da * (1f - sa);

                        byte ro  = (byte)Mathf.Clamp(Mathf.RoundToInt((sr * sa + (d.r / 255f) * da * (1f - sa)) / oa * 255f), 0, 255);
                        byte go  = (byte)Mathf.Clamp(Mathf.RoundToInt((sg * sa + (d.g / 255f) * da * (1f - sa)) / oa * 255f), 0, 255);
                        byte bo  = (byte)Mathf.Clamp(Mathf.RoundToInt((sb * sa + (d.b / 255f) * da * (1f - sa)) / oa * 255f), 0, 255);
                        byte ao  = preserveAlpha ? d.a : (byte)Mathf.Clamp(Mathf.RoundToInt(oa * 255f), 0, 255);

                        dstPx[di] = new Color32(ro, go, bo, ao);
                    }
                }

                dst.SetPixels32(dstPx);
            }
            finally
            {
                if (createdCopy && readable != null)
                    UnityEngine.Object.DestroyImmediate(readable);
            }
        }

        // Gradient-tinted overload for sprites (UV-sampled).
        private static void BlitAlphaOver(Texture2D dst, Texture2D src, RectInt dstRect, Rect uv, Gradient tintGradient, OTTUIAtlasLayout.Layer.GradientDirection tintDir, RectInt? clip = null, bool preserveAlpha = false)
        {
            if (dst == null || src == null) return;
            if (dstRect.width <= 0 || dstRect.height <= 0) return;

            var readable = EnsureReadableTexture(src, out bool createdCopy);
            try
            {
                uv.x = Mathf.Clamp01(uv.x);
                uv.y = Mathf.Clamp01(uv.y);
                uv.width = Mathf.Clamp01(uv.width);
                uv.height = Mathf.Clamp01(uv.height);

                int srcW = readable.width;
                int srcH = readable.height;
                int sx0 = Mathf.Clamp(Mathf.RoundToInt(uv.x * srcW), 0, srcW - 1);
                int sy0 = Mathf.Clamp(Mathf.RoundToInt(uv.y * srcH), 0, srcH - 1);
                int sw  = Mathf.Clamp(Mathf.RoundToInt(uv.width  * srcW), 1, srcW - sx0);
                int sh  = Mathf.Clamp(Mathf.RoundToInt(uv.height * srcH), 1, srcH - sy0);

                var dstPx = dst.GetPixels32();
                var srcPx = readable.GetPixels32();
                int dstW  = dst.width;
                int dstH  = dst.height;

                for (int y = 0; y < dstRect.height; y++)
                {
                    int dstY = dstRect.y + y;
                    if (dstY < 0 || dstY >= dstH) continue;
                    int srcY = Mathf.Clamp(sy0 + (y * sh) / dstRect.height, sy0, sy0 + sh - 1);

                    for (int x = 0; x < dstRect.width; x++)
                    {
                        int dstX = dstRect.x + x;
                        if (dstX < 0 || dstX >= dstW) continue;
                        if (clip.HasValue) { var c = clip.Value; if (dstX < c.xMin || dstX >= c.xMax || dstY < c.yMin || dstY >= c.yMax) continue; }

                        int srcX = Mathf.Clamp(sx0 + (x * sw) / dstRect.width, sx0, sx0 + sw - 1);
                        var s = srcPx[srcY * srcW + srcX];

                        Color tint = tintGradient.Evaluate(ComputeGradientT(x, y, dstRect.width, dstRect.height, tintDir));
                        float sr = (s.r / 255f) * tint.r;
                        float sg = (s.g / 255f) * tint.g;
                        float sb = (s.b / 255f) * tint.b;
                        float sa = (s.a / 255f) * tint.a;
                        if (sa <= 0.001f) continue;

                        int di  = dstY * dstW + dstX;
                        var d   = dstPx[di];

                        if (preserveAlpha && d.a == 0) continue;

                        float da = d.a / 255f;
                        float oa = sa + da * (1f - sa);

                        byte ro = (byte)Mathf.Clamp(Mathf.RoundToInt((sr * sa + (d.r / 255f) * da * (1f - sa)) / oa * 255f), 0, 255);
                        byte go = (byte)Mathf.Clamp(Mathf.RoundToInt((sg * sa + (d.g / 255f) * da * (1f - sa)) / oa * 255f), 0, 255);
                        byte bo = (byte)Mathf.Clamp(Mathf.RoundToInt((sb * sa + (d.b / 255f) * da * (1f - sa)) / oa * 255f), 0, 255);
                        byte ao = preserveAlpha ? d.a : (byte)Mathf.Clamp(Mathf.RoundToInt(oa * 255f), 0, 255);

                        dstPx[di] = new Color32(ro, go, bo, ao);
                    }
                }

                dst.SetPixels32(dstPx);
            }
            finally
            {
                if (createdCopy && readable != null)
                    UnityEngine.Object.DestroyImmediate(readable);
            }
        }

		/// <summary>
		/// Returns a CPU-readable Texture2D. If <paramref name="src"/> is not readable, a temporary copy is created.
		/// The caller must DestroyImmediate() the returned texture when <paramref name="created"/> is true.
		/// </summary>
		private static Texture2D EnsureReadableTexture(Texture2D src, out bool created)
		{
			created = false;
			if (src == null) return null;
			if (src.isReadable) return src;

			// GPU -> CPU copy via RT + ReadPixels works even when the source texture is not readable.
			var prev = RenderTexture.active;
			var rt = RenderTexture.GetTemporary(src.width, src.height, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Default);
			try
			{
				Graphics.Blit(src, rt);
				RenderTexture.active = rt;

				var tmp = new Texture2D(src.width, src.height, TextureFormat.RGBA32, false, false);
				tmp.hideFlags = HideFlags.HideAndDontSave;
				tmp.ReadPixels(new Rect(0, 0, src.width, src.height), 0, 0, false);
				tmp.Apply(false, false);
				created = true;
				return tmp;
			}
			finally
			{
				RenderTexture.active = prev;
				RenderTexture.ReleaseTemporary(rt);
			}
		}

        internal const string TextHelperPrefix = "OTTUI_TMPText";
        private static double _lastStaleSweep = -10.0;

        /// <summary>
        /// Destroys text-render helpers (camera, canvas, text) left behind when an earlier
        /// <see cref="RenderTextTexture"/> call threw. They carry HideAndDontSave and belong to no
        /// scene, so they never show in the hierarchy but keep rendering giant text in the Scene view.
        /// Cheap enough to run before every text render; throttled to once per second.
        /// </summary>
        internal static int DestroyStaleTextHelpers(bool force = false)
        {
            double now = EditorApplication.timeSinceStartup;
            if (!force && now - _lastStaleSweep < 1.0) return 0;
            _lastStaleSweep = now;
            int removed = 0;
            foreach (var go in Resources.FindObjectsOfTypeAll<GameObject>())
            {
                if (go == null || EditorUtility.IsPersistent(go)) continue;
                if (go.transform.parent != null) continue;
                if (!go.name.StartsWith(TextHelperPrefix, System.StringComparison.Ordinal)) continue;
                if ((go.hideFlags & HideFlags.DontSave) == 0) continue;
                UnityEngine.Object.DestroyImmediate(go);
                removed++;
            }
            if (removed > 0)
                Debug.LogWarning($"{LogTag} Removed {removed} stale text render helper(s) left behind by an earlier failed bake.");
            return removed;
        }

        internal static Texture2D RenderTextTexture(OTTUIAtlasLayout.Layer.TextSource ts, int width, int height, Color? colorOverride = null)
        {
            if (ts == null) return null;
            width = Mathf.Max(1, width);
            height = Mathf.Max(1, height);

            DestroyStaleTextHelpers();

            // Everything below is created inside the try so that a TMP exception during setup
            // (font/material problems surface in AddComponent, the font setter or ForceMeshUpdate)
            // can never leak the HideAndDontSave helpers.
            RenderTexture rt = null;
            GameObject camGo = null, canvasGo = null, textGo = null;
            Camera cam = null;
            var prev = RenderTexture.active;
            try
            {
                // Create RT -- use Default so the color space matches the project setting.
                // Linear forces a gamma->linear conversion that produces incorrect edge colors when
                // the project is in Gamma color space, causing bright/white fringing on TMP glyphs.
                rt = new RenderTexture(width, height, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Default)
                {
                    antiAliasing = 1
                };
                rt.Create();

                // Camera
                camGo = new GameObject(TextHelperPrefix + "_Cam");
                camGo.hideFlags = HideFlags.HideAndDontSave;
                cam = camGo.AddComponent<Camera>();
                cam.clearFlags = CameraClearFlags.SolidColor;
                cam.backgroundColor = new Color(0, 0, 0, 0);
                cam.orthographic = true;

                // IMPORTANT: the canvas will be at planeDistance, so camera must see it
                cam.nearClipPlane = 0.01f;
                cam.farClipPlane = 1000f;

                // For ortho screen-space style rendering
                cam.orthographicSize = height * 0.5f;

                cam.targetTexture = rt;
                cam.allowMSAA = false;
                cam.allowHDR = false;
                // Restrict rendering to the UI layer only so scene geometry (which could bleed
                // white/colored pixels into the transparent areas of the text RT) is excluded.
                // ScreenSpaceCamera canvases ARE subject to the culling mask on their layer.
                int uiLayer = LayerMask.NameToLayer("UI");
                if (uiLayer < 0) uiLayer = 5; // fallback: Unity built-in UI layer is always 5
                cam.cullingMask = 1 << uiLayer;

                // Canvas
                canvasGo = new GameObject(TextHelperPrefix + "_Canvas");
                canvasGo.hideFlags = HideFlags.HideAndDontSave;
                canvasGo.layer = uiLayer;
                var canvas = canvasGo.AddComponent<Canvas>();
                canvas.renderMode = RenderMode.ScreenSpaceCamera;
                canvas.worldCamera = cam;
                canvas.pixelPerfect = false; // pixelPerfect can snap to non-integer positions causing fringing

                // IMPORTANT: the default is ~100; a fixed 1 keeps the canvas close and well inside the clip range
                canvas.planeDistance = 1f;

                // Force a predictable pixel size.
                var canvasRect = canvas.GetComponent<RectTransform>();
                canvasRect.sizeDelta = new Vector2(width, height);

                // Text
                textGo = new GameObject(TextHelperPrefix);
                textGo.hideFlags = HideFlags.HideAndDontSave;
                textGo.layer = uiLayer;
                textGo.transform.SetParent(canvasGo.transform, false);

                var tmp = textGo.AddComponent<TextMeshProUGUI>();
                tmp.raycastTarget = false;

                tmp.text = ts.text ?? "";
                tmp.font = ts.font;
                // A font asset without an explicit material leaves TMP's current material unset on a
                // freshly created component; fallback-glyph lookups then throw inside TMP.
                if (tmp.font != null && tmp.fontSharedMaterial == null && tmp.font.material != null)
                    tmp.fontSharedMaterial = tmp.font.material;
                tmp.fontStyle = ts.fontStyle;
                tmp.color = colorOverride ?? ts.color;
                tmp.alignment = ts.alignment;
                tmp.enableWordWrapping = ts.wordWrap;
                tmp.enableAutoSizing = ts.autoSize;
                tmp.fontSize = Mathf.Max(1, ts.fontSize);
                tmp.fontSizeMin = Mathf.Max(1, ts.minSize);
                tmp.fontSizeMax = Mathf.Max(tmp.fontSizeMin, ts.maxSize);

                // If font is missing, TMP can silently render nothing (so fail loudly)
                if (tmp.font == null)
                    Debug.LogWarning($"{LogTag} TextSource font is null; text may not render.");

                // Map padding to TMP margin (L, T, R, B).
                var padX = Mathf.Max(0, ts.padding.x);
                var padY = Mathf.Max(0, ts.padding.y);
                tmp.margin = new Vector4(padX, padY, padX, padY);

                var rtRect = tmp.rectTransform;
                rtRect.anchorMin = Vector2.zero;
                rtRect.anchorMax = Vector2.one;
                rtRect.offsetMin = Vector2.zero;
                rtRect.offsetMax = Vector2.zero;

                // Make sure layout happens before rendering.
                Canvas.ForceUpdateCanvases();
                tmp.ForceMeshUpdate();

                // First render may trigger TMP's dynamic font atlas to populate missing glyphs.
                // The atlas texture upload to GPU can lag behind, so a second render ensures
                // we capture the fully-populated atlas -- this fixes intermittent white/blank
                // glyph artifacts on first-seen characters.
                cam.Render();
                tmp.ForceMeshUpdate();
                cam.Render();

                RenderTexture.active = rt;
                // linear=false: store pixel values as-is from the RT (which uses Default/sRGB
                // color space), avoiding a second gamma conversion on ReadPixels.
                var tex = new Texture2D(width, height, TextureFormat.RGBA32, false, false);
                tex.ReadPixels(new Rect(0, 0, width, height), 0, 0);
                tex.Apply(false, false);
                return tex;
            }
            finally
            {
                RenderTexture.active = prev;
                if (cam != null) cam.targetTexture = null;

                if (rt != null)
                {
                    rt.Release();
                    UnityEngine.Object.DestroyImmediate(rt);
                }

                if (textGo != null) UnityEngine.Object.DestroyImmediate(textGo);
                if (canvasGo != null) UnityEngine.Object.DestroyImmediate(canvasGo);
                if (camGo != null) UnityEngine.Object.DestroyImmediate(camGo);
            }
        }

private static string ToAbsolutePath(string pathOrAssetPath)
        {
            if (string.IsNullOrEmpty(pathOrAssetPath)) return pathOrAssetPath;

            var p = pathOrAssetPath.Replace('\\', '/');

            // Already absolute
            if (Path.IsPathRooted(p))
                return p;

            // "Assets/..." -> "<ProjectRoot>/Assets/..."
            var projectRoot = Directory.GetParent(Application.dataPath)!.FullName.Replace('\\', '/');
            return Path.GetFullPath(Path.Combine(projectRoot, p)).Replace('\\', '/');
        }

        private static string ToAssetPath(string pathOrAbsPath)
        {
            if (string.IsNullOrEmpty(pathOrAbsPath)) return pathOrAbsPath;
            return ToAssetDatabasePath(pathOrAbsPath);
        }

        /// <summary>
        /// Alpha-blits a source texture into dst with optional rotation (around each tile center) and x/y repeat tiling. A single
        /// turned layer is painted whole, a repeated one is cut off at the edges of each cell.
        /// When sprite is non-null, samples the sprite's UV region from sprite.texture instead of srcTex.
        /// </summary>
        private static void BlitLayerTransformed(
            Texture2D dst,
            Texture2D srcTex,
            Sprite sprite,
            Color tint,
            RectInt dstRect,
            float rotationDeg,
            int repeatX,
            int repeatY,
            int spacingX = 0,
            int spacingY = 0,
            RectInt? clip = null,
            Gradient tintGradient = null,
            OTTUIAtlasLayout.Layer.GradientDirection tintGradientDir = OTTUIAtlasLayout.Layer.GradientDirection.Vertical,
            bool preserveAlpha = false)
        {
            if (dst == null) return;
            if (dstRect.width <= 0 || dstRect.height <= 0) return;

            repeatX = Mathf.Max(1, repeatX);
            repeatY = Mathf.Max(1, repeatY);

            // Resolve source texture and UV sub-region.
            Texture2D sourceTex = srcTex;
            Rect uvRegion = new Rect(0f, 0f, 1f, 1f);
            if (sprite != null && sprite.texture != null)
            {
                sourceTex = sprite.texture;
                var tr = sprite.textureRect;
                uvRegion = new Rect(
                    tr.x / sourceTex.width,
                    tr.y / sourceTex.height,
                    tr.width  / sourceTex.width,
                    tr.height / sourceTex.height
                );
            }
            if (sourceTex == null) return;

            var readable = EnsureReadableTexture(sourceTex, out bool createdCopy);
            try
            {
                var dstPx = dst.GetPixels32();
                var srcPx = readable.GetPixels32();
                int srcW  = readable.width;
                int srcH  = readable.height;
                int dstW  = dst.width;
                int dstH  = dst.height;

                bool doRotation = Mathf.Abs(rotationDeg) > 0.001f;
                float cosA = 1f, sinA = 0f;
                if (doRotation)
                {
                    // Inverse rotation in texture space (Y-up), matching IMGUI RotateAroundPivot (Y-down screen space).
                    // The Y-axis flip between texture and screen space means we need +rotationDeg here, not -rotationDeg.
                    float rad = rotationDeg * Mathf.Deg2Rad;
                    cosA = Mathf.Cos(rad);
                    sinA = Mathf.Sin(rad);
                }

                spacingX = Mathf.Max(0, spacingX);
                spacingY = Mathf.Max(0, spacingY);
                float tileW = (dstRect.width  - (repeatX - 1) * spacingX) / (float)repeatX;
                float tileH = (dstRect.height - (repeatY - 1) * spacingY) / (float)repeatY;
                bool whole = doRotation && repeatX == 1 && repeatY == 1;
                var outside = whole ? TurnedMargin(dstRect.width, dstRect.height, cosA, sinA) : Vector2Int.zero;

                for (int iy = 0; iy < repeatY; iy++)
                {
                    for (int ix = 0; ix < repeatX; ix++)
                    {
                        int tx0 = dstRect.x + Mathf.RoundToInt(ix * (tileW + spacingX));
                        int ty0 = dstRect.y + Mathf.RoundToInt(iy * (tileH + spacingY));
                        int tw  = Mathf.RoundToInt(tileW);
                        int th  = Mathf.RoundToInt(tileH);
                        if (tw <= 0 || th <= 0) continue;
                        float aspect = tw / (float)th;    // the turn happens in pixels, the coordinates below are shares of the tile

                        for (int py = -outside.y; py < th + outside.y; py++)
                        {
                            int dstY = ty0 + py;
                            if (dstY < 0 || dstY >= dstH) continue;

                            for (int px = -outside.x; px < tw + outside.x; px++)
                            {
                                int dstX = tx0 + px;
                                if (dstX < 0 || dstX >= dstW) continue;
                                if (clip.HasValue) { var c = clip.Value; if (dstX < c.xMin || dstX >= c.xMax || dstY < c.yMin || dstY >= c.yMax) continue; }

                                // Normalized coords in [-0.5, 0.5] relative to tile center.
                                float nx = (px + 0.5f) / tw - 0.5f;
                                float ny = (py + 0.5f) / th - 0.5f;

                                if (doRotation)
                                {
                                    float rx = cosA * nx - sinA * ny / aspect;
                                    float ry = sinA * nx * aspect + cosA * ny;
                                    nx = rx;
                                    ny = ry;
                                }

                                float u = nx + 0.5f;
                                float v = ny + 0.5f;

                                // Pixels outside [0,1] are clipped (transparent after rotation).
                                if (u < 0f || u > 1f || v < 0f || v > 1f) continue;

                                int sx = Mathf.Clamp(Mathf.FloorToInt((uvRegion.x + u * uvRegion.width)  * srcW), 0, srcW - 1);
                                int sy = Mathf.Clamp(Mathf.FloorToInt((uvRegion.y + v * uvRegion.height) * srcH), 0, srcH - 1);

                                var s  = srcPx[sx + sy * srcW];
                                Color tc = tintGradient != null
                                    ? tintGradient.Evaluate(whole ? GradientT(u, 1f - v, tintGradientDir) : ComputeGradientT(dstX - dstRect.x, dstY - dstRect.y, dstRect.width, dstRect.height, tintGradientDir))
                                    : tint;
                                float sr = (s.r / 255f) * tc.r;
                                float sg = (s.g / 255f) * tc.g;
                                float sb = (s.b / 255f) * tc.b;
                                float sa = (s.a / 255f) * tc.a;
                                if (sa <= 0f) continue;

                                int di  = dstX + dstY * dstW;
                                var d   = dstPx[di];

                                if (preserveAlpha && d.a == 0) continue;

                                float da = d.a / 255f;
                                float oa = sa + da * (1f - sa);
                                if (oa <= 0f) { dstPx[di] = new Color32(0, 0, 0, 0); continue; }

                                float dr = d.r / 255f;
                                float dg = d.g / 255f;
                                float db = d.b / 255f;

                                dstPx[di] = new Color32(
                                    (byte)Mathf.Clamp(Mathf.RoundToInt((sr * sa + dr * da * (1f - sa)) / oa * 255f), 0, 255),
                                    (byte)Mathf.Clamp(Mathf.RoundToInt((sg * sa + dg * da * (1f - sa)) / oa * 255f), 0, 255),
                                    (byte)Mathf.Clamp(Mathf.RoundToInt((sb * sa + db * da * (1f - sa)) / oa * 255f), 0, 255),
                                    preserveAlpha ? d.a : (byte)Mathf.Clamp(Mathf.RoundToInt(oa * 255f), 0, 255)
                                );
                            }
                        }
                    }
                }

                dst.SetPixels32(dstPx);
            }
            finally
            {
                if (createdCopy && readable != null)
                    UnityEngine.Object.DestroyImmediate(readable);
            }
        }
    }
}
#endif
