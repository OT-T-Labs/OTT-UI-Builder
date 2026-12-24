#if UNITY_EDITOR
using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.Events;
using TMPro;

namespace OTTLabs.UIBuilder.Editor
{
    internal static class OTTUICanvasBuildPipeline
    {
        internal const string CanvasRootName = "UICanvasRoot";
        internal const string LegacyCanvasRootName = "VRPhoneCanvasRoot";
        internal const string LogTag = "[OTTUICanvasBuilder]";

        [Serializable] private class Root { public Screen[] screens; }

        [Serializable] private class Frame { public string name; public int pixelWidth; public int pixelHeight; public Vector4 uvRect; }

        [Serializable] private class Screen
        {
            public string name;
            public Frame[] frames;
            public Interactable[] interactables;
        }

        [Serializable] private class Interactable
        {
            public string name;
            public string value;
            public string type;
            public float nx, ny, nw, nh;

            [NonSerialized] public OTTUIAtlasLayout.Interactable layoutSource;
        }

        /// <summary>
        /// Layout-typed overload used by the Atlas Layout Window.
        /// This builds directly from the OTTUIAtlasLayout asset (no JSON, no scene component required).
        /// </summary>
        public static bool Build(
            OTTUIAtlasLayout layout,
            Renderer renderQuadRenderer,
            Transform canvasRoot,
            Component targetScreenController,
            float canvasForwardOffsetMeters,
            float uiUnitsPerMeter,
            bool deleteOrphans,
            bool logVerbose)
        {
            try
            {
                s_vrcUIMaterial = null; // reset per build so stale references don't carry over

                if ((UnityEngine.Object)layout == null)
                {
                    Debug.LogError(LogTag + " Layout is null.");
                    return false;
                }
                if ((UnityEngine.Object)renderQuadRenderer == null)
                {
                    Debug.LogError(LogTag + " renderQuadRenderer is null.");
                    return false;
                }
                if ((UnityEngine.Object)targetScreenController == null)
                {
                    Debug.LogError(LogTag + " targetScreenController is null.");
                    return false;
                }

                // Apply the layout's render quad material if one is specified.
                if (layout.renderQuadMaterial != null)
                {
                    Undo.RecordObject(renderQuadRenderer, "Assign Render Quad Material");
                    renderQuadRenderer.sharedMaterial = layout.renderQuadMaterial;
                    EditorUtility.SetDirty(renderQuadRenderer);
                }

                // If caller didn't supply a canvasRoot, create/reuse one under the quad.
                if ((UnityEngine.Object)canvasRoot == null)
                {
                    var parent = renderQuadRenderer.transform;
                    var found = parent != null ? parent.Find(CanvasRootName) : null;
                    if ((UnityEngine.Object)found == null && parent != null) found = parent.Find(LegacyCanvasRootName);
                    if ((UnityEngine.Object)found != null) canvasRoot = found;
                    else
                    {
                        var go = new GameObject(CanvasRootName);
                        Undo.RegisterCreatedObjectUndo(go, "Create " + CanvasRootName);
                        go.transform.SetParent(parent, false);
                        canvasRoot = go.transform;
                    }
                }

                // Convert layout -> internal Root schema and reuse existing build logic.
                var root = BuildRootFromLayout(layout);
                if (root == null || root.screens == null)
                {
                    Debug.LogError(LogTag + " Failed to convert layout to builder root.");
                    return false;
                }

                // Resolve the *actual* UdonBehaviour object we bind events to.
                var targetUdon = ResolveUdonBehaviourObject(targetScreenController, logVerbose, renderQuadRenderer);
                if ((UnityEngine.Object)targetUdon == null)
                {
                    Debug.LogError(LogTag + " Could not resolve VRC.Udon.UdonBehaviour on targetScreenController GameObject. Button clicks will not work in VRChat.", renderQuadRenderer);
                    return false;
                }

                return BuildFromRoot(
                    layout,
                    root,
                    renderQuadRenderer,
                    canvasRoot,
                    targetUdon,
                    targetScreenController,
                    canvasForwardOffsetMeters,
                    uiUnitsPerMeter,
                    deleteOrphans,
                    logVerbose);
            }
            catch (Exception ex)
            {
                Debug.LogException(ex);
                return false;
            }
        }

        private static OTTUIAtlasLayout TryGetLayoutFromBuilder(OTTUICanvasBuilder b)
        {
            if (b == null) return null;

            var direct = b.atlasLayout as OTTUIAtlasLayout;
            if ((UnityEngine.Object)direct != null) return direct;

            // Fallback for builder variants that expose the layout under another member name.
            var t = b.GetType();

            var f =
                t.GetField("layout") ??
                t.GetField("uiLayout");

            if (f != null)
            {
                try { return f.GetValue(b) as OTTUIAtlasLayout; } catch { }
            }

            var p =
                t.GetProperty("layout") ??
                t.GetProperty("uiLayout");

            if (p != null && p.CanRead && p.GetIndexParameters().Length == 0)
            {
                try { return p.GetValue(b, null) as OTTUIAtlasLayout; } catch { }
            }

            return null;
        }

        public static bool Build(OTTUICanvasBuilder b, bool logVerbose)
        {
            try
            {
                if (b == null) return false;

                var layoutAsset = TryGetLayoutFromBuilder(b);
                if ((UnityEngine.Object)layoutAsset == null)
                {
                    Debug.LogError(LogTag + " Layout is null/unassigned. Assign the layout asset to the builder's atlasLayout field.", b);
                    return false;
                }

                if (b.renderQuadRenderer == null)
                {
                    Debug.LogError(LogTag + " renderQuadRenderer is null.", b);
                    return false;
                }
                if (b.targetScreenController == null)
                {
                    Debug.LogError(LogTag + " targetScreenController is null.", b);
                    return false;
                }

                return Build(
                    layoutAsset,
                    b.renderQuadRenderer,
                    b.canvasRoot,
                    b.targetScreenController,
                    b.canvasForwardOffsetMeters,
                    b.EffectiveUnitsPerMeter,
                    b.deleteOrphans,
                    logVerbose);
            }
            catch (Exception ex)
            {
                Debug.LogException(ex, b);
                return false;
            }
        }

        private static void TryBindControllerField(Component targetScreenController, string fieldName, UnityEngine.Object value, bool logVerbose, UnityEngine.Object context)
        {
            if (string.IsNullOrWhiteSpace(fieldName)) return;

            // Try binding on the provided component first, then fall back to UdonSharp proxy components on the same GameObject.
            Component bindTarget = FindBestBindingTarget(targetScreenController, fieldName);

            if ((UnityEngine.Object)bindTarget == null)
            {
                if (logVerbose)
                    Debug.LogWarning($"{LogTag} Controller field not found: '{fieldName}' on {targetScreenController?.GetType().Name}", context);
                return;
            }

            try
            {
                var so = new SerializedObject(bindTarget);
                var prop = so.FindProperty(fieldName);

                if (prop == null)
                {
                    if (logVerbose)
                        Debug.LogWarning($"{LogTag} Controller field not found: '{fieldName}' on {bindTarget.GetType().Name}", context);
                    return;
                }

                if (prop.propertyType != SerializedPropertyType.ObjectReference)
                {
                    if (logVerbose)
                        Debug.LogWarning($"{LogTag} Controller field '{fieldName}' on {bindTarget.GetType().Name} is not an ObjectReference (is {prop.propertyType}).", context);
                    return;
                }

                prop.objectReferenceValue = value;
                so.ApplyModifiedPropertiesWithoutUndo();
                EditorUtility.SetDirty(bindTarget);
            }
            catch (Exception ex)
            {
                Debug.LogException(ex, context);
            }
        }

        private static Component FindBestBindingTarget(Component provided, string fieldName)
        {
            if ((UnityEngine.Object)provided == null) return null;

            // 1) If the provided component itself has the field, use it.
            if (HasSerializedObjectField(provided, fieldName))
                return provided;

            var go = provided.gameObject;
            if ((UnityEngine.Object)go == null) return null;

            // 2) Prefer an UdonSharp proxy on the same GameObject that has the field.
            // Resolve UdonSharpBehaviour base type without hard dependency.
            Type udonSharpBase =
                Type.GetType("UdonSharp.UdonSharpBehaviour, UdonSharp") ??
                Type.GetType("UdonSharpBehaviour") ??
                AppDomain.CurrentDomain.GetAssemblies()
                    .SelectMany(a => { try { return a.GetTypes(); } catch { return Array.Empty<Type>(); } })
                    .FirstOrDefault(t => t != null && (t.FullName == "UdonSharp.UdonSharpBehaviour" || t.Name == "UdonSharpBehaviour"));

            // Search all components (including plain MonoBehaviours) and pick the first one that actually has the field.
            var comps = go.GetComponents<Component>();

            // First pass: UdonSharpBehaviour-derived only (if we can resolve it)
            if (udonSharpBase != null)
            {
                foreach (var c in comps)
                {
                    if ((UnityEngine.Object)c == null) continue;
                    var ct = c.GetType();
                    if (ct == null) continue;
                    if (!udonSharpBase.IsAssignableFrom(ct)) continue;

                    if (HasSerializedObjectField(c, fieldName))
                        return c;
                }
            }

            // Second pass: any component that has the field (covers edge cases)
            foreach (var c in comps)
            {
                if ((UnityEngine.Object)c == null) continue;
                if (HasSerializedObjectField(c, fieldName))
                    return c;
            }

            return null;
        }

        private static bool HasSerializedObjectField(Component c, string fieldName)
        {
            try
            {
                var so = new SerializedObject(c);
                return so.FindProperty(fieldName) != null;
            }
            catch
            {
                return false;
            }
        }

        private const System.Reflection.BindingFlags BF =
            System.Reflection.BindingFlags.Instance |
            System.Reflection.BindingFlags.Public |
            System.Reflection.BindingFlags.NonPublic;

        // -------- Layout/Root based build helpers (used by Atlas Layout Window) --------

        private static Root BuildRootFromLayout(OTTUIAtlasLayout layout)
        {
            if (layout == null || layout.screens == null) return new Root { screens = Array.Empty<Screen>() };

            var screens = new List<Screen>();
            foreach (var s in layout.screens)
            {
                if (s == null) continue;

                // Disabled screens (or screens without enabled frames) take no slot in the internal
                // Root, so _screenGroups/_screenFrameOffsets/_screenNames stay in lockstep with the
                // index fields the generated script declares. Same predicate as the script baker.
                if (!OTTUIAtlasBaker.IsScreenBakeable(s))
                {
                    if (s.enabled)
                        Debug.LogWarning($"{LogTag} Screen '{s.name}' has no enabled frames and is excluded from the canvas build.");
                    continue;
                }

                // Use the first enabled frame's atlasRectPx as the screen pixel size (for interactable normalization).
                int screenW = layout.atlasWidth;
                int screenH = layout.atlasHeight;
                var refFrame = s.frames?.FirstOrDefault(f => f != null && f.enabled);
                if (refFrame != null)
                {
                    screenW = Mathf.Max(1, refFrame.atlasRectPx.width);
                    screenH = Mathf.Max(1, refFrame.atlasRectPx.height);
                }

                // Build all enabled frames with baked UV rects.
                var internalFrames = new List<Frame>();
                if (s.frames != null)
                {
                    foreach (var f in s.frames)
                    {
                        if (f == null || !f.enabled) continue;
                        float u  = layout.atlasWidth  > 0 ? f.atlasRectPx.x     / (float)layout.atlasWidth  : 0f;
                        float v  = layout.atlasHeight > 0 ? f.atlasRectPx.y     / (float)layout.atlasHeight : 0f;
                        float fw = layout.atlasWidth  > 0 ? f.atlasRectPx.width  / (float)layout.atlasWidth  : 1f;
                        float fh = layout.atlasHeight > 0 ? f.atlasRectPx.height / (float)layout.atlasHeight : 1f;
                        internalFrames.Add(new Frame
                        {
                            name        = f.name,
                            pixelWidth  = Mathf.Max(1, f.atlasRectPx.width),
                            pixelHeight = Mathf.Max(1, f.atlasRectPx.height),
                            uvRect      = new Vector4(u, v, fw, fh)
                        });
                    }
                }

                var interactables = new List<Interactable>();
                if (s.interactables != null)
                {
                    foreach (var it in s.interactables)
                    {
                        if (it == null) continue;
                        if (!it.enabled) continue;
                        if (string.IsNullOrEmpty(it.name)) continue;

                        var r = it.rectPx;
                        float nx = screenW > 0 ? (r.x / (float)screenW) : 0f;
                        float ny = screenH > 0 ? (r.y / (float)screenH) : 0f;
                        float nw = screenW > 0 ? (r.width / (float)screenW) : 0f;
                        float nh = screenH > 0 ? (r.height / (float)screenH) : 0f;

                        interactables.Add(new Interactable
                        {
                            name = it.name,
                            value = it.value ?? "",
                            type = it.type.ToString(),
                            nx = nx,
                            ny = ny,
                            nw = nw,
                            nh = nh,
                            layoutSource = it
                        });
                    }
                }

                screens.Add(new Screen
                {
                    name = s.name,
                    frames = internalFrames.ToArray(),
                    interactables = interactables.ToArray()
                });
            }

            return new Root { screens = screens.ToArray() };
        }

        private static bool BuildFromRoot(
            OTTUIAtlasLayout layout,
            Root root,
            Renderer renderQuadRenderer,
            Transform canvasRoot,
            UnityEngine.Object targetUdonBehaviour,
            Component targetScreenController,
            float canvasForwardOffsetMeters,
            float uiUnitsPerMeter,
            bool deleteOrphans,
            bool logVerbose)
        {
            if (root == null || root.screens == null) return false;
            if ((UnityEngine.Object)renderQuadRenderer == null) return false;
            if ((UnityEngine.Object)canvasRoot == null) return false;
            if ((UnityEngine.Object)targetUdonBehaviour == null) return false;

            // Ensure RectTransform exists (Transform->RectTransform swap safety)
            var canvasRootGO = canvasRoot.gameObject;
            RectTransform canvasRect = canvasRootGO.GetComponent<RectTransform>();
            if (canvasRect == null)
            {
                canvasRect = Undo.AddComponent<RectTransform>(canvasRootGO);
                canvasRoot = canvasRootGO.transform;
            }

            var rqT = renderQuadRenderer.transform;
            if ((UnityEngine.Object)rqT == null) return false;

            // Determine physical size of the render quad and (optionally) the "display" rect inside it.
            Vector2 quadSizeMeters = GetQuadSizeMeters(renderQuadRenderer);

            Vector2 displaySizeMeters = quadSizeMeters;
            Vector2 displayOffsetMeters = Vector2.zero;

            if (TryGetScreenRect01(renderQuadRenderer, out Vector4 screenRect01))
            {
                float cx = screenRect01.x + screenRect01.z * 0.5f;
                float cy = screenRect01.y + screenRect01.w * 0.5f;

                displaySizeMeters = new Vector2(
                    quadSizeMeters.x * screenRect01.z,
                    quadSizeMeters.y * screenRect01.w
                );

                displayOffsetMeters = new Vector2(
                    (cx - 0.5f) * quadSizeMeters.x,
                    (cy - 0.5f) * quadSizeMeters.y
                );
            }

            // Derive canvas face axes from the mesh's UV layout so non-quad renderers
            // (where the screen face is not in the renderer's local XY plane) get the
            // correct orientation and size.  For standard quads the result equals rqT.rotation.
            Vector3    faceRight         = rqT.right;
            Vector3    faceUp            = rqT.up;
            Vector3    faceForward       = rqT.forward;
            Vector3    screenCenterWorld = rqT.position;
            Quaternion faceRot           = rqT.rotation;
            if (TryGetMeshFaceAxes(renderQuadRenderer, out var fr, out var fu, out var ff, out var scw))
            {
                faceRight         = fr;
                faceUp            = fu;
                faceForward       = ff;
                screenCenterWorld = scw;
                // Use Cross(faceRight, faceUp) as the LookRotation forward rather than faceForward
                // directly. faceForward always points outward (for the canvas offset), but when the
                // renderer has a handedness flip (e.g. Y=180deg), faceRight was negated to match t.right,
                // so Cross(faceRight, faceUp) correctly produces an inward-pointing LookRotation
                // forward, giving the canvas the right-hand or left-hand rotation to match.
                faceRot = Quaternion.LookRotation(Vector3.Cross(fr, fu).normalized, fu);
            }

            canvasRoot.SetPositionAndRotation(
                screenCenterWorld
                + faceForward * canvasForwardOffsetMeters
                + faceRight   * displayOffsetMeters.x
                + faceUp      * displayOffsetMeters.y,
                faceRot
            );

            PrepareCanvasStructure(canvasRoot.gameObject, logVerbose);

            // Make "units" act like pixels, but keep physical size correct in world space.
            // Divide by the parent's lossy scale so the canvas world scale is always 1/uiUnitsPerMeter,
            // regardless of any scale set on the quad or its ancestors.
            float invUnits = 1f / Mathf.Max(1f, uiUnitsPerMeter);
            Vector3 parentLossy = canvasRoot.parent != null ? canvasRoot.parent.lossyScale : Vector3.one;
            canvasRoot.localScale = new Vector3(
                Mathf.Abs(parentLossy.x) > 1e-6f ? invUnits / parentLossy.x : invUnits,
                Mathf.Abs(parentLossy.y) > 1e-6f ? invUnits / parentLossy.y : invUnits,
                Mathf.Abs(parentLossy.z) > 1e-6f ? invUnits / parentLossy.z : invUnits
            );

            Vector2 canvasSizeUnits = displaySizeMeters * uiUnitsPerMeter;
            RectTransform rootRT = canvasRoot.GetComponent<RectTransform>();
            rootRT.sizeDelta = canvasSizeUnits;

            // BoxCollider required by VRC_UIShape for player UI interaction.
            // Size in local space matches the canvas rect; Z is a thin slab (1 UI unit).
            BoxCollider box = canvasRoot.gameObject.GetComponent<BoxCollider>();
            if (box == null) box = Undo.AddComponent<BoxCollider>(canvasRoot.gameObject);
            box.size   = new Vector3(canvasSizeUnits.x, canvasSizeUnits.y, 1f);
            box.center = Vector3.zero;
            box.isTrigger = true;

            // Remove any non-trigger colliders on the render quad that would block
            // VRChat's UI raycasting through the VRC_UIShape trigger (e.g. a MeshCollider).
            foreach (var col in renderQuadRenderer.gameObject.GetComponents<Collider>())
            {
                if (col.isTrigger) continue;
                if (logVerbose)
                    Debug.Log($"{LogTag} Removed collider '{col.GetType().Name}' on render quad '{renderQuadRenderer.gameObject.name}' -- it would interfere with VRC_UIShape.", renderQuadRenderer.gameObject);
                Undo.DestroyObjectImmediate(col);
            }

            Transform screensRoot = GetOrCreateRectChild(canvasRoot, "Screens");
            var screenGroupGOs = new List<GameObject>();

            if (deleteOrphans)
            {
                var wanted = root.screens.Where(s => s != null).Select(s => SanitizeName(s.name)).ToHashSet();
                for (int i = screensRoot.childCount - 1; i >= 0; i--)
                {
                    var c = screensRoot.GetChild(i);
                    if (!wanted.Contains(c.name)) Undo.DestroyObjectImmediate(c.gameObject);
                }
            }

            foreach (var sObj in root.screens)
            {
                if (sObj == null) continue;
                Transform screenGroup = GetOrCreateRectChild(screensRoot, SanitizeName(sObj.name));
                screenGroup.gameObject.SetActive(true);
                screenGroupGOs.Add(screenGroup.gameObject);

                if (deleteOrphans)
                {
                    var wantedButtons = (sObj.interactables ?? Array.Empty<Interactable>())
                        .Where(it => it != null && !string.IsNullOrEmpty(it.name))
                        .Select(it =>
                        {
                            string screenPart = SanitizeName(sObj.name);
                            string buttonPart = SanitizeName(it.name);
                            string valuePart = string.IsNullOrWhiteSpace(it.value) ? null : SanitizeName(it.value);
                            return string.IsNullOrWhiteSpace(valuePart)
                                ? $"{screenPart}_{buttonPart}"
                                : $"{screenPart}_{buttonPart}_{valuePart}";
                        })
                        .ToHashSet();

                    for (int i = screenGroup.childCount - 1; i >= 0; i--)
                    {
                        var c = screenGroup.GetChild(i);
                        if (!wantedButtons.Contains(c.name)) Undo.DestroyObjectImmediate(c.gameObject);
                    }
                }

                if (sObj.interactables == null) continue;

                for (int ii = 0; ii < sObj.interactables.Length; ii++)
                {
                    Interactable it = sObj.interactables[ii];
                    if (it == null || string.IsNullOrEmpty(it.name)) continue;

                    string screenPart = SanitizeName(sObj.name);
                    string buttonPart = SanitizeName(it.name);
                    string valuePart = string.IsNullOrWhiteSpace(it.value) ? null : SanitizeName(it.value);
                    string eventName = string.IsNullOrWhiteSpace(valuePart)
                        ? $"_u_{screenPart}_{buttonPart}"
                        : $"_u_{screenPart}_{buttonPart}_{valuePart}";
                    string fieldName =  string.IsNullOrWhiteSpace(valuePart)
                        ? $"{screenPart}_{buttonPart}_Field"
                        : $"{screenPart}_{buttonPart}_{valuePart}_Field";
                    string interactableName = string.IsNullOrWhiteSpace(valuePart)
                        ? $"{screenPart}_{buttonPart}"
                        : $"{screenPart}_{buttonPart}_{valuePart}";

                    float cx = it.nx + it.nw * 0.5f;
                    float cy = it.ny + it.nh * 0.5f;

                    float w = Mathf.Max(1f, it.nw * canvasSizeUnits.x);
                    float h = Mathf.Max(1f, it.nh * canvasSizeUnits.y);

                    float x = (cx - 0.5f) * canvasSizeUnits.x;
                    float y = (cy - 0.5f) * canvasSizeUnits.y;

                    if (string.Equals(it.type, OTTUIAtlasLayout.Interactable.InteractableType.InputField.ToString(), StringComparison.Ordinal))
                    {
                        RemoveIfOtherType(screenGroup, interactableName, typeof(TMP_InputField), editable: true);
                        Transform inT = GetOrCreateUIInputField(screenGroup, interactableName);
                        RectTransform rt = inT.GetComponent<RectTransform>();

                        rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0.5f);
                        rt.pivot = new Vector2(0.5f, 0.5f);
                        rt.anchoredPosition = new Vector2(x, y);
                        rt.sizeDelta = new Vector2(w, h);

                        Image img = inT.GetComponent<Image>();
                        if (img == null) img = Undo.AddComponent<Image>(inT.gameObject);
                        img.sprite = null;
                        img.color = Color.clear; // invisible but still a raycast target
                        img.raycastTarget = true;
                        ApplyVRCUIMaterial(img);

                        TMP_InputField input = inT.GetComponent<TMP_InputField>();
                        if (input == null) input = Undo.AddComponent<TMP_InputField>(inT.gameObject);

                        InitializeTMPInputFieldComponents(input);

                        // Apply TMP settings
                        ApplyTmpSettingsFromLayoutInteractable(it.layoutSource, input, logVerbose);

                        var inputNav = input.navigation;
                        inputNav.mode = Navigation.Mode.None;
                        input.navigation = inputNav;
                        input.transition = Selectable.Transition.None;

                        UnityEditor.GameObjectUtility.RemoveMonoBehavioursWithMissingScript(inT.gameObject);

                        // Bind to all triggers selected in the layout options.
                        var inputFlags = OTTUIAtlasLayout.InputFieldTriggerFlags.OnEndEdit;
                        if (it.layoutSource?.options is OTTUIAtlasLayout.TMPInputFieldOptions inputOpts)
                            inputFlags = inputOpts.triggers;
                        BindTMPInputFieldTriggers(input, targetUdonBehaviour, eventName, InputFlagsToPropNames(inputFlags));

                        // Bind controller field: private TMP_InputField <eventName>_Field;
                        TryBindControllerField(targetScreenController, fieldName, input, logVerbose, renderQuadRenderer);
                    }
                    else if (string.Equals(it.type, OTTUIAtlasLayout.Interactable.InteractableType.OutputField.ToString(), StringComparison.Ordinal))
                    {
                        RemoveIfOtherType(screenGroup, interactableName, typeof(TMP_InputField));
                        Transform outT = GetOrCreateUIOutputField(screenGroup, interactableName);
                        RectTransform rt = outT.GetComponent<RectTransform>();

                        rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0.5f);
                        rt.pivot = new Vector2(0.5f, 0.5f);
                        rt.anchoredPosition = new Vector2(x, y);
                        rt.sizeDelta = new Vector2(w, h);

                        Image img = outT.GetComponent<Image>();
                        if (img == null) img = Undo.AddComponent<Image>(outT.gameObject);
                        img.sprite = null;
                        img.color = Color.clear;
                        img.enabled = false;
                        img.raycastTarget = false;
                        ApplyVRCUIMaterial(img);

                        // OutputField is a TMP_InputField but not editable
                        TMP_InputField output = outT.GetComponent<TMP_InputField>();
                        if (output == null) output = Undo.AddComponent<TMP_InputField>(outT.gameObject);

                        InitializeTMPInputFieldComponents(output);

                        // Apply TMP settings from layout (includes readOnly/interactable from TMPOutputFieldOptions defaults)
                        ApplyTmpSettingsFromLayoutInteractable(it.layoutSource, output, logVerbose);

                        var outputNav = output.navigation;
                        outputNav.mode = Navigation.Mode.None;
                        output.navigation = outputNav;
                        output.transition = Selectable.Transition.None;
                        output.scrollSensitivity = 0f; // Prevent VRChat locomotion input from scrolling the text

                        output.interactable = false;

                        // Also ensure the Text is not raycast-targeting
                        if (output.textComponent != null) output.textComponent.raycastTarget = false;
                        if (output.placeholder != null) output.placeholder.raycastTarget = false;

                        // Clicks pass through (1.2.0): at runtime TMP_InputField creates Text Area/Caret, a raycast target
                        // over the whole text that no edit-mode setting reaches, which would swallow the clicks meant for the
                        // button under the field. A CanvasGroup that blocks no raycasts covers the field and its children.
                        var outPassOpts = it.layoutSource?.options as OTTUIAtlasLayout.TMPOutputFieldOptions;
                        SetBlocksRaycasts(outT.gameObject, outPassOpts != null && outPassOpts.blockRaycasts);

                        UnityEditor.GameObjectUtility.RemoveMonoBehavioursWithMissingScript(outT.gameObject);

                        // Bind to all triggers selected in the layout options (None = no event binding).
                        if (it.layoutSource?.options is OTTUIAtlasLayout.TMPOutputFieldOptions outputOpts &&
                            outputOpts.triggers != OTTUIAtlasLayout.OutputFieldTriggerFlags.None)
                        {
                            BindTMPInputFieldTriggers(output, targetUdonBehaviour, eventName, OutputFlagsToPropNames(outputOpts.triggers));
                        }

                        // Bind controller field: private TMP_InputField <eventName>_Field;
                        TryBindControllerField(targetScreenController, fieldName, output, logVerbose, renderQuadRenderer);
                    }
                    else if (string.Equals(it.type, OTTUIAtlasLayout.Interactable.InteractableType.ScrollVertical.ToString(), StringComparison.Ordinal) ||
                             string.Equals(it.type, OTTUIAtlasLayout.Interactable.InteractableType.ScrollHorizontal.ToString(), StringComparison.Ordinal))
                    {
                        bool horizontal = string.Equals(it.type, OTTUIAtlasLayout.Interactable.InteractableType.ScrollHorizontal.ToString(), StringComparison.Ordinal);
                        RemoveIfOtherType(screenGroup, interactableName, typeof(Scrollbar));
                        BuildScrollbar(screenGroup, interactableName, it, horizontal, new Vector2(x, y), new Vector2(w, h),
                                       targetUdonBehaviour, targetScreenController, eventName, logVerbose, renderQuadRenderer);
                    }
                    else if (string.Equals(it.type, OTTUIAtlasLayout.Interactable.InteractableType.Slider.ToString(), StringComparison.Ordinal))
                    {
                        RemoveIfOtherType(screenGroup, interactableName, typeof(Slider));
                        BuildSlider(screenGroup, interactableName, it, new Vector2(x, y), new Vector2(w, h),
                                    targetUdonBehaviour, targetScreenController, eventName, logVerbose, renderQuadRenderer);
                    }
                    else if (string.Equals(it.type, OTTUIAtlasLayout.Interactable.InteractableType.UrlInputField.ToString(), StringComparison.Ordinal))
                    {
                        RemoveIfOtherType(screenGroup, interactableName, GetVRCUrlInputFieldType());
                        BuildUrlInputField(screenGroup, interactableName, it, new Vector2(x, y), new Vector2(w, h),
                                           targetUdonBehaviour, targetScreenController, eventName, fieldName, logVerbose, renderQuadRenderer);
                    }
                    else
                    {
                        RemoveIfOtherType(screenGroup, interactableName, typeof(Button));
                        Transform btnT = GetOrCreateUIButton(screenGroup, interactableName);
                        RectTransform rt = btnT.GetComponent<RectTransform>();

                        rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0.5f);
                        rt.pivot = new Vector2(0.5f, 0.5f);
                        rt.anchoredPosition = new Vector2(x, y);
                        rt.sizeDelta = new Vector2(w, h);

                        Image img = btnT.GetComponent<Image>();
                        if (img == null) img = Undo.AddComponent<Image>(btnT.gameObject);
                        img.raycastTarget = true;
                        ApplyVRCUIMaterial(img);

                        img.color = Color.clear;

                        Button button = btnT.GetComponent<Button>();
                        if (button == null) button = Undo.AddComponent<Button>(btnT.gameObject);

                        var btnNav = button.navigation;
                        btnNav.mode = Navigation.Mode.None;
                        button.navigation = btnNav;
                        button.transition = Selectable.Transition.None;

                        UnityEditor.GameObjectUtility.RemoveMonoBehavioursWithMissingScript(btnT.gameObject);

                        // Hard bind to UdonBehaviour.SendCustomEvent(string)
                        SetOnClickSendCustomEventPersistent(button, targetUdonBehaviour, eventName);
                    }
                }
            }

            // The hit rects are Color.clear Images (and a transparent slider or URL field background): they draw nothing but
            // still put a quad into the canvas batch on every rebuild unless their CanvasRenderer culls transparent meshes
            // (1.2.0). Visible graphics are unaffected.
            foreach (var cr in canvasRoot.GetComponentsInChildren<CanvasRenderer>(true))
            {
                if (cr.cullTransparentMesh) continue;
                Undo.RecordObject(cr, "Cull Transparent Mesh");
                cr.cullTransparentMesh = true;
                EditorUtility.SetDirty(cr);
            }

            // Bind screen group GameObjects array to the controller's _screenGroups field.
            TryBindControllerFieldGameObjectArray(targetScreenController, "_screenGroups", screenGroupGOs.ToArray(), logVerbose, renderQuadRenderer);

            // Bake all atlas data (UV rects, screen/frame indices) into serialized fields on the controller.
            BindBakedAtlasData(layout, root, targetScreenController, logVerbose, renderQuadRenderer);

            EditorUtility.SetDirty(canvasRoot.gameObject);
            EditorSceneManager.MarkSceneDirty(canvasRoot.gameObject.scene);
            return true;
        }

        private static void TryBindControllerFieldGameObjectArray(Component targetScreenController, string fieldName, GameObject[] values, bool logVerbose, UnityEngine.Object context)
        {
            if (values == null || values.Length == 0) return;

            Component bindTarget = FindBestBindingTarget(targetScreenController, fieldName);
            if ((UnityEngine.Object)bindTarget == null)
            {
                if (logVerbose)
                    Debug.LogWarning($"{LogTag} Controller field not found: '{fieldName}' on {targetScreenController?.GetType().Name}", context);
                return;
            }

            try
            {
                var so = new SerializedObject(bindTarget);
                var prop = so.FindProperty(fieldName);

                if (prop == null)
                {
                    if (logVerbose)
                        Debug.LogWarning($"{LogTag} Controller field not found: '{fieldName}' on {bindTarget.GetType().Name}", context);
                    return;
                }

                if (!prop.isArray)
                {
                    if (logVerbose)
                        Debug.LogWarning($"{LogTag} Controller field '{fieldName}' on {bindTarget.GetType().Name} is not an array.", context);
                    return;
                }

                prop.arraySize = values.Length;
                for (int i = 0; i < values.Length; i++)
                    prop.GetArrayElementAtIndex(i).objectReferenceValue = values[i];

                so.ApplyModifiedPropertiesWithoutUndo();
                EditorUtility.SetDirty(bindTarget);

                if (logVerbose)
                    Debug.Log($"{LogTag} Bound {values.Length} screen groups to '{fieldName}'", context);
            }
            catch (Exception ex)
            {
                Debug.LogException(ex, context);
            }
        }

        // -------------------- Baked atlas data binding --------------------

        private static void BindBakedAtlasData(OTTUIAtlasLayout layout, Root root, Component targetScreenController, bool logVerbose, UnityEngine.Object context)
        {
            if (root?.screens == null) return;

            var allUVRects = new List<Vector4>();
            var offsets    = new List<int>();
            var names      = new List<string>();

            foreach (var s in root.screens)
            {
                if (s == null) continue;
                offsets.Add(allUVRects.Count);
                names.Add(s.name ?? "");
                if (s.frames != null)
                {
                    foreach (var f in s.frames)
                    {
                        if (f == null) continue;
                        allUVRects.Add(f.uvRect);
                    }
                }
            }

            TryBindControllerFieldVector4Array(targetScreenController, "_allFrameUVRects",    allUVRects.ToArray(), logVerbose, context);
            TryBindControllerFieldIntArray    (targetScreenController, "_screenFrameOffsets", offsets.ToArray(),    logVerbose, context);
            TryBindControllerFieldStringArray (targetScreenController, "_screenNames",        names.ToArray(),      logVerbose, context);

            ResolveAndBindNamedIndices(layout, root, targetScreenController, logVerbose, context);
        }

        private static void ResolveAndBindNamedIndices(OTTUIAtlasLayout layout, Root root, Component targetScreenController, bool logVerbose, UnityEngine.Object context)
        {
            if (layout?.screens == null) return;

            // Indices are compacted over bakeable screens / enabled frames only, matching both the
            // internal Root arrays (_screenGroups/_screenFrameOffsets/_allFrameUVRects) and the field
            // declarations emitted by the script baker. Disabled entries take no slot. Excluded
            // screens/frames get their (possibly still declared) index fields reset to -1 so a canvas
            // rebuild alone -- before the script is re-baked -- leaves the generated script's
            // SetActiveByIndex guard effective instead of indexing the shrunken arrays out of range.
            int screenIdx = 0;
            foreach (var screen in layout.screens)
            {
                if (screen == null) continue;

                string screenFieldName = DeriveFieldName(screen.fieldName, screen.name) + "ScreenIndex";

                if (!OTTUIAtlasBaker.IsScreenBakeable(screen))
                {
                    TryBindControllerFieldInt(targetScreenController, screenFieldName, -1, logVerbose, context);
                    if (screen.frames != null)
                        foreach (var frame in screen.frames)
                            if (frame != null)
                                TryBindControllerFieldInt(targetScreenController, DeriveFieldName(frame.fieldName, frame.name) + "FrameIndex", -1, logVerbose, context);
                    continue;
                }

                TryBindControllerFieldInt(targetScreenController, screenFieldName, screenIdx, logVerbose, context);

                if (screen.frames != null)
                {
                    int frameIdx = 0;
                    foreach (var frame in screen.frames)
                    {
                        if (frame == null) continue;
                        string frameFieldName = DeriveFieldName(frame.fieldName, frame.name) + "FrameIndex";
                        if (!frame.enabled)
                        {
                            TryBindControllerFieldInt(targetScreenController, frameFieldName, -1, logVerbose, context);
                            continue;
                        }
                        TryBindControllerFieldInt(targetScreenController, frameFieldName, frameIdx, logVerbose, context);
                        frameIdx++;
                    }
                }

                screenIdx++;
            }

            if (logVerbose)
                Debug.Log($"{LogTag} Bound screen/frame indices for {layout.screens.Count} screens via field name convention.", context);
        }

        private static string DeriveFieldName(string fieldNameOverride, string name)
        {
            return !string.IsNullOrWhiteSpace(fieldNameOverride)
                ? fieldNameOverride.Trim()
                : ToCamelCaseFieldName(name);
        }

        private static string ToCamelCaseFieldName(string s)
        {
            if (string.IsNullOrWhiteSpace(s)) return s ?? string.Empty;
            var parts = s.Trim().Split(new[] { ' ', '-', '_' }, System.StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 0) return string.Empty;
            var sb = new System.Text.StringBuilder();
            for (int i = 0; i < parts.Length; i++)
            {
                var p = parts[i];
                sb.Append(i == 0 ? char.ToLower(p[0]) : char.ToUpper(p[0]));
                if (p.Length > 1) sb.Append(p, 1, p.Length - 1);
            }
            return sb.ToString();
        }

        private static string ReadControllerString(Component targetScreenController, string fieldName)
        {
            Component bindTarget = FindBestBindingTarget(targetScreenController, fieldName);
            if ((UnityEngine.Object)bindTarget == null) return null;
            try
            {
                var so = new SerializedObject(bindTarget);
                var prop = so.FindProperty(fieldName);
                if (prop != null && prop.propertyType == SerializedPropertyType.String)
                    return prop.stringValue;
            }
            catch { }
            return null;
        }

        private static int FindInternalScreenIndex(Root root, string name, int fallback)
        {
            if (root?.screens == null || string.IsNullOrEmpty(name)) return fallback;
            for (int i = 0; i < root.screens.Length; i++)
                if (root.screens[i] != null && root.screens[i].name == name) return i;
            return fallback;
        }

        private static int FindInternalFrameIndex(Root root, int screenIdx, string frameName)
        {
            if (root?.screens == null || screenIdx < 0 || screenIdx >= root.screens.Length || string.IsNullOrEmpty(frameName)) return -1;
            var s = root.screens[screenIdx];
            if (s?.frames == null) return -1;
            for (int j = 0; j < s.frames.Length; j++)
                if (s.frames[j] != null && s.frames[j].name == frameName) return j;
            return -1;
        }

        private static void TryBindControllerFieldInt(Component targetScreenController, string fieldName, int value, bool logVerbose, UnityEngine.Object context)
        {
            Component bindTarget = FindBestBindingTarget(targetScreenController, fieldName);
            if ((UnityEngine.Object)bindTarget == null)
            {
                if (logVerbose) Debug.LogWarning($"{LogTag} Field not found: '{fieldName}'", context);
                return;
            }
            try
            {
                var so   = new SerializedObject(bindTarget);
                var prop = so.FindProperty(fieldName);
                if (prop == null || prop.propertyType != SerializedPropertyType.Integer) return;
                prop.intValue = value;
                so.ApplyModifiedPropertiesWithoutUndo();
                EditorUtility.SetDirty(bindTarget);
            }
            catch (Exception ex) { Debug.LogException(ex, context); }
        }

        private static void TryBindControllerFieldIntArray(Component targetScreenController, string fieldName, int[] values, bool logVerbose, UnityEngine.Object context)
        {
            Component bindTarget = FindBestBindingTarget(targetScreenController, fieldName);
            if ((UnityEngine.Object)bindTarget == null)
            {
                if (logVerbose) Debug.LogWarning($"{LogTag} Field not found: '{fieldName}'", context);
                return;
            }
            try
            {
                var so   = new SerializedObject(bindTarget);
                var prop = so.FindProperty(fieldName);
                if (prop == null || !prop.isArray) return;
                prop.arraySize = values.Length;
                for (int i = 0; i < values.Length; i++)
                    prop.GetArrayElementAtIndex(i).intValue = values[i];
                so.ApplyModifiedPropertiesWithoutUndo();
                EditorUtility.SetDirty(bindTarget);
            }
            catch (Exception ex) { Debug.LogException(ex, context); }
        }

        private static void TryBindControllerFieldVector4Array(Component targetScreenController, string fieldName, Vector4[] values, bool logVerbose, UnityEngine.Object context)
        {
            Component bindTarget = FindBestBindingTarget(targetScreenController, fieldName);
            if ((UnityEngine.Object)bindTarget == null)
            {
                if (logVerbose) Debug.LogWarning($"{LogTag} Field not found: '{fieldName}'", context);
                return;
            }
            try
            {
                var so   = new SerializedObject(bindTarget);
                var prop = so.FindProperty(fieldName);
                if (prop == null || !prop.isArray) return;
                prop.arraySize = values.Length;
                for (int i = 0; i < values.Length; i++)
                    prop.GetArrayElementAtIndex(i).vector4Value = values[i];
                so.ApplyModifiedPropertiesWithoutUndo();
                EditorUtility.SetDirty(bindTarget);
            }
            catch (Exception ex) { Debug.LogException(ex, context); }
        }

        private static void TryBindControllerFieldStringArray(Component targetScreenController, string fieldName, string[] values, bool logVerbose, UnityEngine.Object context)
        {
            Component bindTarget = FindBestBindingTarget(targetScreenController, fieldName);
            if ((UnityEngine.Object)bindTarget == null)
            {
                if (logVerbose) Debug.LogWarning($"{LogTag} Field not found: '{fieldName}'", context);
                return;
            }
            try
            {
                var so   = new SerializedObject(bindTarget);
                var prop = so.FindProperty(fieldName);
                if (prop == null || !prop.isArray) return;
                prop.arraySize = values.Length;
                for (int i = 0; i < values.Length; i++)
                    prop.GetArrayElementAtIndex(i).stringValue = values[i];
                so.ApplyModifiedPropertiesWithoutUndo();
                EditorUtility.SetDirty(bindTarget);
            }
            catch (Exception ex) { Debug.LogException(ex, context); }
        }

        // -------------------- TMP settings from layout interactable --------------------

        private static bool TryGetStringMember(Type t, object obj, string name, out string value)
        {
            value = null;
            if (t == null || obj == null || string.IsNullOrEmpty(name)) return false;

            try
            {
                var f = t.GetField(name, BF);
                if (f != null && f.FieldType == typeof(string))
                {
                    value = f.GetValue(obj) as string;
                    return true;
                }

                var p = t.GetProperty(name, BF);
                if (p != null && p.CanRead && p.GetIndexParameters().Length == 0 && p.PropertyType == typeof(string))
                {
                    value = p.GetValue(obj, null) as string;
                    return true;
                }
            }
            catch { }

            return false;
        }

        private static void ApplyTmpSettingsFromLayoutInteractable(OTTUIAtlasLayout.Interactable src, TMP_InputField field, bool logVerbose)
        {
            if (src == null || field == null) return;

            object settings = TryGetTmpSettingsObject(src);

            // Ensure hierarchy + bindings exist before we touch TMP components.
            InitializeTMPInputFieldComponents(field);

            if (settings != null)
            {
                // --- Text style (applied directly to the text component, NOT via ApplyTmpSettingsToHierarchy
                //     which would receive the parent options object and fail to find nested fields) ---
                if (TryGetSetting(settings, "textStyle", out object textStyleObj) && textStyleObj is OTTUIAtlasLayout.TMPTextStyle textStyle)
                {
                    if (field.textComponent != null)
                        ApplyTmpTextSettings(textStyle, field.textComponent, logVerbose);

                    // Sync TMP_InputField summary properties with the text style.
                    field.fontAsset  = textStyle.fontAsset;
                    field.pointSize  = textStyle.fontSize;
                    field.caretColor = textStyle.vertexColor;
                }

                if (TryGetSetting<Color>(settings, "selectionColor", out var selectionColor))
                    field.selectionColor = selectionColor;

                // --- Placeholder: resolve component ---
                var ph = field.placeholder as TMP_Text;
                if (ph == null)
                {
                    var phT = field.transform.Find("Placeholder");
                    if (phT != null)
                    {
                        ph = phT.GetComponent<TMP_Text>();
                        if (ph == null) ph = Undo.AddComponent<TextMeshProUGUI>(phT.gameObject);
                        field.placeholder = (Graphic)ph;
                    }
                }

                if (ph != null)
                {
                    // Apply placeholder style (font, color, size, alignment, etc.).
                    if (TryGetSetting(settings, "placeholderStyle", out object phStyleObj) && phStyleObj is OTTUIAtlasLayout.TMPTextStyle placeholderStyle)
                        ApplyTmpTextSettings(placeholderStyle, ph, logVerbose);

                    // Apply placeholder text if set.
                    if (TryGetStringMember(settings.GetType(), settings, "placeholderText", out var placeholderText) && !string.IsNullOrEmpty(placeholderText))
                    {
                        if (!string.IsNullOrEmpty(field.text))
                            field.text = string.Empty;
                        ph.text = placeholderText;
                        ph.enabled = true;

                        if (logVerbose)
                            Debug.Log($"{LogTag} Placeholder text set to '{placeholderText}' on '{field.name}'", field);
                    }

                    ph.ForceMeshUpdate(true, true);
                    EditorUtility.SetDirty(ph);
                }

                // --- Field behaviour ---
                if (TryGetSetting<bool>(settings, "interactable", out bool interactable))
                    field.interactable = interactable;

                if (TryGetSetting<bool>(settings, "readOnly", out bool readOnly))
                    field.readOnly = readOnly;

                if (TryGetSetting<int>(settings, "characterLimit", out int charLimit))
                    field.characterLimit = charLimit;

                if (TryGetSetting<TMP_InputField.LineType>(settings, "lineType", out var lineType))
                    field.lineType = lineType;

                if (TryGetSetting<int>(settings, "lineLimit", out int lineLimit))
                    field.lineLimit = lineLimit;

                if (TryGetSetting<TMP_InputField.ContentType>(settings, "contentType", out var contentType))
                    field.contentType = contentType;

                if (TryGetStringMember(settings.GetType(), settings, "initialText", out var initialText))
                    field.text = initialText;
            }

            // Refresh visuals.
            // TMP throws inside its fallback-glyph lookup when a font/material chain is broken; report the
            // field and keep building instead of aborting with a half-built canvas.
            try
            {
                if (field.placeholder is TMP_Text phText) phText.ForceMeshUpdate(true, true);
                if (field.textComponent != null) field.textComponent.ForceMeshUpdate(true, true);
            }
            catch (System.Exception ex)
            {
                Debug.LogError($"[OTTUICanvasBuildPipeline] TMP mesh update failed on '{field.name}': {ex.Message}");
            }
            field.ForceLabelUpdate();

            EditorUtility.SetDirty(field);

            if (logVerbose)
            {
                var fName = field.fontAsset != null ? field.fontAsset.name : "(null)";
                Debug.Log($"{LogTag} Applied TMP settings from layout on '{field.name}'. font='{fName}', pointSize={field.pointSize}", field);
            }
        }

        private static bool TryGetSetting(object settings, string name, out object value)
        {
            value = null;
            if (settings == null || string.IsNullOrWhiteSpace(name)) return false;

            var t = settings.GetType();

            // Try exact name first
            if (TryGetMemberValue(settings, name, out value))
                return true;

            // Common TMP / Unity serialized variants
            string[] variants =
            {
                $"m_{name}",
                $"m_{char.ToUpper(name[0])}{name.Substring(1)}",
                $"<{name}>k__BackingField"
            };

            foreach (var v in variants)
            {
                if (TryGetMemberValue(settings, v, out value))
                    return true;
            }

            // Case-insensitive fallback
            foreach (var m in t.GetMembers(BF))
            {
                if (!string.Equals(m.Name, name, StringComparison.OrdinalIgnoreCase))
                    continue;

                if (m is System.Reflection.FieldInfo f)
                {
                    value = f.GetValue(settings);
                    return true;
                }

                if (m is System.Reflection.PropertyInfo p && p.CanRead && p.GetIndexParameters().Length == 0)
                {
                    value = p.GetValue(settings, null);
                    return true;
                }
            }

            return false;
        }

        private static bool TryGetSetting<T>(object settings, string name, out T value)
        {
            value = default;

            if (!TryGetSetting(settings, name, out object raw) || raw == null)
                return false;

            if (raw is T tv)
            {
                value = tv;
                return true;
            }

            if (TryConvert(raw, typeof(T), out object converted))
            {
                value = (T)converted;
                return true;
            }

            return false;
        }

        private static object TryGetTmpSettingsObject(OTTUIAtlasLayout.Interactable src)
        {
            if (src == null) return null;

            var t = src.GetType();
            try
            {
                var f = t.GetField("options", BF);
                if (f != null)
                {
                    var v = f.GetValue(src);
                    if (v != null) return v;
                }

                var p = t.GetProperty("options", BF);
                if (p != null && p.CanRead && p.GetIndexParameters().Length == 0)
                {
                    var v = p.GetValue(src, null);
                    if (v != null) return v;
                }
            }
            catch { }

            return null;
        }

        private static void ApplyTmpTextSettings(object settings, TMP_Text text, bool logVerbose)
        {
            if (settings == null || text == null) return; 
            // Try several member names, including common "m_*" / backing-field layouts.
            TryCopyObjectAny(settings, text, "fontAsset", "m_fontAsset", "m_FontAsset", "<fontAsset>k__BackingField", "font", "m_font");
            TryCopyObjectAny(settings, text, "materialPreset", "fontMaterial", "m_fontMaterial", "m_FontMaterial");
            // No material preset: make sure the component carries the font asset's own material, a freshly
            // created TMP text otherwise has no current material and throws on fallback glyphs.
            if (text.font != null && text.fontSharedMaterial == null && text.font.material != null)
                text.fontSharedMaterial = text.font.material;
            TryCopyEnumAny(settings, text, "fontStyle", "m_fontStyle", "m_FontStyle");
            TryCopyFloatAny(settings, text, "fontSize", "m_fontSize", "m_FontSize", "<fontSize>k__BackingField", "pointSize", "m_pointSize", "m_PointSize");
            TryCopyBoolAny(settings, text, "autoSize", "enableAutoSizing", "m_enableAutoSizing", "m_AutoSize");
            if (TryGetSetting<float>(settings, "fontSizeMin", out float fsMin))
                TrySetMemberValue(text, "fontSizeMin", fsMin);
            if (TryGetSetting<float>(settings, "fontSizeMax", out float fsMax))
                TrySetMemberValue(text, "fontSizeMax", fsMax);

            TryCopyColorAny(settings, text, "vertexColor", "color", "m_color", "m_VertexColor");

            TryCopyBoolAny(settings, text, "wordWrapping", "wrapping", "enableWordWrapping", "m_enableWordWrapping");
            TryCopyEnumAny(settings, text, "overflow", "overflowMode", "m_overflowMode");
            TryCopyEnumAny(settings, text, "alignment", "textAlignment");
            TryCopyEnumAny(settings, text, "horizontalMapping");
            TryCopyEnumAny(settings, text, "verticalMapping");

            TryCopyBoolAny(settings, text, "richText", "m_isRichText", "m_richText");
            TryCopyBoolAny(settings, text, "raycastTarget", "m_RaycastTarget"); // we will override later anyway sometimes
            TryCopyBoolAny(settings, text, "maskable", "m_Maskable");
            TryCopyBoolAny(settings, text, "kerning", "enableKerning");
            TryCopyBoolAny(settings, text, "extraPadding");

            // TMP UI niceties
            TryCopyVector4Any(settings, text, "margins", "margin", "m_margin");
            TryCopyObjectAny(settings, text, "spriteAsset");
            TryCopyObjectAny(settings, text, "styleSheet");

            // Inspector label: "Parse Escape Characters" => TMP_Text.parseCtrlCharacters
            if (!TryCopyBoolAny(settings, text, "parseEscapeCharacters", "parseCtrlCharacters"))
                TryCopyBoolAny(settings, text, "parseCtrlCharacters");

            // Inspector label: "Visible Descender" => TMP_Text.useMaxVisibleDescender
            if (!TryCopyBoolAny(settings, text, "visibleDescender", "useMaxVisibleDescender"))
                TryCopyBoolAny(settings, text, "useMaxVisibleDescender");

            // NOTE: do NOT log per-text by default; too spammy.
            _ = logVerbose;
        }

        // --- per-type "Any" copy helpers ---

        private static bool TryCopyFloatAny(object src, object dst, params string[] srcNames)
        {
            foreach (var n in srcNames)
            {
                if (!TryGetMemberValue(src, n, out object v) || v == null) continue;

                float f;
                if (v is float ff) f = ff;
                else if (v is int ii) f = ii;
                else if (v is double dd) f = (float)dd;
                else continue;

                // If source name smells like pointSize, map to fontSize on TMP_Text.
                return TrySetMemberValue(dst, "fontSize", f);
            }
            return false;
        }

        private static bool TryCopyBoolAny(object src, TMP_Text dst, params string[] srcNames)
        {
            foreach (var n in srcNames)
            {
                if (TryGetMemberValue(src, n, out object v) && v is bool b)
                {
                    // Map by "best effort" name
                    if (n.IndexOf("wrap", StringComparison.OrdinalIgnoreCase) >= 0)
                        return TrySetMemberValue(dst, "enableWordWrapping", b);
                    if (n.IndexOf("autosiz", StringComparison.OrdinalIgnoreCase) >= 0)
                        return TrySetMemberValue(dst, "enableAutoSizing", b);
                    if (n.IndexOf("rich", StringComparison.OrdinalIgnoreCase) >= 0)
                        return TrySetMemberValue(dst, "richText", b);
                    if (n.IndexOf("raycast", StringComparison.OrdinalIgnoreCase) >= 0)
                        return TrySetMemberValue(dst, "raycastTarget", b);
                    if (n.IndexOf("mask", StringComparison.OrdinalIgnoreCase) >= 0)
                        return TrySetMemberValue(dst, "maskable", b);
                    if (n.IndexOf("parse", StringComparison.OrdinalIgnoreCase) >= 0)
                        return TrySetMemberValue(dst, "parseCtrlCharacters", b);
                    if (n.IndexOf("descender", StringComparison.OrdinalIgnoreCase) >= 0)
                        return TrySetMemberValue(dst, "useMaxVisibleDescender", b);
                    if (n.IndexOf("kerning", StringComparison.OrdinalIgnoreCase) >= 0)
                        return TrySetMemberValue(dst, "enableKerning", b);

                    // Default: just try set by same name
                    return TrySetMemberValue(dst, n, b);
                }
            }
            return false;
        }

        private static bool TryCopyEnumAny(object src, TMP_Text dst, params string[] srcNames)
        {
            foreach (var n in srcNames)
            {
                if (!TryGetMemberValue(src, n, out object v) || v == null) continue;

                if (n.IndexOf("style", StringComparison.OrdinalIgnoreCase) >= 0)
                    return TrySetMemberValue(dst, "fontStyle", v);
                if (n.IndexOf("overflow", StringComparison.OrdinalIgnoreCase) >= 0)
                    return TrySetMemberValue(dst, "overflowMode", v);

                return TrySetMemberValue(dst, n, v);
            }
            return false;
        }

        private static bool TryCopyColorAny(object src, TMP_Text dst, params string[] srcNames)
        {
            foreach (var n in srcNames)
            {
                if (TryGetMemberValue(src, n, out object v) && v is Color c)
                    return TrySetMemberValue(dst, "color", c);
            }
            return false;
        }

        private static bool TryCopyVector4Any(object src, TMP_Text dst, params string[] srcNames)
        {
            foreach (var n in srcNames)
            {
                if (TryGetMemberValue(src, n, out object v) && v is Vector4 vv)
                    return TrySetMemberValue(dst, "margin", vv);
            }
            return false;
        }

        private static bool TryCopyObjectAny(object src, TMP_Text dst, params string[] srcNames)
        {
            foreach (var n in srcNames)
            {
                if (!TryGetMemberValue(src, n, out object v) || v == null) continue;

                // font asset
                if (v is TMP_FontAsset fa)
                {
                    dst.font = fa;
                    return true;
                }

                // material
                if (v is Material mat)
                {
                    dst.fontMaterial = mat;
                    return true;
                }

                // generic fall back
                if (n.IndexOf("material", StringComparison.OrdinalIgnoreCase) >= 0)
                    return TrySetMemberValue(dst, "fontMaterial", v);

                return TrySetMemberValue(dst, n, v);
            }
            return false;
        }

        private static bool TryGetMemberValue(object obj, string name, out object value)
        {
            value = null;
            if (obj == null || string.IsNullOrEmpty(name)) return false;

            var t = obj.GetType();

            var f = t.GetField(name, BF);
            if (f != null)
            {
                value = f.GetValue(obj);
                return true;
            }

            var p = t.GetProperty(name, BF);
            if (p != null && p.CanRead && p.GetIndexParameters().Length == 0)
            {
                value = p.GetValue(obj, null);
                return true;
            }

            return false;
        }

        private static bool TrySetMemberValue(object obj, string name, object value)
        {
            if (obj == null || string.IsNullOrEmpty(name)) return false;

            var t = obj.GetType();

            var f = t.GetField(name, BF);
            if (f != null)
            {
                if (TryConvert(value, f.FieldType, out object cv))
                {
                    f.SetValue(obj, cv);
                    return true;
                }
                return false;
            }

            var p = t.GetProperty(name, BF);
            if (p != null && p.CanWrite && p.GetIndexParameters().Length == 0)
            {
                if (TryConvert(value, p.PropertyType, out object cv))
                {
                    p.SetValue(obj, cv, null);
                    return true;
                }
                return false;
            }

            return false;
        }

        private static bool TryConvert(object value, Type targetType, out object converted)
        {
            converted = null;
            if (targetType == null) return false;

            if (value == null)
            {
                if (!targetType.IsValueType || Nullable.GetUnderlyingType(targetType) != null)
                {
                    converted = null;
                    return true;
                }
                return false;
            }

            var vType = value.GetType();
            if (targetType.IsAssignableFrom(vType))
            {
                converted = value;
                return true;
            }

            if (targetType.IsEnum)
            {
                try
                {
                    if (value is string s)
                    {
                        converted = Enum.Parse(targetType, s, true);
                        return true;
                    }
                    if (value is int i)
                    {
                        converted = Enum.ToObject(targetType, i);
                        return true;
                    }
                }
                catch { }
            }

            try
            {
                converted = Convert.ChangeType(value, targetType);
                return true;
            }
            catch
            {
                return false;
            }
        }

        // -------------------- existing code continues (unchanged) --------------------

        private static void InitializeTMPInputFieldComponents(TMP_InputField input)
        {
            if (input == null) return;

            Transform textAreaT = input.transform.Find("Text Area");
            if ((UnityEngine.Object)textAreaT == null)
            {
                GameObject taGO = new GameObject("Text Area", typeof(RectTransform), typeof(RectMask2D));
                Undo.RegisterCreatedObjectUndo(taGO, "Create TMP Text Area");
                taGO.transform.SetParent(input.transform, false);

                var taRT = taGO.GetComponent<RectTransform>();
                taRT.anchorMin = Vector2.zero;
                taRT.anchorMax = Vector2.one;
                taRT.pivot = new Vector2(0.5f, 0.5f);
                taRT.anchoredPosition = Vector2.zero;
                taRT.sizeDelta = Vector2.zero;

                textAreaT = taGO.transform;
            }

            var viewportRT = textAreaT.GetComponent<RectTransform>();
            if (input.textViewport == null)
                input.textViewport = viewportRT;

            Transform textT = textAreaT.Find("Text");
            if ((UnityEngine.Object)textT == null)
            {
                GameObject textGO = new GameObject("Text", typeof(RectTransform));
                Undo.RegisterCreatedObjectUndo(textGO, "Create TMP Text");
                textGO.transform.SetParent(textAreaT, false);

                var rt = textGO.GetComponent<RectTransform>();
                rt.anchorMin = Vector2.zero;
                rt.anchorMax = Vector2.one;
                rt.pivot = new Vector2(0.5f, 0.5f);
                rt.anchoredPosition = Vector2.zero;
                rt.sizeDelta = Vector2.zero;

                var tmp = Undo.AddComponent<TextMeshProUGUI>(textGO);
                tmp.text = "";
                tmp.raycastTarget = true;

                textT = textGO.transform;
            }

            Transform phT = input.transform.Find("Placeholder");
            if ((UnityEngine.Object)phT == null)
            {
                GameObject phGO = new GameObject("Placeholder", typeof(RectTransform));
                Undo.RegisterCreatedObjectUndo(phGO, "Create TMP Placeholder");
                phGO.transform.SetParent(input.transform, false);

                var rt = phGO.GetComponent<RectTransform>();
                rt.anchorMin = Vector2.zero;
                rt.anchorMax = Vector2.one;
                rt.pivot = new Vector2(0.5f, 0.5f);
                rt.anchoredPosition = Vector2.zero;
                rt.sizeDelta = Vector2.zero;

                var tmp = Undo.AddComponent<TextMeshProUGUI>(phGO);
                tmp.text = "";
                tmp.raycastTarget = true;

                phT = phGO.transform;
            }

            var textTMP = textT.GetComponent<TextMeshProUGUI>();
            var phTMP = phT.GetComponent<TextMeshProUGUI>();
            if (phTMP == null) phTMP = Undo.AddComponent<TextMeshProUGUI>(phT.gameObject);

            if (textTMP != null) input.textComponent = textTMP;
            input.placeholder = phTMP;

            if (phTMP != null)
            {
                phTMP.enabled = true;
                phTMP.raycastTarget = true;
            }

            if (input.targetGraphic == null)
            {
                var g = input.GetComponent<Graphic>();
                if (g != null) input.targetGraphic = g;
            }

            EditorUtility.SetDirty(input);
        }

        private static UnityEngine.Object ResolveUdonBehaviourObject(Component targetScreenController, bool logVerbose, UnityEngine.Object context)
        {
            if ((UnityEngine.Object)targetScreenController == null) return null;

            var tscType = targetScreenController.GetType();
            if (tscType != null && tscType.FullName == "VRC.Udon.UdonBehaviour")
                return targetScreenController;

            Type udonType =
                Type.GetType("VRC.Udon.UdonBehaviour, VRC.Udon") ??
                Type.GetType("VRC.Udon.UdonBehaviour") ??
                AppDomain.CurrentDomain.GetAssemblies()
                    .SelectMany(a =>
                    {
                        try { return a.GetTypes(); } catch { return Array.Empty<Type>(); }
                    })
                    .FirstOrDefault(x => x != null && x.FullName == "VRC.Udon.UdonBehaviour");

            if (udonType == null)
            {
                if (logVerbose)
                    Debug.LogWarning(LogTag + " Could not resolve type VRC.Udon.UdonBehaviour. Button events may be stripped by VRChat.", context);
                return null;
            }

            var go = targetScreenController.gameObject;
            if ((UnityEngine.Object)go == null) return null;

            var udon = go.GetComponent(udonType);
            if ((UnityEngine.Object)udon == null)
            {
                var t = go.transform;
                while ((UnityEngine.Object)t != null)
                {
                    udon = t.GetComponent(udonType);
                    if ((UnityEngine.Object)udon != null) break;
                    t = t.parent;
                }
            }

            if ((UnityEngine.Object)udon == null && logVerbose)
                Debug.LogWarning(LogTag + " targetScreenController GameObject has no UdonBehaviour component. OnClick cannot be wired to SendCustomEvent.", context);

            return udon;
        }

        // Cached VRChat UI material -- reused across all Image components in a build pass.
        private static Material s_vrcUIMaterial;

        private static Material GetVRCUIMaterial()
        {
            if (s_vrcUIMaterial != null) return s_vrcUIMaterial;

            s_vrcUIMaterial = AssetDatabase.LoadAssetAtPath<Material>(
                "Packages/com.vrchat.worlds/Editor/VRCSDK/SDK3/VRCSuperSampledUIMaterial.mat");

            return s_vrcUIMaterial;
        }

        private static void ApplyVRCUIMaterial(Image img)
        {
            if (img == null) return;
            var mat = GetVRCUIMaterial();
            if (mat != null) img.material = mat;
        }

        private static void PrepareCanvasStructure(GameObject root, bool logVerbose)
        {
            Canvas canvas = root.GetComponent<Canvas>();
            if (canvas == null) canvas = Undo.AddComponent<Canvas>(root);
            canvas.renderMode = RenderMode.WorldSpace;

            CanvasScaler scaler = root.GetComponent<CanvasScaler>();
            if (scaler == null) scaler = Undo.AddComponent<CanvasScaler>(root);

            scaler.uiScaleMode = CanvasScaler.ScaleMode.ConstantPixelSize;
            scaler.scaleFactor = 1f;
            scaler.referencePixelsPerUnit = 1f;

            GraphicRaycaster gr = root.GetComponent<GraphicRaycaster>();
            if (gr == null) gr = Undo.AddComponent<GraphicRaycaster>(root);

            ValidateAndAttachVRCUIShape(root, logVerbose);
        }

        private static void ValidateAndAttachVRCUIShape(GameObject go, bool logVerbose)
        {
            Type t =
                Type.GetType("VRC.SDK3.Components.VRC_UIShape, VRCSDK3") ??
                Type.GetType("VRC.SDK3.Components.VRC_UIShape") ??
                Type.GetType("VRC.SDK3.Components.VRCUIShape, VRCSDK3") ??
                Type.GetType("VRC.SDK3.Components.VRCUIShape") ??
                Type.GetType("VRC.SDK3.Components.VRCUiShape") ??
                Type.GetType("VRC_UIShape") ??
                Type.GetType("VRCUIShape") ??
                Type.GetType("VRCUiShape");

            if (t == null)
            {
                t = AppDomain.CurrentDomain.GetAssemblies()
                    .SelectMany(a =>
                    {
                        try { return a.GetTypes(); } catch { return Array.Empty<Type>(); }
                    })
                    .FirstOrDefault(x =>
                        x != null &&
                        (x.FullName == "VRC.SDK3.Components.VRC_UIShape" ||
                         x.FullName == "VRC.SDK3.Components.VRCUIShape" ||
                         x.FullName == "VRC.SDK3.Components.VRCUiShape" ||
                         ((x.Name == "VRC_UIShape" || x.Name == "VRCUIShape" || x.Name == "VRCUiShape") &&
                          (x.Namespace == null || x.Namespace.StartsWith("VRC", StringComparison.Ordinal))) ||
                         (x.FullName != null &&
                          (x.FullName.EndsWith(".VRC_UIShape", StringComparison.Ordinal) ||
                           x.FullName.EndsWith(".VRCUIShape", StringComparison.Ordinal) ||
                           x.FullName.EndsWith(".VRCUiShape", StringComparison.Ordinal)))));
            }

            if (t == null)
            {
                if (logVerbose)
                    Debug.LogWarning(LogTag + " VRC_UIShape type not found. Add it manually if raycasting fails in VRChat.", go);
                return;
            }

            if (go.GetComponent(t) == null)
            {
                Undo.AddComponent(go, t);
                if (logVerbose) Debug.Log(LogTag + " Added VRC_UIShape.", go);
            }
        }

        private static Transform GetOrCreateRectChild(Transform parent, string name)
        {
            Transform t = parent.Find(name);
            if ((UnityEngine.Object)t != null) return t;

            GameObject go = new GameObject(name, typeof(RectTransform));
            Undo.RegisterCreatedObjectUndo(go, "Create " + name);
            go.transform.SetParent(parent, false);

            RectTransform rt = go.GetComponent<RectTransform>();
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.pivot = new Vector2(0.5f, 0.5f);
            rt.anchoredPosition = Vector2.zero;
            rt.sizeDelta = Vector2.zero;

            return go.transform;
        }

        private static Transform GetOrCreateUIButton(Transform parent, string name)
        {
            Transform t = parent.Find(name);
            if ((UnityEngine.Object)t != null) return t;

            GameObject go = new GameObject(name, typeof(RectTransform));
            Undo.RegisterCreatedObjectUndo(go, "Create UIButton " + name);
            go.transform.SetParent(parent, false);

            RectTransform rt = go.GetComponent<RectTransform>();
            rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0.5f);
            rt.pivot = new Vector2(0.5f, 0.5f);

            return go.transform;
        }

        private static Transform GetOrCreateUIInputField(Transform parent, string name)
        {
            Transform t = parent.Find(name);
            if ((UnityEngine.Object)t != null) return t;

            GameObject go = new GameObject(name, typeof(RectTransform));
            Undo.RegisterCreatedObjectUndo(go, "Create UIInputField " + name);
            go.transform.SetParent(parent, false);

            RectTransform rt = go.GetComponent<RectTransform>();
            rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0.5f);
            rt.pivot = new Vector2(0.5f, 0.5f);

            return go.transform;
        }

        private static Transform GetOrCreateUIOutputField(Transform parent, string name)
        {
            Transform t = parent.Find(name);
            if ((UnityEngine.Object)t != null) return t;

            GameObject go = new GameObject(name, typeof(RectTransform));
            Undo.RegisterCreatedObjectUndo(go, "Create UIOutputField " + name);
            go.transform.SetParent(parent, false);

            RectTransform rt = go.GetComponent<RectTransform>();
            rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0.5f);
            rt.pivot = new Vector2(0.5f, 0.5f);

            return go.transform;
        }

        private static Transform GetOrCreateUIScrollbar(Transform parent, string name)
        {
            Transform t = parent.Find(name);
            if ((UnityEngine.Object)t != null) return t;

            GameObject go = new GameObject(name, typeof(RectTransform));
            Undo.RegisterCreatedObjectUndo(go, "Create UIScrollbar " + name);
            go.transform.SetParent(parent, false);

            RectTransform rt = go.GetComponent<RectTransform>();
            rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0.5f);
            rt.pivot = new Vector2(0.5f, 0.5f);

            return go.transform;
        }

        /// <summary>
        /// Removes the canvas object of an interactable that had another type in the last build: Unity allows one Selectable
        /// per object, and the settings of an output field would keep an input field from being used.
        /// </summary>
        private static void RemoveIfOtherType(Transform screenGroup, string name, Type selectable, bool editable = false)
        {
            Transform t = screenGroup.Find(name);
            if ((UnityEngine.Object)t == null) return;
            var found = t.GetComponent<Selectable>();
            if (found == null) return;
            bool wasOutputField = editable && t.TryGetComponent(out Image image) && !image.enabled;
            if (found.GetType() == selectable && !wasOutputField) return;
            Undo.DestroyObjectImmediate(t.gameObject);
        }

        // -------- Scrollbar --------
        // A live uGUI Scrollbar: a transparent (or tinted) hit rect and a handle that covers a share of its length. The value
        // runs from 0 at the left or bottom to 1. Every change fires SendCustomEvent(eventName); the controller reads
        // <interactableName>_Scrollbar.value.
        private static void BuildScrollbar(Transform screenGroup, string interactableName, Interactable it, bool horizontal, Vector2 pos, Vector2 size,
                                           UnityEngine.Object targetUdonBehaviour, Component targetScreenController, string eventName,
                                           bool logVerbose, UnityEngine.Object context)
        {
            var opts = it.layoutSource?.options as OTTUIAtlasLayout.ScrollOptions ?? new OTTUIAtlasLayout.ScrollOptions();

            Transform scT = GetOrCreateUIScrollbar(screenGroup, interactableName);
            RectTransform rt = scT.GetComponent<RectTransform>();
            rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0.5f);
            rt.pivot = new Vector2(0.5f, 0.5f);
            rt.anchoredPosition = pos;
            rt.sizeDelta = size;

            Image bg = scT.GetComponent<Image>();
            if (bg == null) bg = Undo.AddComponent<Image>(scT.gameObject);
            bg.sprite = null;
            bg.color = opts.backgroundColor;
            bg.raycastTarget = true;
            ApplyVRCUIMaterial(bg);

            RectTransform handle = GetOrCreateSliderPart(scT, "Handle");
            handle.anchoredPosition = Vector2.zero;
            handle.sizeDelta = Vector2.zero;
            Image handleImg = handle.GetComponent<Image>();
            if (handleImg == null) handleImg = Undo.AddComponent<Image>(handle.gameObject);
            handleImg.sprite = null;
            handleImg.color = opts.handleColor;
            handleImg.raycastTarget = true;
            ApplyVRCUIMaterial(handleImg);

            Scrollbar sb = scT.GetComponent<Scrollbar>();
            if (sb == null) sb = Undo.AddComponent<Scrollbar>(scT.gameObject);
            sb.handleRect = handle;
            sb.targetGraphic = handleImg;
            sb.direction = horizontal ? Scrollbar.Direction.LeftToRight : Scrollbar.Direction.BottomToTop;
            sb.size = Mathf.Clamp(opts.handleSize01, 0.02f, 1f);
            sb.numberOfSteps = opts.steps > 1 ? opts.steps : 0;
            sb.SetValueWithoutNotify(Mathf.Clamp01(opts.defaultValue01));
            var nav = sb.navigation;
            nav.mode = Navigation.Mode.None;
            sb.navigation = nav;
            sb.transition = Selectable.Transition.None;

            UnityEditor.GameObjectUtility.RemoveMonoBehavioursWithMissingScript(scT.gameObject);

            BindPersistentSendCustomEvent(sb, "m_OnValueChanged", targetUdonBehaviour, eventName);

            // Bind controller field: private Scrollbar <interactableName>_Scrollbar;
            TryBindControllerField(targetScreenController, interactableName + "_Scrollbar", sb, logVerbose, context);
            EditorUtility.SetDirty(sb);
        }

        // -------- Slider --------
        // A live uGUI Slider: transparent (or tinted) hit rect, a fill that grows from the start edge and a handle centred
        // on the end of the fill. Sizes in SliderOptions are atlas pixels, converted with the interactable's own px -> unit
        // scale. Every value change fires SendCustomEvent(eventName); the controller reads <interactableName>_Slider.value.
        private static void BuildSlider(Transform screenGroup, string interactableName, Interactable it, Vector2 pos, Vector2 size,
                                        UnityEngine.Object targetUdonBehaviour, Component targetScreenController, string eventName,
                                        bool logVerbose, UnityEngine.Object context)
        {
            var opts = it.layoutSource?.options as OTTUIAtlasLayout.SliderOptions ?? new OTTUIAtlasLayout.SliderOptions();
            var rectPx = it.layoutSource != null ? it.layoutSource.rectPx : new RectInt(0, 0, 1, 1);
            float unitsPerPxX = rectPx.width  > 0 ? size.x / rectPx.width  : 1f;
            float unitsPerPxY = rectPx.height > 0 ? size.y / rectPx.height : 1f;
            bool horizontal = opts.direction == OTTUIAtlasLayout.SliderDirection.LeftToRight ||
                              opts.direction == OTTUIAtlasLayout.SliderDirection.RightToLeft;
            float along  = horizontal ? unitsPerPxX : unitsPerPxY;
            float across = horizontal ? unitsPerPxY : unitsPerPxX;

            Transform slT = GetOrCreateUIButton(screenGroup, interactableName);
            RectTransform rt = slT.GetComponent<RectTransform>();
            rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0.5f);
            rt.pivot = new Vector2(0.5f, 0.5f);
            rt.anchoredPosition = pos;
            rt.sizeDelta = size;

            Image bg = slT.GetComponent<Image>();
            if (bg == null) bg = Undo.AddComponent<Image>(slT.gameObject);
            bg.sprite = null;
            bg.color = opts.backgroundColor;      // transparent by default, still a raycast target
            bg.raycastTarget = true;
            ApplyVRCUIMaterial(bg);

            RectTransform fillArea = GetOrCreateSliderPart(slT, "Fill Area");
            SetAcross(fillArea, horizontal, opts.fillThicknessPx > 0 ? opts.fillThicknessPx * across : 0f);
            RectTransform fill = GetOrCreateSliderPart(fillArea, "Fill");
            fill.anchorMin = Vector2.zero;
            fill.anchorMax = Vector2.one;
            fill.sizeDelta = Vector2.zero;
            fill.anchoredPosition = Vector2.zero;
            Image fillImg = fill.GetComponent<Image>();
            if (fillImg == null) fillImg = Undo.AddComponent<Image>(fill.gameObject);
            fillImg.sprite = null;
            fillImg.color = opts.fillColor;
            fillImg.raycastTarget = true;
            ApplyVRCUIMaterial(fillImg);

            // No end padding: the handle centre sits exactly on the end of the fill (it overhangs by half its length at 0 and 1).
            // uGUI's Slider drives the handle's anchors to the full cross size of its container, so the handle thickness is
            // the thickness of that container (a centred band, like the fill area); the handle only gets its length.
            float hl = Mathf.Max(1f, opts.handleLengthPx * along);
            float ht = opts.handleThicknessPx > 0 ? opts.handleThicknessPx * across : 0f;
            RectTransform handleArea = GetOrCreateSliderPart(slT, "Handle Slide Area");
            SetAcross(handleArea, horizontal, ht);
            RectTransform handle = GetOrCreateSliderPart(handleArea, "Handle");
            if (horizontal)
            {
                handle.anchorMin = new Vector2(0f, 0f);
                handle.anchorMax = new Vector2(0f, 1f);
                handle.sizeDelta = new Vector2(hl, 0f);
            }
            else
            {
                handle.anchorMin = new Vector2(0f, 0f);
                handle.anchorMax = new Vector2(1f, 0f);
                handle.sizeDelta = new Vector2(0f, hl);
            }
            handle.anchoredPosition = Vector2.zero;
            Image handleImg = handle.GetComponent<Image>();
            if (handleImg == null) handleImg = Undo.AddComponent<Image>(handle.gameObject);
            handleImg.sprite = null;
            handleImg.color = opts.handleColor;
            handleImg.raycastTarget = true;
            ApplyVRCUIMaterial(handleImg);
            handle.gameObject.SetActive(opts.showHandle);

            Slider slider = slT.GetComponent<Slider>();
            if (slider == null) slider = Undo.AddComponent<Slider>(slT.gameObject);
            slider.fillRect = fill;
            slider.handleRect = opts.showHandle ? handle : null;   // without a handle the fill container maps clicks
            slider.targetGraphic = opts.showHandle ? (Graphic)handleImg : bg;
            slider.direction = (Slider.Direction)(int)opts.direction;   // SliderDirection mirrors Slider.Direction
            float lo = Mathf.Min(opts.minValue, opts.maxValue), hi = Mathf.Max(opts.minValue, opts.maxValue);
            slider.minValue = lo;
            slider.maxValue = hi;
            slider.wholeNumbers = opts.wholeNumbers;
            slider.SetValueWithoutNotify(Mathf.Clamp(opts.defaultValue, lo, hi));
            var nav = slider.navigation;
            nav.mode = Navigation.Mode.None;
            slider.navigation = nav;
            slider.transition = Selectable.Transition.None;

            UnityEditor.GameObjectUtility.RemoveMonoBehavioursWithMissingScript(slT.gameObject);

            BindPersistentSendCustomEvent(slider, "m_OnValueChanged", targetUdonBehaviour, eventName);

            // Bind controller field: private Slider <interactableName>_Slider;
            TryBindControllerField(targetScreenController, interactableName + "_Slider", slider, logVerbose, context);
            EditorUtility.SetDirty(slider);
        }

        private static RectTransform GetOrCreateSliderPart(Transform parent, string name)
        {
            Transform t = parent.Find(name);
            if ((UnityEngine.Object)t == null)
            {
                GameObject go = new GameObject(name, typeof(RectTransform));
                Undo.RegisterCreatedObjectUndo(go, "Create Slider " + name);
                go.transform.SetParent(parent, false);
                t = go.transform;
            }
            var rt = t.GetComponent<RectTransform>();
            rt.pivot = new Vector2(0.5f, 0.5f);
            return rt;
        }

        // Full length along the slider axis; across it either the full rect (thickness 0) or a centred band.
        private static void SetAcross(RectTransform rt, bool horizontal, float thickness)
        {
            bool band = thickness > 0f;
            if (horizontal)
            {
                rt.anchorMin = new Vector2(0f, band ? 0.5f : 0f);
                rt.anchorMax = new Vector2(1f, band ? 0.5f : 1f);
                rt.sizeDelta = new Vector2(0f, band ? thickness : 0f);
            }
            else
            {
                rt.anchorMin = new Vector2(band ? 0.5f : 0f, 0f);
                rt.anchorMax = new Vector2(band ? 0.5f : 1f, 1f);
                rt.sizeDelta = new Vector2(band ? thickness : 0f, 0f);
            }
            rt.anchoredPosition = Vector2.zero;
        }

        // -------- URL input field --------
        // VRChat turns a link a player types or pastes into a VRCUrl only through a VRCUrlInputField. It is a Selectable with
        // legacy uGUI Text (not TMP), so the field gets a Text and a Placeholder child sized from UrlInputFieldOptions in
        // atlas pixels. The SDK type is resolved by name, like VRC_UIShape, and its own members are set by serialized name.
        private const string VRChatInconsolataPath = "Packages/com.vrchat.worlds/Runtime/Udon/Fonts/Inconsolata-Regular.ttf";
        private static Type s_urlInputFieldType;

        private static Type GetVRCUrlInputFieldType()
        {
            if (s_urlInputFieldType != null) return s_urlInputFieldType;
            s_urlInputFieldType =
                Type.GetType("VRC.SDK3.Components.VRCUrlInputField, VRCSDK3") ??
                AppDomain.CurrentDomain.GetAssemblies()
                    .SelectMany(a =>
                    {
                        try { return a.GetTypes(); } catch { return Array.Empty<Type>(); }
                    })
                    .FirstOrDefault(x => x != null && x.FullName == "VRC.SDK3.Components.VRCUrlInputField");
            return s_urlInputFieldType;
        }

        private static void BuildUrlInputField(Transform screenGroup, string interactableName, Interactable it, Vector2 pos, Vector2 size,
                                               UnityEngine.Object targetUdonBehaviour, Component targetScreenController, string eventName,
                                               string fieldName, bool logVerbose, UnityEngine.Object context)
        {
            Type fieldType = GetVRCUrlInputFieldType();
            if (fieldType == null || !typeof(Selectable).IsAssignableFrom(fieldType))
            {
                Debug.LogError($"{LogTag} VRC.SDK3.Components.VRCUrlInputField not found (VRChat Worlds SDK); URL field '{interactableName}' skipped.", context);
                return;
            }

            var opts = it.layoutSource?.options as OTTUIAtlasLayout.UrlInputFieldOptions ?? new OTTUIAtlasLayout.UrlInputFieldOptions();
            var rectPx = it.layoutSource != null ? it.layoutSource.rectPx : new RectInt(0, 0, 1, 1);
            float unitsPerPxX = rectPx.width  > 0 ? size.x / rectPx.width  : 1f;
            float unitsPerPxY = rectPx.height > 0 ? size.y / rectPx.height : 1f;

            Transform fT = GetOrCreateUIButton(screenGroup, interactableName);
            RectTransform rt = fT.GetComponent<RectTransform>();
            rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0.5f);
            rt.pivot = new Vector2(0.5f, 0.5f);
            rt.anchoredPosition = pos;
            rt.sizeDelta = size;

            Image bg = fT.GetComponent<Image>();
            if (bg == null) bg = Undo.AddComponent<Image>(fT.gameObject);
            bg.sprite = null;
            bg.color = opts.backgroundColor;      // transparent by default, still a raycast target
            bg.raycastTarget = true;
            ApplyVRCUIMaterial(bg);

            Font font = opts.font;
            if (font == null) font = AssetDatabase.LoadAssetAtPath<Font>(VRChatInconsolataPath);
            if (font == null) font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            int fontSize = Mathf.Max(1, Mathf.RoundToInt(opts.fontSizePx * unitsPerPxY));
            var inset = new Vector2(opts.paddingPx.x * unitsPerPxX, opts.paddingPx.y * unitsPerPxY);
            Text text = GetOrCreateUrlFieldText(fT, "Text", inset, font, fontSize, opts.textColor, FontStyle.Normal, opts.alignment, "");
            Text hint = GetOrCreateUrlFieldText(fT, "Placeholder", inset, font, fontSize, opts.placeholderColor, opts.placeholderFontStyle,
                                                opts.alignment, opts.placeholderText ?? "");

            var field = fT.GetComponent(fieldType) as Selectable;
            if (field == null) field = Undo.AddComponent(fT.gameObject, fieldType) as Selectable;
            var nav = field.navigation;
            nav.mode = Navigation.Mode.None;
            field.navigation = nav;
            field.transition = Selectable.Transition.None;
            field.targetGraphic = bg;

            var so = new SerializedObject(field);
            void Set(string name, Action<SerializedProperty> apply)
            {
                var p = so.FindProperty(name);
                if (p != null) apply(p);
                else Debug.LogWarning($"{LogTag} VRCUrlInputField has no serialized '{name}'; '{interactableName}' keeps its default.", field);
            }
            Set("m_TextComponent",    p => p.objectReferenceValue = text);
            Set("m_Placeholder",      p => p.objectReferenceValue = hint);
            Set("m_LineType",         p => p.enumValueIndex = 0);           // SingleLine: a link is one line
            Set("m_CharacterLimit",   p => p.intValue = Mathf.Max(0, opts.characterLimit));
            Set("m_CustomCaretColor", p => p.boolValue = true);
            Set("m_CaretColor",       p => p.colorValue = opts.caretColor);
            Set("m_SelectionColor",   p => p.colorValue = opts.selectionColor);
            Set("m_Text",             p => p.stringValue = "");
            so.ApplyModifiedProperties();

            UnityEditor.GameObjectUtility.RemoveMonoBehavioursWithMissingScript(fT.gameObject);

            // The selected triggers call SendCustomEvent(eventName); the others are cleared so a rebuild drops stale bindings.
            BindOrClearSendCustomEvent(field, "m_OnEndEdit",
                (opts.triggers & OTTUIAtlasLayout.UrlInputFieldTriggerFlags.OnEndEdit) != 0, targetUdonBehaviour, eventName);
            BindOrClearSendCustomEvent(field, "m_OnValueChanged",
                (opts.triggers & OTTUIAtlasLayout.UrlInputFieldTriggerFlags.OnValueChanged) != 0, targetUdonBehaviour, eventName);

            // Bind controller field: private VRCUrlInputField <interactableName>_Field;
            TryBindControllerField(targetScreenController, fieldName, field, logVerbose, context);
            EditorUtility.SetDirty(field);
        }

        // A full-rect legacy Text child of a URL field, inset by the padding; not a raycast target (the field's Image is).
        private static Text GetOrCreateUrlFieldText(Transform parent, string name, Vector2 inset, Font font, int fontSize, Color color,
                                                    FontStyle style, TextAnchor alignment, string content)
        {
            Transform t = parent.Find(name);
            if ((UnityEngine.Object)t == null)
            {
                GameObject go = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer), typeof(Text));
                Undo.RegisterCreatedObjectUndo(go, "Create URL Field " + name);
                go.layer = parent.gameObject.layer;
                go.transform.SetParent(parent, false);
                t = go.transform;
            }
            var rt = t.GetComponent<RectTransform>();
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.pivot = new Vector2(0.5f, 0.5f);
            rt.offsetMin = inset;
            rt.offsetMax = -inset;

            Text text = t.GetComponent<Text>();
            if (text == null) text = Undo.AddComponent<Text>(t.gameObject);
            text.font = font;
            text.fontSize = fontSize;
            text.fontStyle = style;
            text.color = color;
            text.alignment = alignment;
            text.supportRichText = false;
            text.raycastTarget = false;
            text.text = content;
            EditorUtility.SetDirty(text);
            return text;
        }

        private static void BindOrClearSendCustomEvent(UnityEngine.Object component, string eventPropertyPath, bool bind,
                                                       UnityEngine.Object targetUdonBehaviour, string eventName)
        {
            if (bind)
            {
                BindPersistentSendCustomEvent(component, eventPropertyPath, targetUdonBehaviour, eventName);
                return;
            }
            var so = new SerializedObject(component);
            var calls = so.FindProperty(eventPropertyPath)?.FindPropertyRelative("m_PersistentCalls.m_Calls");
            if (calls == null || calls.arraySize == 0) return;
            calls.ClearArray();
            so.ApplyModifiedProperties();
            EditorUtility.SetDirty(component);
        }

        // -------- Raycasts through display-only fields --------
        // A CanvasGroup decides for the field and everything under it, including the children TMP_InputField creates at
        // runtime. Without one the field blocks (the behaviour before 1.2.0), so a group is only added to let clicks through.
        private static void SetBlocksRaycasts(GameObject go, bool block)
        {
            var group = go.GetComponent<CanvasGroup>();
            if (group == null)
            {
                if (block) return;
                group = Undo.AddComponent<CanvasGroup>(go);
            }
            else Undo.RecordObject(group, "Field Raycasts");
            group.blocksRaycasts = block;
            group.ignoreParentGroups = false;
            EditorUtility.SetDirty(group);
        }

        // Replaces every persistent listener of a UnityEvent property (any argument type) with a single
        // UdonBehaviour.SendCustomEvent(eventName) call, the same binding Button.onClick gets.
        private static void BindPersistentSendCustomEvent(UnityEngine.Object component, string eventPropertyPath, UnityEngine.Object targetUdonBehaviour, string eventName)
        {
            if (component == null) return;
            if ((UnityEngine.Object)targetUdonBehaviour == null)
            {
                Debug.LogError(LogTag + " targetScreenController is null/destroyed.", component);
                return;
            }
            if (string.IsNullOrWhiteSpace(eventName))
            {
                Debug.LogError(LogTag + " eventName is empty; cannot wire " + eventPropertyPath + ".", component);
                return;
            }

            var so = new SerializedObject(component);
            var evProp = so.FindProperty(eventPropertyPath);
            var calls = evProp?.FindPropertyRelative("m_PersistentCalls.m_Calls");
            if (calls == null)
            {
                Debug.LogError($"{LogTag} Could not find persistent calls of '{eventPropertyPath}' on {component.GetType().Name}.", component);
                return;
            }

            calls.ClearArray();
            calls.InsertArrayElementAtIndex(0);
            var call = calls.GetArrayElementAtIndex(0);
            call.FindPropertyRelative("m_Target").objectReferenceValue = targetUdonBehaviour;
            call.FindPropertyRelative("m_MethodName").stringValue = "SendCustomEvent";
            call.FindPropertyRelative("m_Mode").enumValueIndex = (int)PersistentListenerMode.String;
            call.FindPropertyRelative("m_Arguments.m_StringArgument").stringValue = eventName;
            call.FindPropertyRelative("m_Arguments.m_ObjectArgument").objectReferenceValue = null;
            call.FindPropertyRelative("m_CallState").enumValueIndex = (int)UnityEventCallState.EditorAndRuntime;

            so.ApplyModifiedProperties();
            EditorUtility.SetDirty(component);
        }

        private static void SetOnClickSendCustomEventPersistent(Button button, UnityEngine.Object targetUdonBehaviour, string eventName)
        {
            if (button == null) return;
            if ((UnityEngine.Object)targetUdonBehaviour == null)
            {
                Debug.LogError(LogTag + " targetScreenController is null/destroyed.", button);
                return;
            }
            if (string.IsNullOrWhiteSpace(eventName))
            {
                Debug.LogError(LogTag + " eventName is empty; cannot wire OnClick.", button);
                return;
            }

            var so = new SerializedObject(button);
            var onClickProp = so.FindProperty("m_OnClick");
            if (onClickProp == null)
            {
                Debug.LogError(LogTag + " Could not find Button.m_OnClick serialized property.", button);
                return;
            }

            var calls = onClickProp.FindPropertyRelative("m_PersistentCalls.m_Calls");
            if (calls == null)
            {
                Debug.LogError(LogTag + " Could not find persistent calls array on Button.m_OnClick.", button);
                return;
            }

            calls.ClearArray();
            calls.InsertArrayElementAtIndex(0);
            var call = calls.GetArrayElementAtIndex(0);

            call.FindPropertyRelative("m_Target").objectReferenceValue = targetUdonBehaviour;
            call.FindPropertyRelative("m_MethodName").stringValue = "SendCustomEvent";
            call.FindPropertyRelative("m_Mode").enumValueIndex = (int)PersistentListenerMode.String;
            call.FindPropertyRelative("m_Arguments.m_StringArgument").stringValue = eventName;
            call.FindPropertyRelative("m_Arguments.m_ObjectArgument").objectReferenceValue = null;
            call.FindPropertyRelative("m_CallState").enumValueIndex = (int)UnityEventCallState.EditorAndRuntime;

            so.ApplyModifiedProperties();
            EditorUtility.SetDirty(button);
        }

        private static readonly string[] s_AllTMPTriggerProps = { "m_OnEndEdit", "m_OnSelect", "m_OnDeselect", "m_OnValueChanged" };

        private static string[] InputFlagsToPropNames(OTTUIAtlasLayout.InputFieldTriggerFlags flags)
        {
            var result = new System.Collections.Generic.List<string>();
            if ((flags & OTTUIAtlasLayout.InputFieldTriggerFlags.OnEndEdit)      != 0) result.Add("m_OnEndEdit");
            if ((flags & OTTUIAtlasLayout.InputFieldTriggerFlags.OnSelect)       != 0) result.Add("m_OnSelect");
            if ((flags & OTTUIAtlasLayout.InputFieldTriggerFlags.OnDeselect)     != 0) result.Add("m_OnDeselect");
            if ((flags & OTTUIAtlasLayout.InputFieldTriggerFlags.OnValueChanged) != 0) result.Add("m_OnValueChanged");
            return result.ToArray();
        }

        private static string[] OutputFlagsToPropNames(OTTUIAtlasLayout.OutputFieldTriggerFlags flags)
        {
            var result = new System.Collections.Generic.List<string>();
            if ((flags & OTTUIAtlasLayout.OutputFieldTriggerFlags.OnSelect)   != 0) result.Add("m_OnSelect");
            if ((flags & OTTUIAtlasLayout.OutputFieldTriggerFlags.OnDeselect) != 0) result.Add("m_OnDeselect");
            return result.ToArray();
        }

        private static void BindTMPInputFieldTriggers(TMP_InputField input, UnityEngine.Object targetUdonBehaviour, string eventName, string[] propNames)
        {
            if (input == null) return;
            if ((UnityEngine.Object)targetUdonBehaviour == null)
            {
                Debug.LogError(LogTag + " targetScreenController is null/destroyed.", input);
                return;
            }
            if (string.IsNullOrWhiteSpace(eventName))
            {
                Debug.LogError(LogTag + " eventName is empty; cannot wire triggers.", input);
                return;
            }

            var so = new SerializedObject(input);

            // Clear all trigger events first to avoid leftover bindings from previous builds.
            foreach (var prop in s_AllTMPTriggerProps)
            {
                var existing = so.FindProperty(prop);
                if (existing == null) continue;
                existing.FindPropertyRelative("m_PersistentCalls.m_Calls")?.ClearArray();
            }

            foreach (var propName in propNames)
            {
                var triggerProp = so.FindProperty(propName);
                if (triggerProp == null)
                {
                    Debug.LogWarning($"{LogTag} Could not find TMP_InputField serialized property '{propName}' -- skipping.", input);
                    continue;
                }
                var calls = triggerProp.FindPropertyRelative("m_PersistentCalls.m_Calls");
                if (calls == null)
                {
                    Debug.LogWarning($"{LogTag} Could not find persistent calls array on '{propName}' -- skipping.", input);
                    continue;
                }
                calls.InsertArrayElementAtIndex(0);
                var call = calls.GetArrayElementAtIndex(0);
                call.FindPropertyRelative("m_Target").objectReferenceValue = targetUdonBehaviour;
                call.FindPropertyRelative("m_MethodName").stringValue = "SendCustomEvent";
                call.FindPropertyRelative("m_Mode").enumValueIndex = (int)PersistentListenerMode.String;
                call.FindPropertyRelative("m_Arguments.m_StringArgument").stringValue = eventName;
                call.FindPropertyRelative("m_Arguments.m_ObjectArgument").objectReferenceValue = null;
                call.FindPropertyRelative("m_CallState").enumValueIndex = (int)UnityEventCallState.EditorAndRuntime;
            }

            so.ApplyModifiedProperties();
            EditorUtility.SetDirty(input);
        }

        [System.Obsolete("Use BindTMPInputFieldTriggers instead.")]
        private static void SetOnSubmitSendCustomEventPersistent(TMP_InputField input, UnityEngine.Object targetUdonBehaviour, string eventName)
            => BindTMPInputFieldTriggers(input, targetUdonBehaviour, eventName, new[] { "m_OnEndEdit" });

        private static string SanitizeName(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            foreach (char ch in Path.GetInvalidFileNameChars())
                s = s.Replace(ch, '_');

            var sb = new System.Text.StringBuilder(s.Length);
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                if (char.IsWhiteSpace(c) || c == '-' || c == ':' || c == '.' || c == '/' || c == '\\')
                    sb.Append('_');
                else
                    sb.Append(c);
            }
            return sb.ToString().Trim('_').Trim();
        }

        private static Vector2 GetQuadSizeMeters(Renderer r)
        {
            if (TryComputeUVJacobian(r, out var dU, out var dV, out _))
            {
                float w = dU.magnitude;
                float h = dV.magnitude;
                if (w > 1e-5f && h > 1e-5f)
                    return new Vector2(w, h);
            }

            // Fallback: bounds x scale (reliable for axis-aligned quads with no UVs).
            MeshFilter mf = r.GetComponent<MeshFilter>();
            if (mf != null && mf.sharedMesh != null)
            {
                Vector3 size = mf.sharedMesh.bounds.size;
                Vector3 ls   = r.transform.lossyScale;
                float fw = Mathf.Abs(size.x * ls.x);
                float fh = Mathf.Abs(size.y * ls.y);
                if (fh < 1e-5f) fh = Mathf.Abs(size.z * ls.z);
                return new Vector2(fw, fh);
            }

            Vector3 wb = r.bounds.size;
            return new Vector2(wb.x, wb.y);
        }

        /// <summary>
        /// Finds the triangle whose UV centroid is closest to (0.5, 0.5) and returns its
        /// UV Jacobian: world-space displacement per UV unit (dWorldDu, dWorldDv).
        /// Targeting the UV center avoids contamination from back/side triangles on complex
        /// device-body meshes where averaging all triangles gives wrong results.
        /// Sign determination for orientation is left to the caller (use t.forward as hint).
        /// </summary>
        private static bool TryComputeUVJacobian(Renderer r, out Vector3 dWorldDu, out Vector3 dWorldDv, out Vector3 uvCenterWorld)
        {
            dWorldDu     = Vector3.zero;
            dWorldDv     = Vector3.zero;
            uvCenterWorld = Vector3.zero;

            MeshFilter mf = r.GetComponent<MeshFilter>();
            if (mf == null || mf.sharedMesh == null) return false;

            var mesh    = mf.sharedMesh;
            var verts   = mesh.vertices;
            var uvs     = mesh.uv;
            var tris    = mesh.triangles;
            var t       = r.transform;

            if (verts.Length == 0 || uvs.Length != verts.Length || tris.Length < 3) return false;

            // Pick the triangle whose UV centroid is closest to UV (0.5, 0.5).
            Vector2 uvTarget = Vector2.one * 0.5f;
            float   bestDist   = float.MaxValue;
            Vector3 bestDu     = Vector3.zero, bestDv = Vector3.zero, bestCenter = Vector3.zero;
            bool    found      = false;

            for (int i = 0; i + 2 < tris.Length; i += 3)
            {
                int     i0 = tris[i], i1 = tris[i + 1], i2 = tris[i + 2];
                float   dist = ((uvs[i0] + uvs[i1] + uvs[i2]) / 3f - uvTarget).sqrMagnitude;
                if (dist >= bestDist) continue;

                Vector2 dUV1 = uvs[i1] - uvs[i0];
                Vector2 dUV2 = uvs[i2] - uvs[i0];
                float   det  = dUV1.x * dUV2.y - dUV1.y * dUV2.x;
                if (Mathf.Abs(det) < 1e-10f) continue;

                Vector3 p0  = t.TransformPoint(verts[i0]);
                Vector3 dP1 = t.TransformPoint(verts[i1]) - p0;
                Vector3 dP2 = t.TransformPoint(verts[i2]) - p0;
                float   inv = 1f / det;

                bestDu = (dP1 * dUV2.y - dP2 * dUV1.y) * inv;
                bestDv = (dP2 * dUV1.x - dP1 * dUV2.x) * inv;

                // World position of UV (0.5, 0.5) via barycentric interpolation on this triangle.
                Vector2 uvLocal = uvTarget - uvs[i0];
                float   s  = (uvLocal.x * dUV2.y - uvLocal.y * dUV2.x) * inv;
                float   tv = (dUV1.x * uvLocal.y - dUV1.y * uvLocal.x) * inv;
                bestCenter = p0 + s * dP1 + tv * dP2;

                bestDist = dist;
                found    = true;
            }

            if (!found) return false;
            dWorldDu      = bestDu;
            dWorldDv      = bestDv;
            uvCenterWorld = bestCenter;
            return dWorldDu.magnitude > 1e-5f && dWorldDv.magnitude > 1e-5f;
        }

        /// <summary>
        /// Derives the screen face's right/up/forward axes from the mesh UV layout so the
        /// canvas is oriented correctly for non-quad renderers (e.g. screen face in local XZ).
        /// For standard quads the result matches rqT.right/up/forward exactly.
        /// </summary>
        private static bool TryGetMeshFaceAxes(Renderer r, out Vector3 faceRight, out Vector3 faceUp, out Vector3 faceForward, out Vector3 screenCenterWorld)
        {
            var t = r.transform;
            faceRight   = t.right;
            faceUp      = t.up;
            faceForward = t.forward;

            if (!TryComputeUVJacobian(r, out var dU, out var dV, out screenCenterWorld)) return false;

            Vector3 duN = dU.normalized;
            Vector3 dvN = dV.normalized;

            // Gram-Schmidt: ensure dvN is orthogonal to duN.
            dvN -= Vector3.Dot(dvN, duN) * duN;
            if (dvN.sqrMagnitude < 0.01f) return false; // dU || dV -- degenerate UV layout
            dvN = dvN.normalized;

            Vector3 normal = Vector3.Cross(duN, dvN).normalized;

            // Pick the object transform axis most aligned with the computed normal.
            // The screen can be in any local plane (XY -> normal~t.forward, XZ -> normal~t.up,
            // YZ -> normal~t.right). Using t.forward alone fails when t.forward is IN the screen
            // plane (dot ~ 0), making the sign arbitrary. The best-aligned axis is always
            // well-defined and points outward (away from the device body toward the player).
            Vector3 hint  = t.forward;
            float   dotF  = Mathf.Abs(Vector3.Dot(normal, t.forward));
            float   dotU  = Mathf.Abs(Vector3.Dot(normal, t.up));
            float   dotR  = Mathf.Abs(Vector3.Dot(normal, t.right));
            if (dotU > dotF && dotU > dotR) hint = t.up;
            else if (dotR > dotF)           hint = t.right;

            if (Vector3.Dot(normal, hint) < 0)
                normal = -normal;

            // Derive faceRight from the two orthogonal screen axes.
            faceRight   = Vector3.Cross(dvN, normal).normalized;
            faceUp      = dvN;
            faceForward = normal;

            // If the renderer's local right axis (t.right) is anti-aligned with our computed
            // faceRight, the renderer has a handedness flip (e.g. Y=180deg rotation) that the
            // UV Jacobian alone doesn't capture. Negate faceRight so the canvas X axis matches
            // the renderer's handedness. faceForward (the outward normal) is intentionally NOT
            // negated here -- it is kept pointing outward so that canvasForwardOffsetMeters works
            // in the expected direction. The rotation forward is derived from Cross(faceRight, faceUp)
            // in BuildFromRoot, which automatically accounts for the negated faceRight.
            if (Vector3.Dot(faceRight, t.right) < 0)
            {
                faceRight = -faceRight;
            }

            return true;
        }

        private static bool TryGetScreenRect01(Renderer r, out Vector4 rect01)
        {
            rect01 = default;
            if ((UnityEngine.Object)r == null) return false;

            Material m = r.sharedMaterial;
            if (m != null)
            {
                if (m.HasProperty("_Screen_ScreenRect"))
                {
                    rect01 = m.GetVector("_Screen_ScreenRect");
                    if (IsSaneRect01(rect01)) return true;
                }
                if (m.HasProperty("_ScreenRect"))
                {
                    rect01 = m.GetVector("_ScreenRect");
                    if (IsSaneRect01(rect01)) return true;
                }
                if (m.HasProperty("_DisplayRect"))
                {
                    rect01 = m.GetVector("_DisplayRect");
                    if (IsSaneRect01(rect01)) return true;
                }
            }

            MeshFilter mf = r.GetComponent<MeshFilter>();
            if (mf != null && mf.sharedMesh != null)
            {
                var uvs = mf.sharedMesh.uv;
                if (uvs != null && uvs.Length > 0)
                {
                    float minx = uvs[0].x, miny = uvs[0].y, maxx = uvs[0].x, maxy = uvs[0].y;
                    for (int i = 1; i < uvs.Length; i++)
                    {
                        var uv = uvs[i];
                        if (uv.x < minx) minx = uv.x;
                        if (uv.y < miny) miny = uv.y;
                        if (uv.x > maxx) maxx = uv.x;
                        if (uv.y > maxy) maxy = uv.y;
                    }

                    rect01 = new Vector4(minx, miny, maxx - minx, maxy - miny);
                    if (IsSaneRect01(rect01)) return true;
                }
            }

            return false;
        }

        private static bool IsSaneRect01(Vector4 r)
        {
            if (float.IsNaN(r.x) || float.IsNaN(r.y) || float.IsNaN(r.z) || float.IsNaN(r.w)) return false;
            if (float.IsInfinity(r.x) || float.IsInfinity(r.y) || float.IsInfinity(r.z) || float.IsInfinity(r.w)) return false;

            if (r.z <= 1e-5f || r.w <= 1e-5f) return false;

            r.z = Mathf.Abs(r.z);
            r.w = Mathf.Abs(r.w);
            return true;
        }
    }
}
#endif
