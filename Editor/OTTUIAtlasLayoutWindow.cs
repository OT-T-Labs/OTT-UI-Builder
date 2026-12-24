#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;
using ScribanGen;
using TMPro;

namespace OTTLabs.UIBuilder.Editor
{
    public class OTTUIAtlasLayoutWindow : EditorWindow
    {
        private const string LogTag = "[OTTUIAtlasLayoutWindow]";

        private OTTUIAtlasLayout layout;

        private string bakeBaseName = "";

        private float leftPaneWidth = 420f;
        private Vector2 leftScroll;
        private Vector2 interactablesScroll;

        private const string PrefKey_SceneRefGid        = "OTTLabs.UIBuilder.SceneRefGid";
        private const string PrefKey_LogVerbose          = "OTTLabs.UIBuilder.LogVerbose";
        private const string PrefKey_AutoRebuild         = "OTTLabs.UIBuilder.AutoRebuild";
        private const string PrefKey_DoBakeScript         = "OTTLabs.UIBuilder.DoBakeScript";
        private const string PrefKey_DoBakeTexture       = "OTTLabs.UIBuilder.DoBakeTexture";
        private const string PrefKey_DoBuildCanvas       = "OTTLabs.UIBuilder.DoBuildCanvas";
        private const string StateKey_BuildPending       = "OTTLabs.UIBuilder.BuildPending";
        private const string StateKey_PendingCanvas      = "OTTLabs.UIBuilder.BuildPendingCanvas";

        private bool _builderPrefsLoaded;
        private OTTUICanvasBuilder _sceneRef;
        private bool _cbLogVerbose;
        private bool _cbAutoRebuild = false;
        private bool _doBakeScript    = true;
        private bool _doBakeTexture  = false;
        private bool _doBuildCanvas  = true;

        private bool _rebuildPending = false;

        // Debounced save: record when the last dirty change happened and flush
        // after the layout hasn't been edited for SAVE_DEBOUNCE_SECONDS.
        private const double SAVE_DEBOUNCE_SECONDS = 12.0;
        private double _lastDirtyTime = -1;

        private static GUIStyle _placeholderStyle;

        private static GUIStyle PlaceholderStyle
        {
            get
            {
                if (_placeholderStyle == null)
                {
                    var pad = EditorStyles.textField.padding;
                    _placeholderStyle = new GUIStyle(EditorStyles.label)
                    {
                        fontStyle = FontStyle.Italic,
                        alignment = EditorStyles.textField.alignment,
                        padding = new RectOffset(pad.left, pad.right, pad.top, pad.bottom),
                    };
                    _placeholderStyle.normal.textColor = new Color(0.5f, 0.5f, 0.5f);
                }
                return _placeholderStyle;
            }
        }

        private bool CanBuildCanvas() =>
            _sceneRef != null &&
            _sceneRef.renderQuadRenderer != null &&
            _sceneRef.canvasRoot != null;

        private void LoadBuilderPrefs()
        {
            if (_builderPrefsLoaded) return;
            _builderPrefsLoaded = true;

            _sceneRef = ResolveFromGid<OTTUICanvasBuilder>(EditorPrefs.GetString(PrefKey_SceneRefGid, ""));
            _cbLogVerbose       = EditorPrefs.GetBool(PrefKey_LogVerbose, false);
            _cbAutoRebuild      = EditorPrefs.GetBool(PrefKey_AutoRebuild, false);
            _doBakeScript    = EditorPrefs.GetBool(PrefKey_DoBakeScript, true);
            _doBakeTexture  = EditorPrefs.GetBool(PrefKey_DoBakeTexture, false);
            _doBuildCanvas  = EditorPrefs.GetBool(PrefKey_DoBuildCanvas, true);
        }

        private void SaveBuilderPrefs()
        {
            EditorPrefs.SetString(PrefKey_SceneRefGid, ToGidString(_sceneRef));
            EditorPrefs.SetBool(PrefKey_LogVerbose, _cbLogVerbose);
            EditorPrefs.SetBool(PrefKey_AutoRebuild, _cbAutoRebuild);
            EditorPrefs.SetBool(PrefKey_DoBakeScript, _doBakeScript);
            EditorPrefs.SetBool(PrefKey_DoBakeTexture, _doBakeTexture);
            EditorPrefs.SetBool(PrefKey_DoBuildCanvas, _doBuildCanvas);

            if (_sceneRef != null)
                EditorUtility.SetDirty(_sceneRef);
        }

        private void AssignCanvasRoot()
        {
            if (_sceneRef == null) return;
            if (_sceneRef.canvasRoot != null && !_sceneRef.canvasRoot.Equals(null)) return;
            if (_sceneRef.renderQuadRenderer == null) return;

            var parent = _sceneRef.renderQuadRenderer.transform;
            if (parent == null) return;

            var found = parent.Find(OTTUICanvasBuildPipeline.CanvasRootName);
            if (found == null) found = parent.Find(OTTUICanvasBuildPipeline.LegacyCanvasRootName);
            if (found != null)
            {
                Undo.RecordObject(_sceneRef, "Assign Canvas Root");
                _sceneRef.canvasRoot = found;
                EditorUtility.SetDirty(_sceneRef);
            }
            // Never auto-create the canvas root here; the user may already have a canvas GameObject.
        }

        private void AssignTargetController()
        {
            if (_sceneRef == null) return;
            if (_sceneRef.targetScreenController != null && !_sceneRef.targetScreenController.Equals(null)) return;

            var scriptLayout = _sceneRef.atlasLayout is OTTUIAtlasLayout sl ? sl : layout;
            if (scriptLayout == null) return;

            var monoScript = ResolveMainScript(scriptLayout);
            if (monoScript == null) return;

            var scriptType = monoScript.GetClass();
            if (scriptType == null) return;

            // Look for an existing ScreenController child first.
            var refTransform = _sceneRef.transform;
            var controllerChild = refTransform.Find("ScreenController");

            Component existing = controllerChild != null
                ? controllerChild.GetComponent(scriptType)
                : _sceneRef.gameObject.GetComponentInChildren(scriptType);

            if (existing != null)
            {
                Undo.RecordObject(_sceneRef, "Assign Screen Controller");
                _sceneRef.targetScreenController = NormalizeToUdonBehaviour(existing);
                EditorUtility.SetDirty(_sceneRef);
                return;
            }

            // Create the ScreenController child if needed.
            if (controllerChild == null)
            {
                var childGo = new GameObject("ScreenController");
                Undo.RegisterCreatedObjectUndo(childGo, "Create ScreenController");
                Undo.SetTransformParent(childGo.transform, refTransform, "Parent ScreenController");
                childGo.transform.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity);
                childGo.transform.localScale = Vector3.one;
                controllerChild = childGo.transform;
            }

            // Use UdonSharpUndo.AddComponent when available -- it calls RunBehaviourSetupWithUndo
            // which synchronously creates the companion UdonBehaviour. Falling back to plain
            // Undo.AddComponent means the UdonBehaviour won't exist until UdonSharp compiles async.
            Component added = AddUdonSharpComponent(controllerChild.gameObject, scriptType);
            if (added != null)
            {
                LinkControllerReferences(added, _sceneRef);
                Undo.RecordObject(_sceneRef, "Assign Screen Controller");
                _sceneRef.targetScreenController = NormalizeToUdonBehaviour(added);
                EditorUtility.SetDirty(_sceneRef);
                ScheduleControllerRenormalize(_sceneRef, added);
            }
        }

        private void AttachControllerScript()
        {
            if (_sceneRef == null) return;

            var scriptLayout = _sceneRef.atlasLayout is OTTUIAtlasLayout sl ? sl : layout;
            if (scriptLayout == null) { Debug.LogError(LogTag + " No layout assigned -- bake atlas first."); return; }

            var monoScript = ResolveMainScript(scriptLayout);
            if (monoScript == null) { Debug.LogError(LogTag + " Controller script not found -- bake atlas first to generate it."); return; }

            var scriptType = monoScript.GetClass();
            if (scriptType == null) { Debug.LogError(LogTag + " Could not resolve controller script type."); return; }

            // Use the already-assigned targetScreenController's GO if available,
            // otherwise find or create a ScreenController child.
            Transform controllerChild;
            if (_sceneRef.targetScreenController != null && !_sceneRef.targetScreenController.Equals(null))
            {
                controllerChild = _sceneRef.targetScreenController.transform;
            }
            else
            {
                var refTransform = _sceneRef.transform;
                controllerChild = refTransform.Find("ScreenController");
                if (controllerChild == null)
                {
                    var childGo = new GameObject("ScreenController");
                    Undo.RegisterCreatedObjectUndo(childGo, "Create ScreenController");
                    Undo.SetTransformParent(childGo.transform, refTransform, "Parent ScreenController");
                    childGo.transform.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity);
                    childGo.transform.localScale = Vector3.one;
                    controllerChild = childGo.transform;
                }
            }

            // Add the script if not already present.
            var existing = controllerChild.GetComponent(scriptType);
            if (existing == null)
                existing = AddUdonSharpComponent(controllerChild.gameObject, scriptType);

            if (existing == null) { Debug.LogError(LogTag + " Failed to add controller script."); return; }

            // Always re-link references (handles both new and existing controllers).
            LinkControllerReferences(existing, _sceneRef);

            TryForceUdonBehaviourGeneration(existing);

            Undo.RecordObject(_sceneRef, "Attach Controller Script");
            _sceneRef.targetScreenController = NormalizeToUdonBehaviour(existing);
            EditorUtility.SetDirty(_sceneRef);
            ScheduleControllerRenormalize(_sceneRef, existing);

            Debug.Log($"{LogTag} Attached {scriptType.Name} to {controllerChild.name}.", controllerChild.gameObject);
        }

        private static void ScheduleControllerRenormalize(OTTUICanvasBuilder sceneRef, Component rawAdded)
        {
            // UdonSharp adds the companion UdonBehaviour asynchronously after a domain event.
            // Retry normalization on the next editor frame (and once more after that).
            EditorApplication.delayCall += () =>
            {
                if (sceneRef == null || sceneRef.Equals(null)) return;
                var normalized = NormalizeToUdonBehaviour(rawAdded);
                if (normalized != null && normalized != sceneRef.targetScreenController)
                {
                    Undo.RecordObject(sceneRef, "Assign Screen Controller (UdonBehaviour)");
                    sceneRef.targetScreenController = normalized;
                    EditorUtility.SetDirty(sceneRef);
                }
            };
        }

        /// <summary>
        /// Copies the builder's scene references into the controller. The renderer and the canvas only fill empty
        /// fields. The controller bindings (UdonMQTT Manager, connection ID, topic prefix) replace what the controller
        /// has when they are set in this scene; a binding the builder merely brings along from its prefab fills an
        /// empty field only, so a value changed on the controller of a prefab instance stays.
        /// </summary>
        private static void LinkControllerReferences(Component controller, OTTUICanvasBuilder builder)
        {
            if (controller == null || builder == null) return;

            Renderer renderer = builder.renderQuadRenderer;
            Canvas canvas = null;
            if (builder.canvasRoot != null)
            {
                canvas = builder.canvasRoot.GetComponent<Canvas>();
                if (canvas == null) canvas = builder.canvasRoot.GetComponentInChildren<Canvas>(true);
            }

            // UdonBehaviour is a wrapper -- its own GetFields() returns none of the UdonSharp
            // script fields. Resolve the UdonSharpBehaviour proxy on the same GO so that
            // reflection and SerializedObject both target the script component.
            var udonSharpBase = AppDomain.CurrentDomain.GetAssemblies()
                .Select(a => a.GetType("UdonSharp.UdonSharpBehaviour", throwOnError: false))
                .FirstOrDefault(t => t != null);
            Component reflectTarget = controller;
            if (udonSharpBase != null && !udonSharpBase.IsAssignableFrom(controller.GetType()))
            {
                var proxy = controller.GetComponents<Component>().FirstOrDefault(c => c != null && udonSharpBase.IsAssignableFrom(c.GetType()));
                if (proxy != null) reflectTarget = proxy;
            }

            var so = new SerializedObject(reflectTarget);
            var builderSo = new SerializedObject(builder);
            bool isInstance = PrefabUtility.IsPartOfPrefabInstance(builder);
            bool SetInScene(string builderField) => !isInstance || builderSo.FindProperty(builderField).prefabOverride;

            var flags = System.Reflection.BindingFlags.Instance
                      | System.Reflection.BindingFlags.Public
                      | System.Reflection.BindingFlags.NonPublic;

            foreach (var field in reflectTarget.GetType().GetFields(flags))
            {
                var prop = so.FindProperty(field.Name);
                if (prop == null) continue;

                if (renderer != null && typeof(Renderer).IsAssignableFrom(field.FieldType))
                {
                    if (prop.objectReferenceValue != null) continue;
                    prop.objectReferenceValue = renderer;
                    renderer = null; // link first match only
                }
                else if (canvas != null && field.FieldType == typeof(Canvas))
                {
                    if (prop.objectReferenceValue != null) continue;
                    prop.objectReferenceValue = canvas;
                    canvas = null; // link first match only
                }
                else if (builder.mqttManager != null && prop.propertyType == SerializedPropertyType.ObjectReference
                         && field.Name.Equals("mqttManager", StringComparison.OrdinalIgnoreCase))
                {
                    // If the stored component type doesn't match the field type, try the
                    // companion component on the same GameObject (e.g. UdonBehaviour vs UdonSharpBehaviour).
                    Component value = builder.mqttManager;
                    if (!field.FieldType.IsInstanceOfType(value))
                    {
                        var companion = value.gameObject.GetComponent(field.FieldType);
                        if (companion != null) value = companion;
                    }
                    var old = prop.objectReferenceValue;
                    if (old == value || (old != null && !SetInScene(nameof(OTTUICanvasBuilder.mqttManager)))) continue;
                    prop.objectReferenceValue = value;
                    if (old != null) LogBinding(reflectTarget, field.Name, old.name, value.name);
                }
                else if (builder.connectionId != -1 && field.FieldType == typeof(int)
                         && field.Name.Equals("connectionId", StringComparison.OrdinalIgnoreCase))
                {
                    int old = prop.intValue;
                    if (old == builder.connectionId || (old != -1 && !SetInScene(nameof(OTTUICanvasBuilder.connectionId)))) continue;
                    prop.intValue = builder.connectionId;
                    if (old != -1) LogBinding(reflectTarget, field.Name, old.ToString(), builder.connectionId.ToString());
                }
                else if (!string.IsNullOrEmpty(builder.mqttTopicPrefix) && field.FieldType == typeof(string)
                         && field.Name.Equals("mqttTopicPrefix", StringComparison.OrdinalIgnoreCase))
                {
                    string old = prop.stringValue;
                    if (old == builder.mqttTopicPrefix || (!string.IsNullOrEmpty(old) && !SetInScene(nameof(OTTUICanvasBuilder.mqttTopicPrefix)))) continue;
                    prop.stringValue = builder.mqttTopicPrefix;
                    if (!string.IsNullOrEmpty(old)) LogBinding(reflectTarget, field.Name, old, builder.mqttTopicPrefix);
                }
            }

            so.ApplyModifiedPropertiesWithoutUndo();
        }

        private static void LogBinding(Component controller, string field, string from, string to) =>
            Debug.Log($"{LogTag} {controller.name}: {field} is now '{to}' (was '{from}'), as set on the Canvas Builder.", controller);

        private static MonoScript ResolveMainScript(OTTUIAtlasLayout l)
        {
            if (l == null || l.mainScriptOutputFolder == null || string.IsNullOrEmpty(l.mainScriptFileName))
                return null;

            var folderPath = AssetDatabase.GetAssetPath(l.mainScriptOutputFolder);
            if (string.IsNullOrEmpty(folderPath)) return null;

            var fileName = l.mainScriptFileName;
            if (!fileName.EndsWith(".cs", StringComparison.OrdinalIgnoreCase))
                fileName += ".cs";

            var assetPath = folderPath.TrimEnd('/') + "/" + fileName;
            return AssetDatabase.LoadAssetAtPath<MonoScript>(assetPath);
        }

        /// <summary>
        /// Runs the chosen build steps. A generated script has to be compiled before it can be attached and before the
        /// canvas can fill its fields, so when it is new or changed, those steps wait for the domain reload.
        /// </summary>
        private void RunBuild(bool bakeScript, bool bakeTexture, bool buildCanvas)
        {
            SessionState.EraseBool(StateKey_BuildPending);
            AssetDatabase.SaveAssetIfDirty(layout);
            var outPath = AssetDatabase.GetAssetPath(layout.outputFolder);
            bool compile = false;

            if (bakeScript)
            {
                var before = ScriptText();
                OTTUIAtlasBaker.BakeScript(layout, outPath, bakeBaseName);
                var after = ScriptText();
                compile = after != null && (after != before || ResolveMainScript(layout).GetClass() == null);
                Debug.Log(LogTag + " Generated Udon script.");
            }
            if (bakeTexture)
            {
                OTTUIAtlasBaker.BakeTexture(layout, outPath, bakeBaseName, out var png);
                if (png) layout.existingAtlasPreview = png;
                Debug.Log($"{LogTag} Baked texture: {png}");
            }

            if (compile && _sceneRef != null)
            {
                SaveBuilderPrefs();
                SessionState.SetBool(StateKey_BuildPending, true);
                SessionState.SetBool(StateKey_PendingCanvas, buildCanvas);
                Debug.Log(LogTag + (buildCanvas
                    ? " The controller is attached and the canvas is built as soon as Unity has compiled the script."
                    : " The controller is attached as soon as Unity has compiled the script."));
                AssetDatabase.Refresh();
                return;
            }
            FinishBuild(bakeScript, buildCanvas);
        }

        private void FinishBuild(bool attach, bool buildCanvas)
        {
            if (attach) AttachControllerScript();
            if (buildCanvas) RunCanvasBuilder();
        }

        /// <summary>Continues a build that waited for the generated script. Runs after every domain reload.</summary>
        private void ResumeBuild()
        {
            if (this == null || !SessionState.GetBool(StateKey_BuildPending, false)) return;
            if (EditorApplication.isCompiling || EditorApplication.isUpdating)
            {
                EditorApplication.delayCall += ResumeBuild;
                return;
            }
            SessionState.EraseBool(StateKey_BuildPending);
            LoadBuilderPrefs();
            if (_sceneRef == null || layout == null)
            {
                Debug.LogWarning(LogTag + " The screen or the layout of the waiting build is gone. Select the Canvas Builder and press Build again.");
                return;
            }
            FinishBuild(true, SessionState.GetBool(StateKey_PendingCanvas, false));
            Repaint();
        }

        private string ScriptText()
        {
            var path = AssetDatabase.GetAssetPath(ResolveMainScript(layout));
            return string.IsNullOrEmpty(path) ? null : System.IO.File.ReadAllText(path);
        }

        private void RunCanvasBuilder()
        {
            if (_sceneRef == null)
            {
                Debug.LogError(LogTag + " No Screen Scene Ref assigned.");
                return;
            }

            var sceneLayout = _sceneRef.atlasLayout as OTTUIAtlasLayout;
            var buildLayout = sceneLayout != null ? sceneLayout : layout;
            if (buildLayout == null)
            {
                Debug.LogError(LogTag + " Layout is null.");
                return;
            }
            if (_sceneRef.renderQuadRenderer == null)
            {
                Debug.LogError(LogTag + " Render Quad Renderer is null.");
                return;
            }

            AssignCanvasRoot();
            if (_sceneRef.canvasRoot == null)
            {
                Debug.LogError(LogTag + " Canvas Root is null and could not be resolved.");
                return;
            }

            // Create the controller if it doesn't exist yet.
            AssignTargetController();

            // UdonSharp generates the companion UdonBehaviour asynchronously after AddComponent.
            // Force-generate it now so the builder can find it on the same frame.
            TryForceUdonBehaviourGeneration(_sceneRef.targetScreenController);

            // Always normalize right before build (in case user dragged a controller MonoBehaviour)
            Undo.RecordObject(_sceneRef, "Normalize Screen Controller");
            _sceneRef.targetScreenController = NormalizeToUdonBehaviour(_sceneRef.targetScreenController);
            EditorUtility.SetDirty(_sceneRef);

            if (_sceneRef.targetScreenController == null)
            {
                Debug.LogError(LogTag + " Target Screen Controller is null.");
                return;
            }

            // Always re-link references on the controller (handles already-existing controllers).
            LinkControllerReferences(_sceneRef.targetScreenController, _sceneRef);

            // Capture GO before build: the builder may swap Transform->RectTransform on the
            // canvas root, which destroys the Transform component and invalidates the stored ref.
            var canvasRootGO = _sceneRef.canvasRoot != null ? _sceneRef.canvasRoot.gameObject : null;

            bool ok = false;
            try
            {
                ok = OTTUICanvasBuildPipeline.Build(
                    buildLayout,
                    _sceneRef.renderQuadRenderer,
                    _sceneRef.canvasRoot,
                    _sceneRef.targetScreenController,
                    _sceneRef.canvasForwardOffsetMeters,
                    _sceneRef.EffectiveUnitsPerMeter,
                    _sceneRef.deleteOrphans,
                    _cbLogVerbose
                );
            }
            catch (Exception e)
            {
                Debug.LogException(e);
                ok = false;
            }

            // Re-link canvasRoot in case the Transform was replaced with a RectTransform.
            if (canvasRootGO != null && !canvasRootGO.Equals(null))
            {
                var freshTransform = canvasRootGO.transform;
                if (freshTransform != null && freshTransform != _sceneRef.canvasRoot)
                {
                    Undo.RecordObject(_sceneRef, "Refresh Canvas Root");
                    _sceneRef.canvasRoot = freshTransform;
                    EditorUtility.SetDirty(_sceneRef);
                }
            }

            AssignCanvasRoot();

            if (!ok)
                Debug.LogError(LogTag + " Canvas Builder failed. See console for details.", buildLayout);
        }

        private static string ToGidString(UnityEngine.Object obj)
        {
            if (obj == null) return "";
            var gid = GlobalObjectId.GetGlobalObjectIdSlow(obj);
            return gid.ToString();
        }

        private static T ResolveFromGid<T>(string gidStr) where T : UnityEngine.Object
        {
            if (string.IsNullOrEmpty(gidStr)) return null;
            if (!GlobalObjectId.TryParse(gidStr, out var gid)) return null;

            var obj = GlobalObjectId.GlobalObjectIdentifierToObjectSlow(gid);
            if (obj == null) return null;

            // Unity "fake null" safety
            if (obj.Equals(null)) return null;

            return obj as T;
        }

        /// <summary>
        /// Adds a component via UdonSharpUndo.AddComponent when the type is a UdonSharpBehaviour,
        /// so the companion UdonBehaviour is created synchronously. Falls back to Undo.AddComponent.
        /// </summary>
        private static Component AddUdonSharpComponent(GameObject go, Type scriptType)
        {
            var udonSharpBase = AppDomain.CurrentDomain.GetAssemblies()
                .Select(a => a.GetType("UdonSharp.UdonSharpBehaviour", throwOnError: false))
                .FirstOrDefault(t => t != null);

            if (udonSharpBase != null && udonSharpBase.IsAssignableFrom(scriptType))
            {
                var undoType = AppDomain.CurrentDomain.GetAssemblies()
                    .Select(a => a.GetType("UdonSharpEditor.UdonSharpUndo", throwOnError: false))
                    .FirstOrDefault(t => t != null);

                if (undoType != null)
                {
                    var addMethod = undoType.GetMethod(
                        "AddComponent",
                        System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static,
                        null,
                        new[] { typeof(GameObject), typeof(Type) },
                        null);

                    if (addMethod != null)
                        return (Component)addMethod.Invoke(null, new object[] { go, scriptType });
                }
            }

            return Undo.AddComponent(go, scriptType);
        }

        private static Component NormalizeToUdonBehaviour(Component maybeController)
        {
            if (maybeController == null) return null;

            var udonType = System.AppDomain.CurrentDomain
                .GetAssemblies()
                .Select(a => a.GetType("VRC.Udon.UdonBehaviour", throwOnError: false))
                .FirstOrDefault(t => t != null);

            if (udonType == null) return maybeController;
            if (udonType.IsInstanceOfType(maybeController)) return maybeController;

            var udon = maybeController.gameObject.GetComponent(udonType);
            return udon != null ? (Component)udon : maybeController;
        }

        /// <summary>
        /// If the GO has a UdonSharpBehaviour proxy but no companion UdonBehaviour yet, or one without a program,
        /// calls UdonSharpEditorUtility.RunBehaviourSetupWithUndo which synchronously creates
        /// and configures the backing UdonBehaviour.
        /// </summary>
        private static void TryForceUdonBehaviourGeneration(Component controller)
        {
            if (controller == null) return;

            var udonType = AppDomain.CurrentDomain.GetAssemblies()
                .Select(a => a.GetType("VRC.Udon.UdonBehaviour", throwOnError: false))
                .FirstOrDefault(t => t != null);
            if (udonType == null || udonType.IsInstanceOfType(controller)) return;

            // Already has a UdonBehaviour companion with a program -- nothing to do.
            var companion = controller.gameObject.GetComponent(udonType);
            if (companion != null && udonType.GetField("programSource")?.GetValue(companion) as UnityEngine.Object != null) return;

            var udonSharpBase = AppDomain.CurrentDomain.GetAssemblies()
                .Select(a => a.GetType("UdonSharp.UdonSharpBehaviour", throwOnError: false))
                .FirstOrDefault(t => t != null);
            if (udonSharpBase == null) return;

            var proxy = udonSharpBase.IsAssignableFrom(controller.GetType())
                ? controller
                : controller.GetComponents<Component>().FirstOrDefault(c => udonSharpBase.IsAssignableFrom(c.GetType()));
            if (proxy == null) return;

            // Namespace is UdonSharpEditor (not UdonSharp.Editor).
            // RunBehaviourSetupWithUndo is internal -- use NonPublic to reach it.
            var utilType = AppDomain.CurrentDomain.GetAssemblies()
                .Select(a => a.GetType("UdonSharpEditor.UdonSharpEditorUtility", throwOnError: false))
                .FirstOrDefault(t => t != null);
            if (utilType == null) return;

            var setupMethod = utilType.GetMethod(
                "RunBehaviourSetupWithUndo",
                System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static);
            if (setupMethod == null) return;

            try { setupMethod.Invoke(null, new object[] { proxy }); }
            catch (Exception e) { Debug.LogWarning($"{LogTag} RunBehaviourSetupWithUndo threw: {e.InnerException ?? e}"); }

            // Final fallback: if the UdonBehaviour still isn't on the GO, add it directly so
            // the builder can at least wire button events (program source won't be set, but
            // UdonSharp will link it on next compile / Re-normalize).
            if (controller.gameObject.GetComponent(udonType) == null)
            {
                Debug.LogWarning(LogTag + " RunBehaviourSetupWithUndo did not produce a UdonBehaviour -- adding one directly. Press Re-normalize after UdonSharp compiles.");
                Undo.AddComponent(controller.gameObject, udonType);
            }
        }

        // Preview canvas
        private Vector2 canvasScroll;
        private float zoom = 1f;
        private bool didInitView;
        private Rect _lastViewRect;

        // Mini map (visual only; not baked)
        private bool showAtlasMiniMap = true;
        private float atlasMiniMapWidth = 300f;
        private bool atlasMiniMapShowLayers = true;
        private bool atlasMiniMapShowInteractables = true;
        private bool atlasMiniMapShowBackground = true;

        private bool _templateValidationFoldout = false;

        // Selection (selection ONLY via lists)
        private int selectedScreenIndex = -1;
        private int selectedFrameIndex = -1;
        private int selectedLayerIndex = -1;
        private int selectedInteractableIndex = -1;

        private enum ActiveKind { Layer, Interactable }
        private ActiveKind activeKind = ActiveKind.Layer;

        private int activeTab = 1; // default to Editor
        private static readonly string[] Tabs = new[] { "Builder & Settings", "Editor" };

        // Dragging
        private bool draggingItem;
        private Vector2 dragStartMouseScreen;
        private RectInt dragStartRect;

        [MenuItem("OTT Labs/UI Builder/Layout Editor")]
        public static OTTUIAtlasLayoutWindow Open() => GetWindow<OTTUIAtlasLayoutWindow>("OTT UI Builder");

        public void SelectSceneRef(OTTUICanvasBuilder sceneRef)
        {
            if (sceneRef == null) return;
            _builderPrefsLoaded = true; // prevent EnsureBuilderPrefsLoaded from overwriting
            _sceneRef = sceneRef;
            var linked = sceneRef.atlasLayout as OTTUIAtlasLayout;
            if (linked != null)
                layout = linked;
            activeTab = 0; // switch to Builder & Settings tab
            SaveBuilderPrefs();
            AssignCanvasRoot();
            AssignTargetController();
            Repaint();
        }

        private void OnEnable()
        {
            EditorApplication.update += OnEditorUpdate;
            EditorApplication.delayCall += ResumeBuild;
        }

        private void OnDisable()
        {
            EditorApplication.update -= OnEditorUpdate;
            FlushPendingSave();
        }

        private void OnEditorUpdate()
        {
            if (_lastDirtyTime < 0) return;
            if (EditorApplication.timeSinceStartup - _lastDirtyTime < SAVE_DEBOUNCE_SECONDS) return;
            FlushPendingSave();
        }

        private void FlushPendingSave()
        {
            _lastDirtyTime = -1;
            if (layout != null)
                AssetDatabase.SaveAssetIfDirty(layout);
        }

        private void OnGUI()
        {
            layout = (OTTUIAtlasLayout)EditorGUILayout.ObjectField(
                "Layout Asset",
                layout,
                typeof(OTTUIAtlasLayout),
                false
            );

            if (!layout)
            {
                EditorGUILayout.HelpBox($"Create a layout asset: Assets -> Create -> {OTTUIAtlasLayout.CreateAssetMenuPath.Replace("/", " -> ")}", MessageType.Info);
                return;
            }

            using (var change = new EditorGUI.ChangeCheckScope())
            {
                activeTab = GUILayout.Toolbar(activeTab, Tabs);
                EditorGUILayout.Space(6);

                if (activeTab == 0)
                {
                    DrawSettingsTab();
                }
                else
                {
                    DrawEditorTab();
                }

                if (change.changed)
                {
                    EditorUtility.SetDirty(layout);
                    _lastDirtyTime = EditorApplication.timeSinceStartup;

                    // Auto-rebuild: schedule a deferred canvas rebuild so rapid edits
                    // (e.g. typing in a text field) don't fire a rebuild on every keystroke.
                    if (_cbAutoRebuild && !_rebuildPending && CanBuildCanvas())
                    {
                        _rebuildPending = true;
                        EditorApplication.delayCall += () =>
                        {
                            _rebuildPending = false;
                            if (_cbAutoRebuild && CanBuildCanvas())
                                RunCanvasBuilder();
                        };
                    }
                }
            }
        }

        private void DrawTopBar()
        {
            using (new EditorGUILayout.HorizontalScope(EditorStyles.toolbar))
            {
                GUILayout.Label("OTT UI Atlas Layout", GUILayout.Width(180));
                GUILayout.FlexibleSpace();

                LoadBuilderPrefs();

                bool isLayoutReadOnly = layout != null && OTTUIAtlasBaker.IsPackagesPath(AssetDatabase.GetAssetPath(layout));
                bool hasOutputFolder = layout != null && layout.outputFolder != null && !isLayoutReadOnly;
                using (new EditorGUI.DisabledScope(!hasOutputFolder))
                {
                    string bakeAllTooltip = isLayoutReadOnly ? "Checkout atlas to Assets/ first (see Settings tab)." : hasOutputFolder ? "Bake atlas texture, generate & attach Udon script, then rebuild canvas." : "Set Output Folder in Builder & Settings first.";
                    if (GUILayout.Button(new GUIContent("Bake All", bakeAllTooltip), EditorStyles.toolbarButton, GUILayout.Width(65)))
                    {
                        if (!CanBuildCanvas())
                            Debug.LogWarning(LogTag + " Bake All: skipped canvas rebuild -- scene references are incomplete.");
                        RunBuild(true, true, CanBuildCanvas());
                    }
                }

                using (new EditorGUI.DisabledScope(!hasOutputFolder))
                {
                    string bakeTexTooltip = isLayoutReadOnly ? "Checkout atlas to Assets/ first (see Settings tab)." : hasOutputFolder ? "Re-export the atlas image only." : "Set Output Folder in Builder & Settings first.";
                    if (GUILayout.Button(new GUIContent("Bake Texture", bakeTexTooltip), EditorStyles.toolbarButton, GUILayout.Width(90)))
                    {
                        AssetDatabase.SaveAssetIfDirty(layout);
                        OTTUIAtlasBaker.BakeTexture(layout, AssetDatabase.GetAssetPath(layout.outputFolder), bakeBaseName, out var png);
                        if (png) layout.existingAtlasPreview = png;
                        Debug.Log($"{LogTag} Baked texture: {png}");
                    }
                }

                GUILayout.Space(6);

                if (GUILayout.Button("Fit View", EditorStyles.toolbarButton, GUILayout.Width(70)))
                    FrameScreen();

                if (GUILayout.Button("Reset View", EditorStyles.toolbarButton, GUILayout.Width(80)))
                {
                    zoom = 1f;
                    canvasScroll = Vector2.zero;
                    draggingItem = false;
                    didInitView = true;
                    GUIUtility.hotControl = 0;
                    Repaint();
                }
            }
        }

        private void FrameScreen()
        {
            OTTUIAtlasLayout.Frame frame = null;
            if (layout != null && layout.screens != null)
            {
                int si = Mathf.Clamp(selectedScreenIndex, 0, layout.screens.Count - 1);
                var screen = si >= 0 && si < layout.screens.Count ? layout.screens[si] : null;
                if (screen?.frames != null && screen.frames.Count > 0)
                {
                    int fi = Mathf.Clamp(selectedFrameIndex, 0, screen.frames.Count - 1);
                    frame = screen.frames[fi];
                }
            }
            int screenW = frame != null ? Mathf.Max(1, frame.atlasRectPx.width)  : 1;
            int screenH = frame != null ? Mathf.Max(1, frame.atlasRectPx.height) : 1;

            float vw = Mathf.Max(1f, _lastViewRect.width);
            float vh = Mathf.Max(1f, _lastViewRect.height);

            const float padding = 0.92f;
            zoom = Mathf.Min(vw / screenW, vh / screenH) * padding;

            float contentW = screenW * zoom;
            float contentH = screenH * zoom;
            canvasScroll = new Vector2(
                Mathf.Max(0f, (contentW - vw) * 0.5f),
                Mathf.Max(0f, (contentH - vh) * 0.5f));

            didInitView = true;
            Repaint();
        }

        private void DrawSettingsTab()
        {
            // -- Atlas ----------------------------------------------------
            EditorGUILayout.LabelField("Atlas", EditorStyles.boldLabel);

            layout.atlasWidth = EditorGUILayout.IntPopup(
                "Atlas Width",
                layout.atlasWidth,
                new[] { "512", "1024", "2048", "4096" },
                new[] { 512, 1024, 2048, 4096 }
            );

            layout.atlasHeight = EditorGUILayout.IntPopup(
                "Atlas Height",
                layout.atlasHeight,
                new[] { "512", "1024", "2048", "4096" },
                new[] { 512, 1024, 2048, 4096 }
            );

            layout.existingAtlasPreview = (Texture2D)EditorGUILayout.ObjectField(
                "Existing Atlas Preview",
                layout.existingAtlasPreview,
                typeof(Texture2D),
                false
            );
            // layout.renderQuadMaterial = (Material)EditorGUILayout.ObjectField(
            //     new GUIContent("Render Quad Material", "Material assigned to the render quad renderer during canvas build. Leave empty to keep the existing material."),
            //     layout.renderQuadMaterial,
            //     typeof(Material),
            //     false
            // );

            DrawSectionSeparator();

            // -- Script Generation ----------------------------------------
            EditorGUILayout.LabelField("Script Generation", EditorStyles.boldLabel);

            layout.generateScript = EditorGUILayout.Toggle(
                new GUIContent("Generate Script", "If enabled, creates the main GameObject script with bindings for all interactables in this layout. Requires at least the Main Script Template to be assigned."),
                layout.generateScript
            );

            using (new EditorGUI.DisabledScope(!layout.generateScript))
            {
                layout.mainScriptFileName = EditorGUILayout.TextField(
                    new GUIContent("Main Script File Name", "Output file name for the generated main script (without extension)."),
                    layout.mainScriptFileName
                );
                layout.mainScriptOutputFolder = (DefaultAsset)EditorGUILayout.ObjectField(
                    new GUIContent("Main Script Output Folder", "Output folder for the generated main script. This should typically be inside the Assets folder to be included in the project."),
                    layout.mainScriptOutputFolder,
                    typeof(DefaultAsset),
                    false
                );
                // layout.mainScribanTemplate = (ScribanTemplate)EditorGUILayout.ObjectField(
                //     new GUIContent("Main Script Template", "Main/host template for interactables code generation (shared helpers + glue)."),
                //     layout.mainScribanTemplate,
                //     typeof(ScribanTemplate),
                //     false
                // );
                // layout.screenScribanTemplate = (ScribanTemplate)EditorGUILayout.ObjectField(
                //     new GUIContent("Screens Template", "Template for per-screen code generation."),
                //     layout.screenScribanTemplate,
                //     typeof(ScribanTemplate),
                //     false
                // );

                // EditorGUILayout.Space(4);
                // EditorGUILayout.LabelField("Interactable Type Templates", EditorStyles.boldLabel);

                // layout.buttonScribanTemplate = (ScribanTemplate)EditorGUILayout.ObjectField(
                //     new GUIContent("Button Template"),
                //     layout.buttonScribanTemplate,
                //     typeof(ScribanTemplate),
                //     false
                // );
                // layout.inputFieldScribanTemplate = (ScribanTemplate)EditorGUILayout.ObjectField(
                //     new GUIContent("InputField Template"),
                //     layout.inputFieldScribanTemplate,
                //     typeof(ScribanTemplate),
                //     false
                // );
                // layout.outputFieldScribanTemplate = (ScribanTemplate)EditorGUILayout.ObjectField(
                //     new GUIContent("OutputField Template"),
                //     layout.outputFieldScribanTemplate,
                //     typeof(ScribanTemplate),
                //     false
                // );
                // layout.scrollVerticalScribanTemplate = (ScribanTemplate)EditorGUILayout.ObjectField(
                //     new GUIContent("ScrollVertical Template"),
                //     layout.scrollVerticalScribanTemplate,
                //     typeof(ScribanTemplate),
                //     false
                // );
                // layout.scrollHorizontalScribanTemplate = (ScribanTemplate)EditorGUILayout.ObjectField(
                //     new GUIContent("ScrollHorizontal Template"),
                //     layout.scrollHorizontalScribanTemplate,
                //     typeof(ScribanTemplate),
                //     false
                // );
            }

            DrawSectionSeparator();

            // -- Scene Setup ----------------------------------------------
            EditorGUILayout.LabelField("Scene Setup", EditorStyles.boldLabel);

            LoadBuilderPrefs();

            using (var change = new EditorGUI.ChangeCheckScope())
            {
                _sceneRef = (OTTUICanvasBuilder)EditorGUILayout.ObjectField(
                    new GUIContent("Screen Scene Ref", $"{nameof(OTTUICanvasBuilder)} component on a scene object. Add one per screen."),
                    _sceneRef,
                    typeof(OTTUICanvasBuilder),
                    true
                );
                if (change.changed)
                {
                    SaveBuilderPrefs();
                    if (_sceneRef != null && _sceneRef.atlasLayout == null)
                    {
                        Undo.RecordObject(_sceneRef, "Assign Atlas Layout");
                        _sceneRef.atlasLayout = layout;
                        EditorUtility.SetDirty(_sceneRef);
                    }
                    AssignCanvasRoot();
                    AssignTargetController();
                }
            }

            if (_sceneRef == null)
            {
                using (new EditorGUILayout.HorizontalScope())
                {
                    EditorGUILayout.HelpBox(
                        $"No Screen Scene Ref selected. Attach an {nameof(OTTUICanvasBuilder)} component " +
                        $"(via Add Component -> {OTTUICanvasBuilder.AddComponentMenuPath.Replace("/", " -> ")}) to a scene object for each screen.",
                        MessageType.Warning
                    );
                    if (GUILayout.Button("Add to Selected", GUILayout.Width(110), GUILayout.Height(38)))
                    {
                        var go = Selection.activeGameObject;
                        if (go != null)
                        {
                            _sceneRef = Undo.AddComponent<OTTUICanvasBuilder>(go);
                            if (_sceneRef != null)
                            {
                                _sceneRef.atlasLayout = layout;
                                EditorUtility.SetDirty(_sceneRef);
                                SaveBuilderPrefs();
                                AssignCanvasRoot();
                                AssignTargetController();
                            }
                        }
                        else
                        {
                            Debug.LogWarning(LogTag + " Select a GameObject in the Hierarchy first.");
                        }
                    }
                }
            }
            else
            {
                using (var change = new EditorGUI.ChangeCheckScope())
                {
                    EditorGUILayout.Space(6);
                    EditorGUILayout.LabelField("Scene References", EditorStyles.boldLabel);

                    var prevRenderer = _sceneRef.renderQuadRenderer;
                    _sceneRef.renderQuadRenderer = (Renderer)EditorGUILayout.ObjectField(
                        "Render Quad Renderer",
                        _sceneRef.renderQuadRenderer,
                        typeof(Renderer),
                        true
                    );

                    if (_sceneRef.renderQuadRenderer != prevRenderer)
                    {
                        _sceneRef.canvasRoot = null;
                        AssignCanvasRoot();
                        AssignTargetController();
                    }

                    _sceneRef.canvasRoot = (Transform)EditorGUILayout.ObjectField(
                        "Canvas Root",
                        _sceneRef.canvasRoot,
                        typeof(Transform),
                        true
                    );
                    _sceneRef.targetScreenController = (Component)EditorGUILayout.ObjectField(
                        "Target Screen Controller",
                        _sceneRef.targetScreenController,
                        typeof(Component),
                        true
                    );
                    _sceneRef.mqttManager = (Component)EditorGUILayout.ObjectField(
                        "MQTT Manager",
                        _sceneRef.mqttManager,
                        typeof(Component),
                        true
                    );
                    _sceneRef.connectionId = EditorGUILayout.IntField("Connection ID", _sceneRef.connectionId);
                    _sceneRef.mqttTopicPrefix = EditorGUILayout.TextField("MQTT Topic Prefix", _sceneRef.mqttTopicPrefix);

                    EditorGUILayout.Space(4);
                    using (new EditorGUILayout.HorizontalScope())
                    {
                        using (new EditorGUI.DisabledScope(_sceneRef.renderQuadRenderer == null))
                            if (GUILayout.Button("Select Render Quad"))
                                Selection.activeObject = _sceneRef.renderQuadRenderer.gameObject;
                        using (new EditorGUI.DisabledScope(_sceneRef.canvasRoot == null))
                            if (GUILayout.Button("Select Canvas Root"))
                                Selection.activeObject = _sceneRef.canvasRoot.gameObject;
                    }
                    using (new EditorGUILayout.HorizontalScope())
                    {
                        using (new EditorGUI.DisabledScope(_sceneRef.targetScreenController == null))
                            if (GUILayout.Button("Select Controller"))
                                Selection.activeObject = _sceneRef.targetScreenController.gameObject;
                        using (new EditorGUI.DisabledScope(_sceneRef.targetScreenController == null))
                            if (GUILayout.Button(new GUIContent("Re-normalize", "Re-resolve the UdonBehaviour companion on the controller GameObject. Run this after UdonSharp has compiled if the controller was just added.")))
                            {
                                var normalized = NormalizeToUdonBehaviour(_sceneRef.targetScreenController);
                                if (normalized != _sceneRef.targetScreenController)
                                {
                                    Undo.RecordObject(_sceneRef, "Re-normalize Screen Controller");
                                    _sceneRef.targetScreenController = normalized;
                                    EditorUtility.SetDirty(_sceneRef);
                                }
                            }
                    }

                    EditorGUILayout.Space(6);
                    EditorGUILayout.LabelField("Build Settings", EditorStyles.boldLabel);

                    _cbLogVerbose = EditorGUILayout.ToggleLeft("Verbose Log", _cbLogVerbose);
                    _sceneRef.canvasForwardOffsetMeters = EditorGUILayout.FloatField("Canvas Forward Offset (m)", _sceneRef.canvasForwardOffsetMeters);
                    _sceneRef.uiUnitsPerMeter = EditorGUILayout.FloatField("UI Units Per Meter", _sceneRef.uiUnitsPerMeter);
                    _sceneRef.scaleWithObject = EditorGUILayout.Toggle(
                        new GUIContent("Scale With Object", "The UI grows and shrinks with the scale of the Canvas Builder's object. Off: UI Units Per Meter applies at every scale."),
                        _sceneRef.scaleWithObject);
                    _sceneRef.deleteOrphans = EditorGUILayout.Toggle("Delete Orphans", _sceneRef.deleteOrphans);

                    if (change.changed)
                    {
                        _sceneRef.targetScreenController = NormalizeToUdonBehaviour(_sceneRef.targetScreenController);
                        AssignCanvasRoot();
                        EditorUtility.SetDirty(_sceneRef);
                        SaveBuilderPrefs();
                    }
                }

                if (_sceneRef.targetScreenController != null)
                {
                    var udonType = AppDomain.CurrentDomain
                        .GetAssemblies()
                        .Select(a => a.GetType("VRC.Udon.UdonBehaviour", throwOnError: false))
                        .FirstOrDefault(t => t != null);
                    if (udonType != null && !udonType.IsInstanceOfType(_sceneRef.targetScreenController))
                        EditorGUILayout.HelpBox(
                            "Target Screen Controller is not an UdonBehaviour. Button clicks will not be wired. " +
                            "Wait for UdonSharp to compile, then press Re-normalize.",
                            MessageType.Warning
                        );
                }
            }

            DrawSectionSeparator();

            // -- Atlas Checkout (read-only package warning) ----------------
            if (layout != null && OTTUIAtlasBaker.IsPackagesPath(AssetDatabase.GetAssetPath(layout)))
            {
                EditorGUILayout.HelpBox(
                    "This atlas lives in a read-only package directory. Check it out to Assets/ before baking or editing output paths.",
                    MessageType.Warning);
                if (GUILayout.Button("Checkout Atlas to Assets/"))
                {
                    var checkedOut = OTTUIAtlasBaker.CheckoutAtlas(layout);
                    if (checkedOut != null)
                    {
                        layout = checkedOut;
                        EditorUtility.SetDirty(layout);
                        Repaint();
                    }
                }
                EditorGUILayout.Space(6);
            }

            // -- Bake / Build ---------------------------------------------
            EditorGUILayout.LabelField("Bake / Build", EditorStyles.boldLabel);

            layout.outputFolder = (DefaultAsset)EditorGUILayout.ObjectField("Output Folder", layout.outputFolder, typeof(DefaultAsset), false);
            var baseNameRow = EditorGUILayout.GetControlRect();
            bakeBaseName = EditorGUI.TextField(baseNameRow,
                new GUIContent("Base Name", "File base name for the baked atlas texture and script. Leave empty to use the layout asset name."),
                bakeBaseName);
            if (string.IsNullOrEmpty(bakeBaseName) && Event.current.type == EventType.Repaint)
            {
                var placeholderRect = new Rect(baseNameRow.x + EditorGUIUtility.labelWidth, baseNameRow.y, baseNameRow.width - EditorGUIUtility.labelWidth, baseNameRow.height);
                GUI.Label(placeholderRect, layout.name, PlaceholderStyle);
            }

            EditorGUILayout.Space(6);

            using (var c = new EditorGUI.ChangeCheckScope())
            {
                _doBakeScript   = EditorGUILayout.ToggleLeft(
                    new GUIContent("Bake & Attach Udon Script",
                        "Generates the Udon script from the current layout and attaches it to the ScreenController. " +
                        "Run when you have changed atlas tiles, screens, frames, layers, or interactables."),
                    _doBakeScript);
                _doBakeTexture  = EditorGUILayout.ToggleLeft(
                    new GUIContent("Bake Texture",
                        "Re-exports the atlas image without regenerating the script or rebuilding the canvas. " +
                        "Use when only the visual tile content has changed."),
                    _doBakeTexture);
                _doBuildCanvas  = EditorGUILayout.ToggleLeft(
                    new GUIContent("Build Canvas & Bake Udon Script values",
                        "Rebuilds the scene canvas and bakes position/size values into the Udon script. " +
                        "Run alone (without Bake Script) only if you changed canvas layout settings like positions or sizes."),
                    _doBuildCanvas);
                if (c.changed) SaveBuilderPrefs();
            }

            EditorGUILayout.Space(6);

            bool isReadOnly    = layout != null && OTTUIAtlasBaker.IsPackagesPath(AssetDatabase.GetAssetPath(layout));
            bool bakeBlocked   = (_doBakeScript || _doBakeTexture) && layout.outputFolder == null;
            bool canvasBlocked = _doBuildCanvas && !CanBuildCanvas();
            bool anyStep       = _doBakeScript || _doBakeTexture || _doBuildCanvas;

            using (new EditorGUILayout.HorizontalScope())
            {
                using (new EditorGUI.DisabledScope(!anyStep || bakeBlocked || canvasBlocked || isReadOnly))
                {
                    if (GUILayout.Button("Build", GUILayout.Height(32)))
                    {
                        RunBuild(_doBakeScript, _doBakeTexture, _doBuildCanvas);
                    }
                }

                using (var c = new EditorGUI.ChangeCheckScope())
                {
                    _cbAutoRebuild = GUILayout.Toggle(
                        _cbAutoRebuild,
                        new GUIContent("Auto Rebuild Canvas",
                            "When enabled, the canvas is automatically rebuilt after any layout change in the Editor tab. " +
                            "Requires all scene references to be assigned."),
                        GUILayout.Height(32)
                    );
                    if (c.changed) SaveBuilderPrefs();
                }
            }

            if (SessionState.GetBool(StateKey_BuildPending, false))
                EditorGUILayout.HelpBox("The build continues by itself when Unity has compiled the new script. If nothing happens, check the Console for compile errors.", MessageType.Info);
            if (bakeBlocked)
                EditorGUILayout.HelpBox("Output Folder must be set to bake the atlas.", MessageType.Warning);
            if (canvasBlocked)
                EditorGUILayout.HelpBox("Scene references are incomplete -- cannot build canvas.", MessageType.Warning);
            if (_cbAutoRebuild && !CanBuildCanvas())
                EditorGUILayout.HelpBox("Auto Rebuild is on but scene references are missing (Renderer, Canvas Root, or Controller).", MessageType.Warning);
        }

        private static void DrawSectionSeparator()
        {
            EditorGUILayout.Space(8);
            var rect = GUILayoutUtility.GetRect(float.MaxValue, 1f);
            EditorGUI.DrawRect(rect, new Color(0.3f, 0.3f, 0.3f, 0.5f));
            EditorGUILayout.Space(8);
        }

        private void DrawEditorTab()
        {
            DrawTopBar();
            DrawSplitView();
        }

        private void DrawSplitView()
        {
            leftPaneWidth = Mathf.Clamp(leftPaneWidth, 300f, position.width - 300f);

            using (new EditorGUILayout.HorizontalScope(GUILayout.ExpandWidth(true), GUILayout.ExpandHeight(true)))
            {
                using (new GUILayout.VerticalScope(GUILayout.Width(leftPaneWidth), GUILayout.ExpandHeight(true)))
                {
                    DrawScreensAndLayersUI();
                }

                using (new GUILayout.VerticalScope(GUILayout.ExpandWidth(true), GUILayout.ExpandHeight(true)))
                {
                    // Right side: canvas on the left, interactables editor on the right.
                    using (new EditorGUILayout.HorizontalScope(GUILayout.ExpandWidth(true), GUILayout.ExpandHeight(true)))
                    {
                        GUILayout.Box(
                            GUIContent.none,
                            GUILayout.Width(2),
                            GUILayout.ExpandHeight(true)
                        );
                        using (new GUILayout.VerticalScope(GUILayout.ExpandWidth(true), GUILayout.ExpandHeight(true)))
                        {
                            DrawScreenPreviewCanvas();
                        }

                        using (new GUILayout.VerticalScope(GUILayout.Width(380f), GUILayout.ExpandHeight(true)))
                        {
                            DrawInteractablesRightPane();
                        }
                    }
                }
            }
        }

        private void DrawScreensAndLayersUI()
        {
            if (layout.screens == null)
                layout.screens = new System.Collections.Generic.List<OTTUIAtlasLayout.Screen>();

            EditorGUILayout.LabelField("Screens", EditorStyles.boldLabel);

            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button("Add Screen"))
                {
                    Undo.RecordObject(layout, "Add Screen");
                    layout.screens.Add(new OTTUIAtlasLayout.Screen
                    {
                        name = $"Screen{layout.screens.Count + 1}",
                        frames = new System.Collections.Generic.List<OTTUIAtlasLayout.Frame>
                        {
                            new OTTUIAtlasLayout.Frame
                            {
                                name = "Frame1",
                                atlasRectPx = new RectInt(0, 0, 512, 512),
                                layers = new System.Collections.Generic.List<OTTUIAtlasLayout.Layer>()
                            }
                        },
                        interactables = new System.Collections.Generic.List<OTTUIAtlasLayout.Interactable>()
                    });

                    selectedScreenIndex = layout.screens.Count - 1;
                    selectedFrameIndex = 0;
                    selectedLayerIndex = -1;
                    selectedInteractableIndex = -1;
                    activeKind = ActiveKind.Layer;
                    EditorUtility.SetDirty(layout);
                }

                using (new EditorGUI.DisabledScope(selectedScreenIndex < 0 || selectedScreenIndex >= layout.screens.Count))
                {
                    if (GUILayout.Button("Clone Screen"))
                    {
                        var src = layout.screens[selectedScreenIndex];
                        if (src != null)
                        {
                            InitializeFrames(src);

                            // Place each cloned frame in a free atlas slot.
                            // We accumulate the rects we've already reserved so each
                            // subsequent frame doesn't collide with previous ones.
                            var extraOccupied = new List<RectInt>();
                            var frameRects = new List<RectInt>();
                            bool atlasFull = false;

                            foreach (var srcFrame in src.frames)
                            {
                                if (srcFrame == null) { frameRects.Add(default); continue; }
                                int fw = srcFrame.atlasRectPx.width;
                                int fh = srcFrame.atlasRectPx.height;

                                if (!TryFindFreeAtlasRect(layout, fw, fh, out var slot, extraOccupied))
                                {
                                    atlasFull = true;
                                    break;
                                }
                                frameRects.Add(slot);
                                extraOccupied.Add(slot);
                            }

                            if (atlasFull)
                            {
                                EditorUtility.DisplayDialog("Atlas Full",
                                    $"Not enough free space in the {layout.atlasWidth}x{layout.atlasHeight} atlas " +
                                    "to clone all frames of this screen.\n" +
                                    "Increase the atlas size or remove unused frames first.",
                                    "OK");
                            }
                            else
                            {
                                var clone = CloneScreen(src);
                                for (int fi = 0; fi < clone.frames.Count && fi < frameRects.Count; fi++)
                                {
                                    if (clone.frames[fi] != null)
                                        clone.frames[fi].atlasRectPx = frameRects[fi];
                                }
                                clone.name = MakeUniqueScreenName(layout, $"{src.name} Copy");

                                Undo.RecordObject(layout, "Clone Screen");
                                layout.screens.Insert(selectedScreenIndex + 1, clone);
                                selectedScreenIndex = selectedScreenIndex + 1;
                                selectedFrameIndex = 0;
                                selectedLayerIndex = -1;
                                selectedInteractableIndex = -1;
                                activeKind = ActiveKind.Layer;

                                EditorUtility.SetDirty(layout);
                                GUI.FocusControl(null);
                            }
                        }
                    }

                    if (GUILayout.Button("Remove Screen"))
                    {
                        if (ConfirmRemove("Screen", layout.screens[selectedScreenIndex]?.name))
                        {
                            Undo.RecordObject(layout, "Remove Screen");
                            layout.screens.RemoveAt(selectedScreenIndex);
                            selectedScreenIndex = Mathf.Clamp(selectedScreenIndex - 1, -1, layout.screens.Count - 1);
                            selectedFrameIndex = 0;
                            selectedLayerIndex = -1;
                            selectedInteractableIndex = -1;
                            activeKind = ActiveKind.Layer;
                            EditorUtility.SetDirty(layout);
                        }
                    }
                }
            }

            if (layout.screens.Count == 0)
            {
                EditorGUILayout.HelpBox("Add at least one screen. Screens are what gets baked into the atlas.", MessageType.Info);
                return;
            }

            // Screen selection
            var screenNames = layout.screens.Select(s => s == null ? "(null)" : s.enabled ? s.name ?? "(null)" : (s.name ?? "(null)") + " (disabled)").ToArray();
            selectedScreenIndex = Mathf.Clamp(selectedScreenIndex, 0, layout.screens.Count - 1);
            selectedScreenIndex = EditorGUILayout.Popup("Active Screen", selectedScreenIndex, screenNames);

            var screen = layout.screens[selectedScreenIndex];
            InitializeFrames(screen);
            if (screen.frames == null)
                screen.frames = new System.Collections.Generic.List<OTTUIAtlasLayout.Frame>();
            if (screen.interactables == null)
                screen.interactables = new System.Collections.Generic.List<OTTUIAtlasLayout.Interactable>();

            screen.name = EditorGUILayout.TextField("Name", screen.name);
            screen.enabled = EditorGUILayout.Toggle(new GUIContent("Enabled", "Disabled screens are excluded from atlas/script baking and the canvas build."), screen.enabled);
            if (!screen.enabled)
                EditorGUILayout.HelpBox("This screen is disabled and will not be baked. Re-bake the script/atlas and rebuild the canvas after toggling.", MessageType.Warning);

            EditorGUILayout.Space(6);
            EditorGUILayout.LabelField("Frames", EditorStyles.boldLabel);

            selectedFrameIndex = Mathf.Clamp(selectedFrameIndex, 0, Mathf.Max(0, screen.frames.Count - 1));

        using (new EditorGUILayout.HorizontalScope())
            {
                EditorGUILayout.LabelField("Active Frame", GUILayout.Width(100));
                GUILayout.FlexibleSpace();
                var currentFrame = (screen.frames.Count > 0 && selectedFrameIndex >= 0 && selectedFrameIndex < screen.frames.Count)
                    ? screen.frames[selectedFrameIndex]
                    : null;
                var currentFrameName = currentFrame != null ? (currentFrame.name ?? "(null)") : "(none)";
                if (currentFrame != null && !currentFrame.enabled)
                    currentFrameName += " (disabled)";
                EditorGUILayout.LabelField(currentFrameName, EditorStyles.miniBoldLabel);
            }
            // Frame selection (Prev / Next instead of dropdown)
            using (new EditorGUILayout.HorizontalScope())
            {
                using (new EditorGUI.DisabledScope(screen.frames.Count <= 1))
                {
                    if (GUILayout.Button("Start Frame", GUILayout.Width(80)))
                    {
                        selectedFrameIndex = 0;
                        selectedLayerIndex = -1;
                        activeKind = ActiveKind.Layer;
                        GUI.FocusControl(null);
                        Repaint();
                    }
                    if (GUILayout.Button("< Prev", GUILayout.Width(70)))
                    {
                        selectedFrameIndex = (selectedFrameIndex - 1 + screen.frames.Count) % screen.frames.Count;
                        selectedLayerIndex = -1;
                        activeKind = ActiveKind.Layer;
                        GUI.FocusControl(null);
                        Repaint();
                    }

                    if (GUILayout.Button("Next >", GUILayout.Width(70)))
                    {
                        selectedFrameIndex = (selectedFrameIndex + 1) % screen.frames.Count;
                        selectedLayerIndex = -1;
                        activeKind = ActiveKind.Layer;
                        GUI.FocusControl(null);
                        Repaint();
                    }
                    if (GUILayout.Button("Last Frame", GUILayout.Width(80)))
                    {
                        selectedFrameIndex = screen.frames.Count - 1;
                        selectedLayerIndex = -1;
                        activeKind = ActiveKind.Layer;
                        GUI.FocusControl(null);
                        Repaint();
                    }
                }
            }

            var frame = (screen.frames.Count > 0 && selectedFrameIndex >= 0 && selectedFrameIndex < screen.frames.Count)
                ? screen.frames[selectedFrameIndex]
                : null;

            if (frame == null)
            {
                EditorGUILayout.HelpBox("This screen has no frames. Add a frame to start placing layers.", MessageType.Warning);
                return;
            }
            if (frame.layers == null)
                frame.layers = new System.Collections.Generic.List<OTTUIAtlasLayout.Layer>();

            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button("Add Frame (Clone)"))
                {
                    var srcFrame = frame;
                    int fw = srcFrame.atlasRectPx.width;
                    int fh = srcFrame.atlasRectPx.height;

                    if (!TryFindFreeAtlasRect(layout, fw, fh, out var freeRect))
                    {
                        EditorUtility.DisplayDialog("Atlas Full",
                            $"No free {fw}x{fh} region in the {layout.atlasWidth}x{layout.atlasHeight} atlas.\n" +
                            "Increase the atlas size or remove unused frames first.",
                            "OK");
                    }
                    else
                    {
                        var cloneFrame = CloneFrame(srcFrame);
                        cloneFrame.name = MakeUniqueFrameName(screen, "Frame");
                        cloneFrame.atlasRectPx = freeRect;

                        Undo.RecordObject(layout, "Add Frame");
                        screen.frames.Add(cloneFrame);
                        selectedFrameIndex = screen.frames.Count - 1;
                        selectedLayerIndex = -1;
                        activeKind = ActiveKind.Layer;
                        EditorUtility.SetDirty(layout);
                        GUI.FocusControl(null);
                    }
                }

                using (new EditorGUI.DisabledScope(screen.frames.Count == 0))
                {
                    if (GUILayout.Button("Remove Frame"))
                    {
                        if (ConfirmRemove("Frame", frame?.name))
                        {
                            Undo.RecordObject(layout, "Remove Frame");
                            screen.frames.RemoveAt(selectedFrameIndex);
                            selectedFrameIndex = Mathf.Clamp(selectedFrameIndex - 1, 0, screen.frames.Count - 1);
                            selectedLayerIndex = -1;
                            activeKind = ActiveKind.Layer;
                            EditorUtility.SetDirty(layout);
                            GUI.FocusControl(null);
                        }
                    }
                }
            }

            EditorGUILayout.Space(6);
            EditorGUILayout.LabelField("Frame Settings", EditorStyles.boldLabel);

            frame.name = EditorGUILayout.TextField("Frame Name", frame.name);
            frame.enabled = EditorGUILayout.Toggle(new GUIContent("Enabled", "Disabled frames are excluded from baking and MQTT state navigation."), frame.enabled);
            if (!frame.enabled)
                EditorGUILayout.HelpBox("This frame is disabled and will not be baked. Re-bake the script/atlas and rebuild the canvas after toggling.", MessageType.Warning);
            frame.atlasRectPx = DrawRectInt("Atlas Rect (px)", frame.atlasRectPx);

            // ---------------- Layers ----------------
            EditorGUILayout.Space(6);
            EditorGUILayout.LabelField("Layers (Texture / Sprite / Text)", EditorStyles.boldLabel);

            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button("Add Layer"))
                {
                    int nextOrder = (frame.layers.Count == 0) ? 0 : frame.layers.Max(l => l?.order ?? 0) + 1;
                    Undo.RecordObject(layout, "Add Layer");
                    frame.layers.Add(new OTTUIAtlasLayout.Layer
                    {
                        name = $"Layer{frame.layers.Count + 1}",
                        order = nextOrder,
                        enabled = true,
                        locked = false,
                        sourceType = OTTUIAtlasLayout.Layer.LayerSourceType.Texture,
                        texture = null,
                        sprite = null,
                        textSource = null,
                        rectPx = new RectInt(0, 0, 128, 128),
                    });
                    selectedLayerIndex = frame.layers.Count - 1;
                    activeKind = ActiveKind.Layer;
                    EditorUtility.SetDirty(layout);
                    GUI.FocusControl(null);
                }

                var srcLayer = (selectedLayerIndex >= 0 && selectedLayerIndex < frame.layers.Count)
                    ? frame.layers[selectedLayerIndex] : null;
                using (new EditorGUI.DisabledScope(srcLayer == null))
                {
                    if (GUILayout.Button("Clone Layer") && srcLayer != null)
                    {
                        int insertOrder = srcLayer.order + 1;
                        foreach (var l in frame.layers)
                            if (l != null && l.order >= insertOrder) l.order++;
                        Undo.RecordObject(layout, "Clone Layer");
                        var clone = new OTTUIAtlasLayout.Layer
                        {
                            name        = srcLayer.name + " (Clone)",
                            order       = insertOrder,
                            enabled     = srcLayer.enabled,
                            locked      = srcLayer.locked,
                            sourceType       = srcLayer.sourceType,
                            texture          = srcLayer.texture,
                            sprite           = srcLayer.sprite,
                            solidColor       = srcLayer.solidColor,
                            colorFillMode    = srcLayer.colorFillMode,
                            gradientDirection= srcLayer.gradientDirection,
                            colorFillGradient= CopyGradient(srcLayer.colorFillGradient),
                            tint                  = srcLayer.tint,
                            useTintGradient       = srcLayer.useTintGradient,
                            tintGradient          = CopyGradient(srcLayer.tintGradient),
                            tintGradientDirection = srcLayer.tintGradientDirection,
                            textSource  = new OTTUIAtlasLayout.Layer.TextSource
                            {
                                text        = srcLayer.textSource.text,
                                font        = srcLayer.textSource.font,
                                fontStyle   = srcLayer.textSource.fontStyle,
                                autoSize    = srcLayer.textSource.autoSize,
                                fontSize    = srcLayer.textSource.fontSize,
                                minSize     = srcLayer.textSource.minSize,
                                maxSize     = srcLayer.textSource.maxSize,
                                color       = srcLayer.textSource.color,
                                alignment   = srcLayer.textSource.alignment,
                                wordWrap    = srcLayer.textSource.wordWrap,
                                padding     = srcLayer.textSource.padding,
                            },
                            rectPx          = srcLayer.rectPx,
                            rotationDeg     = srcLayer.rotationDeg,
                            repeatX         = srcLayer.repeatX,
                            repeatY         = srcLayer.repeatY,
                            repeatSpacingX  = srcLayer.repeatSpacingX,
                            repeatSpacingY  = srcLayer.repeatSpacingY,
                            clipToRect      = srcLayer.clipToRect,
                            clipRectPx      = srcLayer.clipRectPx,
                            preserveAlpha   = srcLayer.preserveAlpha,
                        };
                        frame.layers.Insert(selectedLayerIndex + 1, clone);
                        selectedLayerIndex++;
                        activeKind = ActiveKind.Layer;
                        EditorUtility.SetDirty(layout);
                        GUI.FocusControl(null);
                    }

                    if (GUILayout.Button("Clone to Frame...") && srcLayer != null)
                    {
                        var layerToClone = srcLayer;
                        var menu = new GenericMenu();
                        for (int si = 0; si < layout.screens.Count; si++)
                        {
                            var scr = layout.screens[si];
                            if (scr?.frames == null) continue;
                            for (int fi = 0; fi < scr.frames.Count; fi++)
                            {
                                var targetFrame = scr.frames[fi];
                                if (targetFrame == null) continue;
                                bool isCurrent = si == selectedScreenIndex && fi == selectedFrameIndex;
                                var label = new GUIContent($"{scr.name}/{targetFrame.name}" + (isCurrent ? " (current)" : ""));
                                if (isCurrent)
                                {
                                    menu.AddDisabledItem(label);
                                }
                                else
                                {
                                    var capturedFrame = targetFrame;
                                    menu.AddItem(label, false, () =>
                                    {
                                        capturedFrame.layers ??= new List<OTTUIAtlasLayout.Layer>();
                                        int nextOrder = capturedFrame.layers.Count == 0 ? 0 : capturedFrame.layers.Max(l => l?.order ?? 0) + 1;
                                        Undo.RecordObject(layout, "Clone Layer to Frame");
                                        capturedFrame.layers.Add(DeepCopyLayer(layerToClone, nextOrder));
                                        EditorUtility.SetDirty(layout);
                                    });
                                }
                            }
                        }
                        menu.ShowAsContext();
                    }
                }

                if (GUILayout.Button("Add Layers via Selection (Textures/Sprites)"))
                {
                    Undo.RecordObject(layout, "Add Layers");
                    foreach (var obj in Selection.objects)
                    {
                        if (obj is Texture2D tex)
                        {
                            int nextOrder = (frame.layers.Count == 0) ? 0 : frame.layers.Max(l => l?.order ?? 0) + 1;
                            frame.layers.Add(new OTTUIAtlasLayout.Layer
                            {
                                name = tex.name,
                                order = nextOrder,
                                enabled = true,
                                locked = false,
                                sourceType = OTTUIAtlasLayout.Layer.LayerSourceType.Texture,
                                texture = tex,
                                sprite = null,
                                textSource = null,
                                rectPx = new RectInt(0, 0, tex.width, tex.height),
                            });
                        }
                        else if (obj is Sprite spr)
                        {
                            int nextOrder = (frame.layers.Count == 0) ? 0 : frame.layers.Max(l => l?.order ?? 0) + 1;
                            var tr = spr.textureRect;
                            frame.layers.Add(new OTTUIAtlasLayout.Layer
                            {
                                name = spr.name,
                                order = nextOrder,
                                enabled = true,
                                locked = false,
                                sourceType = OTTUIAtlasLayout.Layer.LayerSourceType.Sprite,
                                texture = null,
                                sprite = spr,
                                textSource = null,
                                rectPx = new RectInt(0, 0, Mathf.RoundToInt(tr.width), Mathf.RoundToInt(tr.height)),
                            });
                        }
                    }

                    if (frame.layers.Count > 0)
                    {
                        selectedLayerIndex = Mathf.Clamp(frame.layers.Count - 1, 0, frame.layers.Count - 1);
                        activeKind = ActiveKind.Layer;
                    }
                    EditorUtility.SetDirty(layout);
                    GUI.FocusControl(null);
                }
            }


            leftScroll = EditorGUILayout.BeginScrollView(leftScroll, GUILayout.ExpandHeight(true));

            if (frame.layers.Count > 0)
            {
                // show in bake order, but editing writes to the real layer objects
                var orderedLayers = frame.layers
                    .Select((l, idx) => (layer: l, idx))
                    .Where(x => x.layer != null)
                    .OrderBy(x => x.layer.order)
                    .ToList();

                selectedLayerIndex = Mathf.Clamp(selectedLayerIndex, 0, frame.layers.Count - 1);

                for (int displayIdx = 0; displayIdx < orderedLayers.Count; displayIdx++)
                {
                    var item = orderedLayers[displayIdx];
                    var layer = item.layer;
                    int idx = item.idx;

                    bool isSel = idx == selectedLayerIndex && activeKind == ActiveKind.Layer;
                    var savedBg = GUI.backgroundColor;
                    if (displayIdx % 2 != 0)
                        GUI.backgroundColor = EditorGUIUtility.isProSkin
                            ? new Color(0.24f, 0.24f, 0.24f)
                            : new Color(0.82f, 0.82f, 0.82f);
                    Rect layerRowRect = default;
                    using (var layerScope = new EditorGUILayout.VerticalScope("box"))
                    {
                        layerRowRect = layerScope.rect;
                        GUI.backgroundColor = savedBg;
                        using (new EditorGUILayout.HorizontalScope())
                        {
                            string rowLabel = "Select Layer";

                            if (GUILayout.Button(rowLabel, EditorStyles.miniButton))
                            {
                                selectedLayerIndex = idx;
                                activeKind = ActiveKind.Layer;
                                GUI.FocusControl(null);
                                Repaint();
                            }

                            GUILayout.FlexibleSpace();

                            using (new EditorGUI.DisabledScope(displayIdx == 0))
                            {
                                if (GUILayout.Button("^", EditorStyles.miniButton, GUILayout.Width(22)))
                                {
                                    Undo.RecordObject(layout, "Reorder Layer");
                                    (layer.order, orderedLayers[displayIdx - 1].layer.order) = (orderedLayers[displayIdx - 1].layer.order, layer.order);
                                    EditorUtility.SetDirty(layout);
                                    GUI.FocusControl(null);
                                    break;
                                }
                            }
                            using (new EditorGUI.DisabledScope(displayIdx >= orderedLayers.Count - 1))
                            {
                                if (GUILayout.Button("v", EditorStyles.miniButton, GUILayout.Width(22)))
                                {
                                    Undo.RecordObject(layout, "Reorder Layer");
                                    (layer.order, orderedLayers[displayIdx + 1].layer.order) = (orderedLayers[displayIdx + 1].layer.order, layer.order);
                                    EditorUtility.SetDirty(layout);
                                    GUI.FocusControl(null);
                                    break;
                                }
                            }

                            layer.enabled = GUILayout.Toggle(layer.enabled, "Enabled", EditorStyles.miniButtonLeft, GUILayout.Width(70));
                            layer.locked = GUILayout.Toggle(layer.locked, "Lock", EditorStyles.miniButtonMid, GUILayout.Width(50));

                            if (GUILayout.Button("Remove", EditorStyles.miniButtonRight, GUILayout.Width(70)))
                            {
                                if (ConfirmRemove("Layer", layer?.name, $"Order: {layer?.order}"))
                                {
                                    Undo.RecordObject(layout, "Remove Layer");
                                    frame.layers.RemoveAt(idx);
                                    selectedLayerIndex = Mathf.Clamp(selectedLayerIndex, -1, frame.layers.Count - 1);
                                    EditorUtility.SetDirty(layout);
                                    GUI.FocusControl(null);
                                    break; // indices invalid now
                                }
                            }
                        }

                                                using (var nameCC = new EditorGUI.ChangeCheckScope())
                        {
                            string newName = EditorGUILayout.TextField("Name", layer.name);
                            if (nameCC.changed)
                            {
                                Undo.RecordObject(layout, "Rename Layer");
                                layer.name = newName;
                                EditorUtility.SetDirty(layout);
                            }
                        }

                        using (var cc = new EditorGUI.ChangeCheckScope())
                        {
                            layer.sourceType = (OTTUIAtlasLayout.Layer.LayerSourceType)EditorGUILayout.EnumPopup("Source Type", layer.sourceType);
                            if (cc.changed)
                            {
                                // Keep fields mutually exclusive to avoid confusion.
                                if (layer.sourceType == OTTUIAtlasLayout.Layer.LayerSourceType.Texture)
                                {
                                    layer.sprite = null;
                                    // keep textSource as-is (harmless)
                                    // keep textSource/solidColor as-is (harmless)
                                }
                                else if (layer.sourceType == OTTUIAtlasLayout.Layer.LayerSourceType.Sprite)
                                {
                                     layer.texture = null;
                                    // keep textSource/solidColor as-is (harmless)
                                }
                                else if (layer.sourceType == OTTUIAtlasLayout.Layer.LayerSourceType.ColorFill)
                                {
                                    layer.texture = null;
                                    layer.sprite = null;
                                    // keep textSource as-is (harmless)
                                }
                                else // Text
                                {
                                    layer.texture = null;
                                    layer.sprite = null;
                                    if (layer.textSource == null) layer.textSource = new OTTUIAtlasLayout.Layer.TextSource();
                                }

                                EditorUtility.SetDirty(layout);
                            }
                        }

                        if (layer.sourceType == OTTUIAtlasLayout.Layer.LayerSourceType.Texture)
                        {
                            layer.texture = (Texture2D)EditorGUILayout.ObjectField("Texture", layer.texture, typeof(Texture2D), false);
                            layer.useTintGradient = EditorGUILayout.Toggle(new GUIContent("Gradient Tint", "Use a gradient as the multiply tint instead of a flat color."), layer.useTintGradient);
                            if (layer.useTintGradient)
                            {
                                layer.tintGradientDirection = (OTTUIAtlasLayout.Layer.GradientDirection)EditorGUILayout.EnumPopup("Direction", layer.tintGradientDirection);
                                if (layer.tintGradient == null) layer.tintGradient = new Gradient();
                                DrawTintGradientField(layout, layer);
                            }
                            else
                            {
                                layer.tint = EditorGUILayout.ColorField(new GUIContent("Tint", "Multiply color/alpha applied over the texture during bake. White = no tint."), layer.tint);
                            }
                            layer.preserveAlpha = EditorGUILayout.Toggle(new GUIContent("Preserve Alpha", "Only paint over already-opaque pixels; the destination alpha is not modified."), layer.preserveAlpha);
                        }
                        else if (layer.sourceType == OTTUIAtlasLayout.Layer.LayerSourceType.ColorFill)
                        {
                            layer.colorFillMode = (OTTUIAtlasLayout.Layer.ColorFillMode)EditorGUILayout.EnumPopup("Fill Mode", layer.colorFillMode);
                            if (layer.colorFillMode == OTTUIAtlasLayout.Layer.ColorFillMode.Solid)
                            {
                                layer.solidColor = EditorGUILayout.ColorField("Color", layer.solidColor);
                            }
                            else
                            {
                                layer.gradientDirection = (OTTUIAtlasLayout.Layer.GradientDirection)EditorGUILayout.EnumPopup("Direction", layer.gradientDirection);
                                if (layer.colorFillGradient == null) layer.colorFillGradient = new Gradient();
                                DrawCustomGradientField(layout, layer);
                            }
                            layer.preserveAlpha = EditorGUILayout.Toggle(new GUIContent("Preserve Alpha", "Only paint over already-opaque pixels; the destination alpha is not modified."), layer.preserveAlpha);
                        }
                        else if (layer.sourceType == OTTUIAtlasLayout.Layer.LayerSourceType.Sprite)
                        {
                            layer.sprite = (Sprite)EditorGUILayout.ObjectField("Sprite", layer.sprite, typeof(Sprite), false);
                            layer.useTintGradient = EditorGUILayout.Toggle(new GUIContent("Gradient Tint", "Use a gradient as the multiply tint instead of a flat color."), layer.useTintGradient);
                            if (layer.useTintGradient)
                            {
                                layer.tintGradientDirection = (OTTUIAtlasLayout.Layer.GradientDirection)EditorGUILayout.EnumPopup("Direction", layer.tintGradientDirection);
                                if (layer.tintGradient == null) layer.tintGradient = new Gradient();
                                DrawTintGradientField(layout, layer);
                            }
                            else
                            {
                                layer.tint = EditorGUILayout.ColorField(new GUIContent("Tint", "Multiply color/alpha applied over the sprite during bake. White = no tint."), layer.tint);
                            }
                            layer.preserveAlpha = EditorGUILayout.Toggle(new GUIContent("Preserve Alpha", "Only paint over already-opaque pixels; the destination alpha is not modified."), layer.preserveAlpha);
                        }
                        else // Text
                        {
                            EditorGUILayout.LabelField("Text", EditorStyles.boldLabel);

                            if (layer.textSource == null)
                                layer.textSource = new OTTUIAtlasLayout.Layer.TextSource();

                            var t = layer.textSource;

                            t.text = EditorGUILayout.TextField("String", t.text);
                            t.font = (TMP_FontAsset)EditorGUILayout.ObjectField("TMP Font", t.font, typeof(TMP_FontAsset), false);
                            t.fontStyle = (FontStyles)EditorGUILayout.EnumFlagsField("Font Style", t.fontStyle);

                            t.autoSize = EditorGUILayout.Toggle("Auto Size", t.autoSize);
                            if (t.autoSize)
                            {
                                t.minSize = EditorGUILayout.IntField("Min Size", t.minSize);
                                t.maxSize = EditorGUILayout.IntField("Max Size", t.maxSize);
                            }
                            else
                            {
                                t.fontSize = EditorGUILayout.IntField("Font Size", t.fontSize);
                            }

                            layer.useTintGradient = EditorGUILayout.Toggle(new GUIContent("Gradient Tint", "Apply a gradient over the baked text. When enabled, the Color field is ignored during bake."), layer.useTintGradient);
                            if (layer.useTintGradient)
                            {
                                layer.tintGradientDirection = (OTTUIAtlasLayout.Layer.GradientDirection)EditorGUILayout.EnumPopup("Direction", layer.tintGradientDirection);
                                layer.tintGradient ??= new Gradient();
                                DrawTintGradientField(layout, layer);
                            }
                            using (new EditorGUI.DisabledScope(layer.useTintGradient))
                                t.color = EditorGUILayout.ColorField(new GUIContent("Color", layer.useTintGradient ? "Ignored when Gradient Tint is enabled." : "Text color."), t.color);
                            t.alignment = (TextAlignmentOptions)EditorGUILayout.EnumPopup("Alignment", t.alignment);
                            t.wordWrap = EditorGUILayout.Toggle("Word Wrap", t.wordWrap);
                            t.padding = EditorGUILayout.Vector2Field("Padding", t.padding);
                            layer.preserveAlpha = EditorGUILayout.Toggle(new GUIContent("Preserve Alpha", "Only paint over already-opaque pixels; the destination alpha is not modified."), layer.preserveAlpha);
                        }
                        if (layer.sourceType == OTTUIAtlasLayout.Layer.LayerSourceType.Texture ||
                            layer.sourceType == OTTUIAtlasLayout.Layer.LayerSourceType.Sprite)
                        {
                            layer.clipToRect = EditorGUILayout.Toggle(new GUIContent("Clip To Rect", "When enabled, pixels outside Clip Rect are discarded during bake and preview."), layer.clipToRect);
                            if (layer.clipToRect)
                                layer.clipRectPx = DrawRectInt("Clip Rect (px)", layer.clipRectPx);
                        }

                        layer.rectPx = DrawRectInt("Rect in Screen (px)", layer.rectPx);

                        layer.rotationDeg = EditorGUILayout.Slider("Rotation (deg)", layer.rotationDeg, -180f, 180f);
                        if (layer.sourceType != OTTUIAtlasLayout.Layer.LayerSourceType.ColorFill)
                        {
                            using (new EditorGUILayout.HorizontalScope())
                            {
                                EditorGUILayout.LabelField("Repeat", GUILayout.Width(80));
                                EditorGUILayout.LabelField("X", GUILayout.Width(14));
                                layer.repeatX = Mathf.Max(1, EditorGUILayout.IntField(layer.repeatX, GUILayout.Width(48)));
                                EditorGUILayout.LabelField("Y", GUILayout.Width(14));
                                layer.repeatY = Mathf.Max(1, EditorGUILayout.IntField(layer.repeatY, GUILayout.Width(48)));
                            }

                            using (new EditorGUI.DisabledScope(layer.repeatX <= 1 && layer.repeatY <= 1))
                            using (new EditorGUILayout.HorizontalScope())
                            {
                                EditorGUILayout.LabelField("Spacing (px)", GUILayout.Width(80));
                                EditorGUILayout.LabelField("X", GUILayout.Width(14));
                                layer.repeatSpacingX = Mathf.Max(0, EditorGUILayout.IntField(layer.repeatSpacingX, GUILayout.Width(48)));
                                EditorGUILayout.LabelField("Y", GUILayout.Width(14));
                                layer.repeatSpacingY = Mathf.Max(0, EditorGUILayout.IntField(layer.repeatSpacingY, GUILayout.Width(48)));
                            }
                        }

                        if (isSel)
                            EditorGUILayout.HelpBox("Selected layer (drag target + outline).", MessageType.None);
                    }
                    GUI.backgroundColor = savedBg;

                    if (isSel && Event.current.type == EventType.Repaint)
                    {
                        const int b = 2;
                        var selColor = EditorGUIUtility.isProSkin
                            ? new Color(0.25f, 0.55f, 1f)
                            : new Color(0.1f, 0.4f, 0.9f);
                        EditorGUI.DrawRect(new Rect(layerRowRect.x,        layerRowRect.y,        layerRowRect.width, b),              selColor);
                        EditorGUI.DrawRect(new Rect(layerRowRect.x,        layerRowRect.yMax - b, layerRowRect.width, b),              selColor);
                        EditorGUI.DrawRect(new Rect(layerRowRect.x,        layerRowRect.y,        b, layerRowRect.height),             selColor);
                        EditorGUI.DrawRect(new Rect(layerRowRect.xMax - b, layerRowRect.y,        b, layerRowRect.height),             selColor);
                    }
                }
            }
            else
            {
                EditorGUILayout.HelpBox("Add layers to define bake order. Lower 'Order' bakes first.", MessageType.Info);
            }

            EditorGUILayout.EndScrollView();

            EditorGUILayout.Space(10);
            EditorGUILayout.HelpBox("Interactables are edited in the right pane (next to the preview).", MessageType.None);
        }

        private void DrawInteractablesRightPane()
        {
            using (new GUILayout.VerticalScope("box", GUILayout.ExpandHeight(true)))
            {
                EditorGUILayout.LabelField("Interactables", EditorStyles.boldLabel);

                if (layout == null || layout.screens == null || layout.screens.Count == 0)
                {
                    EditorGUILayout.HelpBox("Add a screen to edit interactables.", MessageType.Info);
                    return;
                }

                selectedScreenIndex = Mathf.Clamp(selectedScreenIndex, 0, layout.screens.Count - 1);
                var screen = layout.screens[selectedScreenIndex];
                if (screen == null)
                {
                    EditorGUILayout.HelpBox("No active screen.", MessageType.Info);
                    return;
                }

                if (screen.interactables == null)
                    screen.interactables = new System.Collections.Generic.List<OTTUIAtlasLayout.Interactable>();

                layout.snapToGrid = EditorGUILayout.ToggleLeft("Snap To Grid", layout.snapToGrid);
                using (new EditorGUI.DisabledScope(!layout.snapToGrid))
                    layout.gridSize = EditorGUILayout.IntSlider("Grid Size", layout.gridSize, 1, 64);

                EditorGUILayout.Space(4);

                EditorGUILayout.HelpBox(
                    "Controls:\n" +
                    "* Mouse Wheel: Scroll\n" +
                    "* Ctrl + Mouse Wheel: Zoom\n" +
                    "* Middle Mouse Drag or Alt + Left Drag: Pan\n" +
                    "* Left Drag on selected item: Move (if not locked)\n" +
                    "Selection is done via the lists only (canvas never changes selection).",
                    MessageType.Info
                );

                EditorGUILayout.Space(4);

                if (showAtlasMiniMap)
                {
                    var haveActive = TryGetActiveScreenFrame(out var mmScreen, out var mmFrame);
                    DrawAtlasMiniMapInline(haveActive ? mmScreen : null, haveActive ? mmFrame : null);
                    EditorGUILayout.Space(4);
                }

                DrawTemplateValidation();

                using (new EditorGUILayout.HorizontalScope())
                {
                    if (GUILayout.Button("Add", GUILayout.Width(60)))
                    {
                        var it = new OTTUIAtlasLayout.Interactable
                        {
                            name = $"Interactable{screen.interactables.Count + 1}",
                            type = OTTUIAtlasLayout.Interactable.InteractableType.Button,
                            value = "",
                            enabled = true,
                            locked = false,
                            rectPx = new RectInt(0, 0, 64, 64)
                        };

                        // Ensure options exist for this type
                        it.EnsureOptionsType();

                        Undo.RecordObject(layout, "Add Interactable");
                        screen.interactables.Add(it);

                        selectedInteractableIndex = screen.interactables.Count - 1;
                        activeKind = ActiveKind.Interactable;
                        EditorUtility.SetDirty(layout);
                        GUI.FocusControl(null);
                        Repaint();
                    }

                    if (GUILayout.Button("Clone", GUILayout.Width(60)) && screen.interactables.Count > 0)
                    {
                        var srcIdx = Mathf.Clamp(selectedInteractableIndex, 0, screen.interactables.Count - 1);
                        var src = screen.interactables[srcIdx];
                        var clone = new OTTUIAtlasLayout.Interactable
                        {
                            name = src.name + " (Clone)",
                            type = src.type,
                            screenName = src.screenName,
                            value = src.value,
                            rectPx = src.rectPx,
                            enabled = src.enabled,
                            locked = src.locked,
                            scribanTemplate = src.scribanTemplate
                        };
                        clone.options = CloneInteractableOptions(src.options);
                        clone.EnsureOptionsType();

                        Undo.RecordObject(layout, "Clone Interactable");
                        screen.interactables.Insert(srcIdx + 1, clone);

                        selectedInteractableIndex = srcIdx + 1;
                        activeKind = ActiveKind.Interactable;
                        EditorUtility.SetDirty(layout);
                        GUI.FocusControl(null);
                        Repaint();
                    }

                    GUILayout.FlexibleSpace();
                    EditorGUILayout.LabelField($"{screen.interactables.Count} total", EditorStyles.miniLabel, GUILayout.Width(70));
                }

                EditorGUILayout.Space(4);

                // Scrollable list
                using (var scroll = new EditorGUILayout.ScrollViewScope(interactablesScroll, GUILayout.ExpandHeight(true)))
                {
                    interactablesScroll = scroll.scrollPosition;

                    if (screen.interactables.Count > 0)
                    {
                        selectedInteractableIndex = Mathf.Clamp(selectedInteractableIndex, 0, screen.interactables.Count - 1);

                        for (int idx = 0; idx < screen.interactables.Count; idx++)
                        {
                            var it = screen.interactables[idx];
                            if (it == null) continue;

                            // Keep options aligned (safe even if editor changed type elsewhere)
                            it.EnsureOptionsType();

                            bool isSel = idx == selectedInteractableIndex && activeKind == ActiveKind.Interactable;
                            var savedBg = GUI.backgroundColor;
                            if (idx % 2 != 0)
                                GUI.backgroundColor = EditorGUIUtility.isProSkin
                                    ? new Color(0.24f, 0.24f, 0.24f)
                                    : new Color(0.82f, 0.82f, 0.82f);
                            Rect interactableRowRect = default;
                            using (var interactableScope = new EditorGUILayout.VerticalScope("box"))
                            {
                                interactableRowRect = interactableScope.rect;
                                GUI.backgroundColor = savedBg;
                                using (new EditorGUILayout.HorizontalScope())
                                {
                                    if (GUILayout.Button("Select Interactable", EditorStyles.miniButton, GUILayout.Width(120)))
                                    {
                                        selectedInteractableIndex = idx;
                                        activeKind = ActiveKind.Interactable;
                                        GUI.FocusControl(null);
                                        Repaint();
                                    }

                                    GUILayout.FlexibleSpace();
                                    it.enabled = GUILayout.Toggle(it.enabled, "Enabled", EditorStyles.miniButtonLeft, GUILayout.Width(55));
                                    it.locked = GUILayout.Toggle(it.locked, "Lock", EditorStyles.miniButtonMid, GUILayout.Width(50));

                                    if (GUILayout.Button("Remove", EditorStyles.miniButtonRight, GUILayout.Width(60)))
                                    {
                                        string extra = $"Type: {it.type}";
                                        if (ConfirmRemove("Interactable", it?.name, extra))
                                        {
                                            Undo.RecordObject(layout, "Remove Interactable");
                                            screen.interactables.RemoveAt(idx);
                                            selectedInteractableIndex = Mathf.Clamp(selectedInteractableIndex, -1, screen.interactables.Count - 1);
                                            EditorUtility.SetDirty(layout);
                                            GUI.FocusControl(null);
                                            break;
                                        }
                                    }
                                }

                                it.name = EditorGUILayout.TextField("Name", it.name);
                                if (!IsValidCSharpIdentifier(it.name))
                                    EditorGUILayout.HelpBox($"'{it.name}' is not a valid C# identifier. Use only letters, digits, and underscores, starting with a letter or underscore.", MessageType.Error);

                                // Type (keep options in sync when changed)
                                using (var cc = new EditorGUI.ChangeCheckScope())
                                {
                                    it.type = (OTTUIAtlasLayout.Interactable.InteractableType)EditorGUILayout.EnumPopup("Type", it.type);
                                    if (cc.changed)
                                    {
                                        it.EnsureOptionsType();
                                        EditorUtility.SetDirty(layout);
                                    }
                                }

                                // Only buttons use "value" in the base struct
                                if (it.type == OTTUIAtlasLayout.Interactable.InteractableType.Button)
                                {
                                    it.value = EditorGUILayout.TextField("Value", it.value);
                                }

                                it.screenName = screen.name;

                                var typeDefault = GetTypeDefaultTemplate(it.type);
                                string tmplTooltip = it.scribanTemplate != null
                                    ? "Per-interactable override -- takes precedence over the type-level default."
                                    : typeDefault != null
                                        ? $"No override set -- will use type-level default '{typeDefault.name}' (Builder & Settings)."
                                        : "No template assigned and no type-level default. This interactable will generate no code.";

                                it.scribanTemplate = (ScribanTemplate)EditorGUILayout.ObjectField(
                                    new GUIContent("Scriban Template", tmplTooltip),
                                    it.scribanTemplate,
                                    typeof(ScribanTemplate),
                                    false
                                );

                                if (it.scribanTemplate == null)
                                {
                                    if (typeDefault != null)
                                        EditorGUILayout.LabelField($"  -> default: {typeDefault.name}", EditorStyles.miniLabel);
                                    else
                                        EditorGUILayout.HelpBox("No template will be used for this interactable. Assign one above or set a type default in Builder & Settings.", MessageType.Warning);
                                }

                                it.rectPx = DrawRectInt("Rect (px)", it.rectPx);

                                // ---- NEW: Type-specific settings UI ----
                                DrawInteractableOptionsUI(it);

                                if (isSel)
                                    EditorGUILayout.HelpBox("Selected interactable (drag target + outline).", MessageType.None);
                            }
                            GUI.backgroundColor = savedBg;

                            if (isSel && Event.current.type == EventType.Repaint)
                            {
                                const int b = 2;
                                var selColor = EditorGUIUtility.isProSkin
                                    ? new Color(0.25f, 0.55f, 1f)
                                    : new Color(0.1f, 0.4f, 0.9f);
                                EditorGUI.DrawRect(new Rect(interactableRowRect.x,        interactableRowRect.y,        interactableRowRect.width, b),                   selColor);
                                EditorGUI.DrawRect(new Rect(interactableRowRect.x,        interactableRowRect.yMax - b, interactableRowRect.width, b),                   selColor);
                                EditorGUI.DrawRect(new Rect(interactableRowRect.x,        interactableRowRect.y,        b, interactableRowRect.height),                  selColor);
                                EditorGUI.DrawRect(new Rect(interactableRowRect.xMax - b, interactableRowRect.y,        b, interactableRowRect.height),                  selColor);
                            }
                        }
                    }
                    else
                    {
                        EditorGUILayout.HelpBox("Add interactables to define clickable/button areas.", MessageType.Info);
                    }
                }
            }
        }

        private void DrawInteractableOptionsUI(OTTUIAtlasLayout.Interactable it)
        {
            if (it == null) return;

            // Keep minimal and only show what applies to the type.
            if (it.type == OTTUIAtlasLayout.Interactable.InteractableType.InputField)
            {
                var opt = it.options as OTTUIAtlasLayout.TMPInputFieldOptions;
                if (opt == null)
                {
                    EditorGUILayout.HelpBox("InputField options missing or wrong type. Recreate by toggling Type.", MessageType.Warning);
                    return;
                }

                EditorGUILayout.Space(6);
                EditorGUILayout.LabelField("InputField Settings (TMP)", EditorStyles.boldLabel);

                opt.triggers = (OTTUIAtlasLayout.InputFieldTriggerFlags)EditorGUILayout.EnumFlagsField(
                    new GUIContent("Triggers", "Which TMP_InputField events fire SendCustomEvent on the Udon script. Multiple may be selected."),
                    opt.triggers);

                opt.interactable = EditorGUILayout.Toggle("Interactable", opt.interactable);
                opt.readOnly = EditorGUILayout.Toggle("Read Only", opt.readOnly);
                opt.characterLimit = EditorGUILayout.IntField("Character Limit (0 = unlimited)", opt.characterLimit);
                opt.lineLimit = EditorGUILayout.IntField("Line Limit (0 = unlimited)", opt.lineLimit);
                opt.contentType = (TMP_InputField.ContentType)EditorGUILayout.EnumPopup("Content Type", opt.contentType);
                opt.lineType = (TMP_InputField.LineType)EditorGUILayout.EnumPopup("Line Type", opt.lineType);
                if (opt.contentType != TMP_InputField.ContentType.Custom)
                    EditorGUILayout.HelpBox("Content Type is not Custom -- TMP will override Line Type at runtime. Set Content Type to Custom to control Line Type independently.", MessageType.Info);
                opt.initialText = EditorGUILayout.TextField("Initial Text", opt.initialText);
                opt.placeholderText = EditorGUILayout.TextField("Placeholder Text", opt.placeholderText);
                opt.selectionColor = EditorGUILayout.ColorField("Selection Color", opt.selectionColor);

                EditorGUILayout.Space(6);
                DrawTMPTextStyle("Text Style", opt.textStyle);
                EditorGUILayout.Space(4);
                DrawTMPTextStyle("Placeholder Style", opt.placeholderStyle);
            }
            else if (it.type == OTTUIAtlasLayout.Interactable.InteractableType.OutputField)
            {
                var opt = it.options as OTTUIAtlasLayout.TMPOutputFieldOptions;
                if (opt == null)
                {
                    EditorGUILayout.HelpBox("OutputField options missing or wrong type. Recreate by toggling Type.", MessageType.Warning);
                    return;
                }

                EditorGUILayout.Space(6);
                EditorGUILayout.LabelField("OutputField Settings (TMP)", EditorStyles.boldLabel);

                opt.triggers = (OTTUIAtlasLayout.OutputFieldTriggerFlags)EditorGUILayout.EnumFlagsField(
                    new GUIContent("Triggers", "Which TMP_InputField events fire SendCustomEvent on the Udon script. None = no event binding."),
                    opt.triggers);

                opt.interactable = EditorGUILayout.Toggle("Interactable", opt.interactable);
                opt.readOnly = EditorGUILayout.Toggle("Read Only", opt.readOnly);
                opt.characterLimit = EditorGUILayout.IntField("Character Limit (0 = unlimited)", opt.characterLimit);
                opt.lineLimit = EditorGUILayout.IntField("Line Limit (0 = unlimited)", opt.lineLimit);
                opt.contentType = (TMP_InputField.ContentType)EditorGUILayout.EnumPopup("Content Type", opt.contentType);
                opt.lineType = (TMP_InputField.LineType)EditorGUILayout.EnumPopup("Line Type", opt.lineType);
                if (opt.contentType != TMP_InputField.ContentType.Custom)
                    EditorGUILayout.HelpBox("Content Type is not Custom -- TMP will override Line Type at runtime. Set Content Type to Custom to control Line Type independently.", MessageType.Info);
                opt.initialText = EditorGUILayout.TextField("Initial Text", opt.initialText);
                opt.selectionColor = EditorGUILayout.ColorField("Selection Color", opt.selectionColor);
                opt.blockRaycasts = EditorGUILayout.Toggle(
                    new GUIContent("Block Raycasts", "Off: clicks pass through to what lies under the field (TMP's runtime caret would swallow them otherwise). On: the field catches clicks itself."),
                    opt.blockRaycasts);

                EditorGUILayout.Space(6);
                DrawTMPTextStyle("Text Style", opt.textStyle);
            }
            else if (it.type == OTTUIAtlasLayout.Interactable.InteractableType.ScrollVertical ||
                     it.type == OTTUIAtlasLayout.Interactable.InteractableType.ScrollHorizontal)
            {
                var opt = it.options as OTTUIAtlasLayout.ScrollOptions;
                if (opt == null)
                {
                    EditorGUILayout.HelpBox("Scroll options missing or wrong type. Recreate by toggling Type.", MessageType.Warning);
                    return;
                }

                EditorGUILayout.Space(6);
                EditorGUILayout.LabelField("Scroll Settings (live uGUI Scrollbar)", EditorStyles.boldLabel);
                EditorGUILayout.HelpBox("The handle is a live Image on the canvas; bake the track into the atlas. Every value change calls _u_<method> on the controller, which reads its <Screen>_<Name>_<Value>_Scrollbar field. The value is 0 at the left or bottom and 1 at the other end.", MessageType.None);

                // vertical is derived from type; keep it in sync but don't force extra changes elsewhere.
                bool vertical = it.type == OTTUIAtlasLayout.Interactable.InteractableType.ScrollVertical;
                opt.vertical = vertical;

                opt.defaultValue01 = EditorGUILayout.Slider("Default Value (0-1)", opt.defaultValue01, 0f, 1f);
                opt.steps = Mathf.Max(0, EditorGUILayout.IntField("Steps (0 = smooth)", opt.steps));

                EditorGUILayout.Space(4);
                opt.backgroundColor = EditorGUILayout.ColorField("Background Color", opt.backgroundColor);
                opt.handleColor = EditorGUILayout.ColorField("Handle Color", opt.handleColor);
                opt.handleSize01 = EditorGUILayout.Slider("Handle Size (share)", opt.handleSize01, 0.02f, 1f);
            }
            else if (it.type == OTTUIAtlasLayout.Interactable.InteractableType.Slider)
            {
                var opt = it.options as OTTUIAtlasLayout.SliderOptions;
                if (opt == null)
                {
                    EditorGUILayout.HelpBox("Slider options missing or wrong type. Recreate by toggling Type.", MessageType.Warning);
                    return;
                }

                EditorGUILayout.Space(6);
                EditorGUILayout.LabelField("Slider Settings (live uGUI Slider)", EditorStyles.boldLabel);
                EditorGUILayout.HelpBox("Fill and handle are live Images on the canvas; bake the track into the atlas. Every value change calls _u_<method> on the controller, which reads its <Screen>_<Name>_<Value>_Slider field.", MessageType.None);

                opt.minValue = EditorGUILayout.FloatField("Min Value", opt.minValue);
                opt.maxValue = EditorGUILayout.FloatField("Max Value", opt.maxValue);
                opt.wholeNumbers = EditorGUILayout.Toggle("Whole Numbers", opt.wholeNumbers);
                opt.defaultValue = EditorGUILayout.FloatField("Default Value", opt.defaultValue);
                opt.direction = (OTTUIAtlasLayout.SliderDirection)EditorGUILayout.EnumPopup("Direction", opt.direction);

                EditorGUILayout.Space(4);
                opt.backgroundColor = EditorGUILayout.ColorField("Background Color", opt.backgroundColor);
                opt.fillColor = EditorGUILayout.ColorField("Fill Color", opt.fillColor);
                opt.fillThicknessPx = EditorGUILayout.IntField("Fill Thickness px (0 = full)", opt.fillThicknessPx);
                opt.showHandle = EditorGUILayout.Toggle("Show Handle", opt.showHandle);
                using (new EditorGUI.DisabledScope(!opt.showHandle))
                {
                    opt.handleColor = EditorGUILayout.ColorField("Handle Color", opt.handleColor);
                    opt.handleLengthPx = EditorGUILayout.IntField("Handle Length px", opt.handleLengthPx);
                    opt.handleThicknessPx = EditorGUILayout.IntField("Handle Thickness px (0 = full)", opt.handleThicknessPx);
                }
            }
            else if (it.type == OTTUIAtlasLayout.Interactable.InteractableType.UrlInputField)
            {
                var opt = it.options as OTTUIAtlasLayout.UrlInputFieldOptions;
                if (opt == null)
                {
                    EditorGUILayout.HelpBox("UrlInputField options missing or wrong type. Recreate by toggling Type.", MessageType.Warning);
                    return;
                }

                EditorGUILayout.Space(6);
                EditorGUILayout.LabelField("URL Input Field Settings (VRCUrlInputField)", EditorStyles.boldLabel);
                EditorGUILayout.HelpBox("A live VRCUrlInputField with legacy uGUI text; bake the field's box into the atlas. The triggers call _u_<method> on the controller, which reads the link with GetUrl() from its <Screen>_<Name>_<Value>_Field field.", MessageType.None);

                opt.triggers = (OTTUIAtlasLayout.UrlInputFieldTriggerFlags)EditorGUILayout.EnumFlagsField(
                    new GUIContent("Triggers", "Which VRCUrlInputField events fire SendCustomEvent on the Udon script. OnEndEdit = Enter, or the field losing focus."),
                    opt.triggers);
                opt.characterLimit = EditorGUILayout.IntField("Character Limit (0 = unlimited)", opt.characterLimit);
                opt.placeholderText = EditorGUILayout.TextField("Placeholder Text", opt.placeholderText);

                EditorGUILayout.Space(4);
                opt.font = (Font)EditorGUILayout.ObjectField(
                    new GUIContent("Font", "Empty = VRChat's Inconsolata."), opt.font, typeof(Font), false);
                opt.fontSizePx = EditorGUILayout.IntField("Font Size px", opt.fontSizePx);
                opt.textColor = EditorGUILayout.ColorField("Text Color", opt.textColor);
                opt.placeholderColor = EditorGUILayout.ColorField("Placeholder Color", opt.placeholderColor);
                opt.placeholderFontStyle = (FontStyle)EditorGUILayout.EnumPopup("Placeholder Font Style", opt.placeholderFontStyle);
                opt.alignment = (TextAnchor)EditorGUILayout.EnumPopup("Alignment", opt.alignment);
                opt.paddingPx = EditorGUILayout.Vector2IntField("Padding px (x, y)", opt.paddingPx);

                EditorGUILayout.Space(4);
                opt.backgroundColor = EditorGUILayout.ColorField("Background Color", opt.backgroundColor);
                opt.caretColor = EditorGUILayout.ColorField("Caret Color", opt.caretColor);
                opt.selectionColor = EditorGUILayout.ColorField("Selection Color", opt.selectionColor);
            }
        }

        private void DrawTMPTextStyle(string label, OTTUIAtlasLayout.TMPTextStyle style)
        {
            if (style == null) return;

            using (new EditorGUILayout.VerticalScope("box"))
            {
                EditorGUILayout.LabelField(label, EditorStyles.boldLabel);

                // Main Settings
                style.fontAsset = (TMP_FontAsset)EditorGUILayout.ObjectField("Font Asset", style.fontAsset, typeof(TMP_FontAsset), false);
                style.materialPreset = (Material)EditorGUILayout.ObjectField("Material Preset", style.materialPreset, typeof(Material), false);
                style.fontStyle = (FontStyles)EditorGUILayout.EnumFlagsField("Font Style", style.fontStyle);
                style.autoSize = EditorGUILayout.Toggle("Auto Size", style.autoSize);
                if (style.autoSize)
                {
                    style.fontSizeMin = EditorGUILayout.FloatField("Min Size", style.fontSizeMin);
                    style.fontSizeMax = EditorGUILayout.FloatField("Max Size", style.fontSizeMax);
                }
                else
                {
                    style.fontSize = EditorGUILayout.FloatField("Font Size", style.fontSize);
                }
                style.vertexColor = EditorGUILayout.ColorField("Vertex Color", style.vertexColor);

                EditorGUILayout.Space(4);

                // Alignment / layout
                style.alignment = (TextAlignmentOptions)EditorGUILayout.EnumPopup("Alignment", style.alignment);
                style.wordWrapping = EditorGUILayout.Toggle("Wrapping", style.wordWrapping);
                style.overflow = (TextOverflowModes)EditorGUILayout.EnumPopup("Overflow", style.overflow);

                EditorGUILayout.Space(4);

                // Mapping
                style.horizontalMapping = (TextureMappingOptions)EditorGUILayout.EnumPopup("Horizontal Mapping", style.horizontalMapping);
                style.verticalMapping = (TextureMappingOptions)EditorGUILayout.EnumPopup("Vertical Mapping", style.verticalMapping);

                EditorGUILayout.Space(4);

                // Extra settings
                style.margins = DrawMargins("Margins (L T R B)", style.margins);
                style.richText = EditorGUILayout.Toggle("Rich Text", style.richText);
                style.raycastTarget = EditorGUILayout.Toggle("Raycast Target", style.raycastTarget);
                style.maskable = EditorGUILayout.Toggle("Maskable", style.maskable);
                style.parseEscapeCharacters = EditorGUILayout.Toggle("Parse Escape Characters", style.parseEscapeCharacters);
                style.visibleDescender = EditorGUILayout.Toggle("Visible Descender", style.visibleDescender);

                EditorGUILayout.Space(4);

                style.spriteAsset = (TMP_SpriteAsset)EditorGUILayout.ObjectField("Sprite Asset", style.spriteAsset, typeof(TMP_SpriteAsset), false);
                style.styleSheet = (TMP_StyleSheet)EditorGUILayout.ObjectField("Style Sheet Asset", style.styleSheet, typeof(TMP_StyleSheet), false);

                style.kerning = EditorGUILayout.Toggle("Kerning", style.kerning);
                style.extraPadding = EditorGUILayout.Toggle("Extra Padding", style.extraPadding);
            }
        }


        private ScribanTemplate GetTypeDefaultTemplate(OTTUIAtlasLayout.Interactable.InteractableType type)
        {
            switch (type)
            {
                case OTTUIAtlasLayout.Interactable.InteractableType.Button:          return layout?.buttonScribanTemplate;
                case OTTUIAtlasLayout.Interactable.InteractableType.InputField:      return layout?.inputFieldScribanTemplate;
                case OTTUIAtlasLayout.Interactable.InteractableType.OutputField:     return layout?.outputFieldScribanTemplate;
                case OTTUIAtlasLayout.Interactable.InteractableType.ScrollVertical:  return layout?.scrollVerticalScribanTemplate;
                case OTTUIAtlasLayout.Interactable.InteractableType.ScrollHorizontal:return layout?.scrollHorizontalScribanTemplate;
                case OTTUIAtlasLayout.Interactable.InteractableType.Slider:          return layout?.sliderScribanTemplate;
                case OTTUIAtlasLayout.Interactable.InteractableType.UrlInputField:   return layout?.urlInputFieldScribanTemplate;
                default: return null;
            }
        }

        private static bool IsValidCSharpIdentifier(string name)
        {
            if (string.IsNullOrEmpty(name)) return false;
            if (!char.IsLetter(name[0]) && name[0] != '_') return false;
            foreach (char c in name)
                if (!char.IsLetterOrDigit(c) && c != '_') return false;
            return true;
        }

        private void DrawTemplateValidation()
        {
            if (layout?.screens == null) return;

            // Gather every template file referenced in the layout (main + type defaults + per-interactable).
            var templateTexts = new Dictionary<string, string>(); // assetPath -> text
            var templateLabels = new Dictionary<string, string>(); // assetPath -> display name

            void AddTemplate(ScribanTemplate tmpl)
            {
                if (tmpl == null) return;
                var path = AssetDatabase.GetAssetPath(tmpl);
                if (string.IsNullOrEmpty(path) || templateTexts.ContainsKey(path)) return;
                try
                {
                    templateTexts[path] = System.IO.File.ReadAllText(path);
                    templateLabels[path] = tmpl.name;
                }
                catch { }
            }

            AddTemplate(layout.mainScribanTemplate);
            AddTemplate(layout.buttonScribanTemplate);
            AddTemplate(layout.inputFieldScribanTemplate);
            AddTemplate(layout.outputFieldScribanTemplate);
            AddTemplate(layout.scrollVerticalScribanTemplate);
            AddTemplate(layout.scrollHorizontalScribanTemplate);
            AddTemplate(layout.sliderScribanTemplate);
            AddTemplate(layout.urlInputFieldScribanTemplate);
            foreach (var s in layout.screens)
            {
                // Match bake output: disabled screens/interactables contribute no templates.
                if (s == null || !s.enabled || s.interactables == null) continue;
                foreach (var it in s.interactables)
                    if (it != null && it.enabled && it.scribanTemplate != null) AddTemplate(it.scribanTemplate);
            }

            if (templateTexts.Count == 0) return;

            // Scan for fixed (non-interpolated) _u_ method definitions and calls.
            var methodDefinedBy = new Dictionary<string, List<string>>(); // methodName -> template names
            var allCalls = new List<(string callerLabel, string methodName)>();

            foreach (var kvp in templateTexts)
            {
                var displayName = templateLabels[kvp.Key];
                foreach (var rawLine in kvp.Value.Split('\n'))
                {
                    var line = rawLine.Trim();
                    if (line.StartsWith("//") || !line.Contains("_u_") || line.Contains("{{")) continue;

                    bool isDefinition = (line.StartsWith("private ") || line.StartsWith("public ") || line.StartsWith("protected "))
                                        && line.Contains("(");
                    if (isDefinition)
                    {
                        int start = line.IndexOf("_u_");
                        if (start >= 0)
                        {
                            int end = line.IndexOf('(', start);
                            if (end > start)
                            {
                                var methodName = line.Substring(start, end - start).Trim();
                                if (!methodName.Contains(' '))
                                {
                                    if (!methodDefinedBy.ContainsKey(methodName))
                                        methodDefinedBy[methodName] = new List<string>();
                                    methodDefinedBy[methodName].Add(displayName);
                                }
                            }
                        }
                    }
                    else
                    {
                        // Find all _u_X( call patterns on this line.
                        int searchFrom = 0;
                        while (true)
                        {
                            int idx = line.IndexOf("_u_", searchFrom);
                            if (idx < 0) break;
                            int end = idx + 3;
                            while (end < line.Length && (char.IsLetterOrDigit(line[end]) || line[end] == '_')) end++;
                            if (end < line.Length && line[end] == '(')
                                allCalls.Add((displayName, line.Substring(idx, end - idx)));
                            searchFrom = idx + 3;
                        }
                    }
                }
            }

            var allDefined = new HashSet<string>(methodDefinedBy.Keys);
            var duplicates  = methodDefinedBy.Where(kv => kv.Value.Count > 1).ToList();

            // MQTT callbacks are injected at runtime by UdonMQTT -- never defined in templates.
            var mqttCallbacks = new HashSet<string>
            {
                "_u_MQTTSubscribedTopic",
                "_u_MQTTUnsubscribedTopic",
                "_u_MQTTResubscribedTopic",
                "_u_HelperReconnected",
                "_u_MQTTDataReceived",
                "_u_MQTTSubscribe",
                "_u_MQTTUnsubscribe",
                "_u_MQTTPublish",
                "_u_MD5Hash",
            };

            var unsatisfied = allCalls
                .Where(c => !allDefined.Contains(c.methodName) && !mqttCallbacks.Contains(c.methodName))
                .GroupBy(c => (c.callerLabel, c.methodName))
                .Select(g => g.First())
                .ToList();

            int issueCount = duplicates.Count + unsatisfied.Count;
            string header = issueCount > 0
                ? $"Template Validation  ({duplicates.Count} error{(duplicates.Count == 1 ? "" : "s")}, {unsatisfied.Count} warning{(unsatisfied.Count == 1 ? "" : "s")})"
                : "Template Validation  ok";

            EditorGUILayout.Space(6);
            _templateValidationFoldout = EditorGUILayout.Foldout(_templateValidationFoldout, header, true);
            if (!_templateValidationFoldout) return;

            EditorGUILayout.Space(2);
            if (issueCount == 0)
            {
                EditorGUILayout.HelpBox("No issues found.", MessageType.Info);
                return;
            }

            foreach (var dup in duplicates)
                EditorGUILayout.HelpBox(
                    $"Duplicate: '{dup.Key}' defined in multiple templates: {string.Join(", ", dup.Value)}. This will cause a compile error.",
                    MessageType.Error);

            foreach (var (caller, method) in unsatisfied)
                EditorGUILayout.HelpBox(
                    $"Missing: '{method}' called in '{caller}' but not defined by any assigned template.",
                    MessageType.Warning);
        }

private static TextAnchor TmpAlignToTextAnchor(TextAlignmentOptions a)
{
    switch (a)
    {
        case TextAlignmentOptions.TopLeft: return TextAnchor.UpperLeft;
        case TextAlignmentOptions.Top: return TextAnchor.UpperCenter;
        case TextAlignmentOptions.TopRight: return TextAnchor.UpperRight;

        case TextAlignmentOptions.Left: return TextAnchor.MiddleLeft;
        case TextAlignmentOptions.Center: return TextAnchor.MiddleCenter;
        case TextAlignmentOptions.Right: return TextAnchor.MiddleRight;

        case TextAlignmentOptions.BottomLeft: return TextAnchor.LowerLeft;
        case TextAlignmentOptions.Bottom: return TextAnchor.LowerCenter;
        case TextAlignmentOptions.BottomRight: return TextAnchor.LowerRight;

        case TextAlignmentOptions.BaselineLeft: return TextAnchor.MiddleLeft;
        case TextAlignmentOptions.Baseline: return TextAnchor.MiddleCenter;
        case TextAlignmentOptions.BaselineRight: return TextAnchor.MiddleRight;

        case TextAlignmentOptions.MidlineLeft: return TextAnchor.MiddleLeft;
        case TextAlignmentOptions.Midline: return TextAnchor.MiddleCenter;
        case TextAlignmentOptions.MidlineRight: return TextAnchor.MiddleRight;

        case TextAlignmentOptions.CaplineLeft: return TextAnchor.MiddleLeft;
        case TextAlignmentOptions.Capline: return TextAnchor.MiddleCenter;
        case TextAlignmentOptions.CaplineRight: return TextAnchor.MiddleRight;

        default: return TextAnchor.MiddleCenter;
    }
}

        private Vector4 DrawMargins(string label, Vector4 v)
        {
            EditorGUILayout.LabelField(label);
            using (new EditorGUILayout.HorizontalScope())
            {
                EditorGUILayout.LabelField("L", GUILayout.Width(14));
                v.x = EditorGUILayout.FloatField(v.x, GUILayout.Width(60));
                EditorGUILayout.LabelField("T", GUILayout.Width(14));
                v.y = EditorGUILayout.FloatField(v.y, GUILayout.Width(60));
                EditorGUILayout.LabelField("R", GUILayout.Width(14));
                v.z = EditorGUILayout.FloatField(v.z, GUILayout.Width(60));
                EditorGUILayout.LabelField("B", GUILayout.Width(14));
                v.w = EditorGUILayout.FloatField(v.w, GUILayout.Width(60));
            }
            return v;
        }

        private RectInt DrawRectInt(string label, RectInt r)
        {
            EditorGUILayout.LabelField(label);
            using (new EditorGUILayout.HorizontalScope())
            {
                EditorGUILayout.LabelField("X", GUILayout.Width(14));
                r.x = EditorGUILayout.IntField(r.x, GUILayout.Width(64));
                EditorGUILayout.LabelField("Y", GUILayout.Width(14));
                r.y = EditorGUILayout.IntField(r.y, GUILayout.Width(64));
                EditorGUILayout.LabelField("W", GUILayout.Width(14));
                r.width = Mathf.Max(1, EditorGUILayout.IntField(r.width, GUILayout.Width(64)));
                EditorGUILayout.LabelField("H", GUILayout.Width(14));
                r.height = Mathf.Max(1, EditorGUILayout.IntField(r.height, GUILayout.Width(64)));
            }
            return r;
        }

        private static OTTUIAtlasLayout.Screen CloneScreen(OTTUIAtlasLayout.Screen src)
        {
            InitializeFrames(src);

            var dst = new OTTUIAtlasLayout.Screen
            {
                name = src.name,
                enabled = src.enabled,
                frames = new System.Collections.Generic.List<OTTUIAtlasLayout.Frame>(),
                interactables = new System.Collections.Generic.List<OTTUIAtlasLayout.Interactable>(),
            };

            if (src.frames != null)
            {
                foreach (var f in src.frames)
                {
                    if (f == null) continue;
                    dst.frames.Add(CloneFrame(f));
                }
            }

            if (src.interactables != null)
            {
                foreach (var it in src.interactables)
                {
                    if (it == null) continue;

                    var cloned = new OTTUIAtlasLayout.Interactable
                    {
                        name = it.name,
                        type = it.type,
                        screenName = it.screenName,
                        value = it.value,
                        rectPx = it.rectPx,
                        enabled = it.enabled,
                        locked = it.locked,
                        scribanTemplate = it.scribanTemplate
                    };

                    // Clone type-specific options (SerializeReference-safe)
                    cloned.options = CloneInteractableOptions(it.options);
                    cloned.EnsureOptionsType();

                    dst.interactables.Add(cloned);
                }
            }

            return dst;
        }

        private static OTTUIAtlasLayout.InteractableOptions CloneInteractableOptions(OTTUIAtlasLayout.InteractableOptions src)
        {
            if (src == null) return null;
            try
            {
                var t = src.GetType();
                var dst = Activator.CreateInstance(t) as OTTUIAtlasLayout.InteractableOptions;
                if (dst == null) return null;

                var json = EditorJsonUtility.ToJson(src);
                EditorJsonUtility.FromJsonOverwrite(json, dst);
                return dst;
            }
            catch
            {
                return null;
            }
        }

        private static OTTUIAtlasLayout.Frame CloneFrame(OTTUIAtlasLayout.Frame src)
        {
            var dst = new OTTUIAtlasLayout.Frame
            {
                name = src.name,
                enabled = src.enabled,
                atlasRectPx = src.atlasRectPx,
                layers = new System.Collections.Generic.List<OTTUIAtlasLayout.Layer>()
            };

            if (src.layers != null)
            {
                foreach (var l in src.layers)
                {
                    if (l == null) continue;
                                        dst.layers.Add(new OTTUIAtlasLayout.Layer
                    {
                        name = l.name,
                        order = l.order,
                        enabled = l.enabled,
                        locked = l.locked,
                        sourceType        = l.sourceType,
                        texture           = l.texture,
                        sprite            = l.sprite,
                        solidColor        = l.solidColor,
                        colorFillMode     = l.colorFillMode,
                        gradientDirection = l.gradientDirection,
                        colorFillGradient = CopyGradient(l.colorFillGradient),
                        tint = l.tint,
                        useTintGradient       = l.useTintGradient,
                        tintGradient          = CopyGradient(l.tintGradient),
                        tintGradientDirection = l.tintGradientDirection,
                        textSource = (l.textSource == null) ? null : new OTTUIAtlasLayout.Layer.TextSource
                        {
                            text = l.textSource.text,
                            font = l.textSource.font,
                            fontStyle = l.textSource.fontStyle,
                            autoSize = l.textSource.autoSize,
                            fontSize = l.textSource.fontSize,
                            minSize = l.textSource.minSize,
                            maxSize = l.textSource.maxSize,
                            color = l.textSource.color,
                            alignment = l.textSource.alignment,
                            wordWrap = l.textSource.wordWrap,
                            padding = l.textSource.padding
                        },
                        rectPx = l.rectPx,
                        rotationDeg = l.rotationDeg,
                        repeatX = l.repeatX,
                        repeatY = l.repeatY,
                        repeatSpacingX = l.repeatSpacingX,
                        repeatSpacingY = l.repeatSpacingY,
                        clipToRect = l.clipToRect,
                        clipRectPx = l.clipRectPx,
                        preserveAlpha = l.preserveAlpha,
                    });
                }
            }

            return dst;
        }

        private static string MakeUniqueScreenName(OTTUIAtlasLayout layout, string baseName)
        {
            if (layout == null || layout.screens == null) return baseName;
            if (string.IsNullOrWhiteSpace(baseName)) baseName = "Screen";

            bool Exists(string n) => layout.screens.Any(s => s != null && string.Equals(s.name, n, StringComparison.OrdinalIgnoreCase));

            if (!Exists(baseName)) return baseName;

            for (int i = 2; i < 10000; i++)
            {
                var candidate = $"{baseName} {i}";
                if (!Exists(candidate)) return candidate;
            }

            return $"{baseName}{Guid.NewGuid().ToString("N").Substring(0, 6)}";
        }

        private static void InitializeFrames(OTTUIAtlasLayout.Screen screen)
        {
            if (screen == null) return;

            if (screen.frames == null)
                screen.frames = new System.Collections.Generic.List<OTTUIAtlasLayout.Frame>();

            if (screen.frames.Count > 0)
                return;
        }

        private static string MakeUniqueFrameName(OTTUIAtlasLayout.Screen screen, string baseName)
        {
            if (screen == null || screen.frames == null) return baseName;
            if (string.IsNullOrWhiteSpace(baseName)) baseName = "Frame";

            bool Exists(string n) => screen.frames.Any(f => f != null && string.Equals(f.name, n, StringComparison.OrdinalIgnoreCase));

            if (!Exists(baseName)) return baseName;

            for (int i = 2; i < 10000; i++)
            {
                var candidate = $"{baseName}{i}";
                if (!Exists(candidate)) return candidate;
            }

            return $"{baseName}{Guid.NewGuid().ToString("N").Substring(0, 6)}";
        }

        private static RectInt GetScreenAtlasBounds(OTTUIAtlasLayout.Screen screen)
        {
            InitializeFrames(screen);
            if (screen == null || screen.frames == null || screen.frames.Count == 0)
                return new RectInt(0, 0, 1, 1);

            int minX = int.MaxValue;
            int minY = int.MaxValue;
            int maxX = int.MinValue;
            int maxY = int.MinValue;

            foreach (var f in screen.frames)
            {
                if (f == null) continue;
                var r = f.atlasRectPx;
                minX = Mathf.Min(minX, r.xMin);
                minY = Mathf.Min(minY, r.yMin);
                maxX = Mathf.Max(maxX, r.xMax);
                maxY = Mathf.Max(maxY, r.yMax);
            }

            if (minX == int.MaxValue)
                return new RectInt(0, 0, 1, 1);

            return new RectInt(minX, minY, Mathf.Max(1, maxX - minX), Mathf.Max(1, maxY - minY));
        }

        private static void OffsetScreenFrames(OTTUIAtlasLayout.Screen screen, int dx, int dy)
        {
            InitializeFrames(screen);
            if (screen?.frames == null) return;
            for (int i = 0; i < screen.frames.Count; i++)
            {
                var f = screen.frames[i];
                if (f == null) continue;
                var r = f.atlasRectPx;
                r.x += dx;
                r.y += dy;
                f.atlasRectPx = r;
            }
        }

        /// <summary>
        /// Finds the first unoccupied rectangle of size (w x h) in the atlas by scanning candidate
        /// positions derived from the edges of every existing frame across all screens.
        /// <paramref name="extraOccupied"/> can supply rects already claimed in the same operation
        /// (e.g. while placing multiple frames of a cloned screen sequentially).
        /// Returns false if no such region exists (atlas full or frame too large).
        /// </summary>
        private static bool TryFindFreeAtlasRect(OTTUIAtlasLayout layout, int w, int h, out RectInt found,
                                                  List<RectInt> extraOccupied = null)
        {
            found = new RectInt(0, 0, w, h);
            if (layout == null || w <= 0 || h <= 0) return false;

            int aw = layout.atlasWidth;
            int ah = layout.atlasHeight;
            if (w > aw || h > ah) return false;

            var occupied = new List<RectInt>();
            if (layout.screens != null)
            {
                foreach (var s in layout.screens)
                {
                    if (s?.frames == null) continue;
                    foreach (var f in s.frames)
                    {
                        if (f != null && f.atlasRectPx.width > 0 && f.atlasRectPx.height > 0)
                            occupied.Add(f.atlasRectPx);
                    }
                }
            }
            if (extraOccupied != null)
                occupied.AddRange(extraOccupied);

            // Candidate x and y positions are 0 plus each right/bottom edge of an occupied rect.
            // This is sufficient to find the tightest non-overlapping placement.
            var xs = new HashSet<int> { 0 };
            var ys = new HashSet<int> { 0 };
            foreach (var r in occupied)
            {
                xs.Add(r.xMax);
                ys.Add(r.yMax);
            }

            foreach (int cy in ys.Where(y => y + h <= ah).OrderBy(y => y))
            {
                foreach (int cx in xs.Where(x => x + w <= aw).OrderBy(x => x))
                {
                    var candidate = new RectInt(cx, cy, w, h);
                    bool overlaps = occupied.Any(r =>
                        candidate.x < r.xMax && candidate.xMax > r.x &&
                        candidate.y < r.yMax && candidate.yMax > r.y);
                    if (!overlaps)
                    {
                        found = candidate;
                        return true;
                    }
                }
            }
            return false;
        }

        private void DrawScreenPreviewCanvas()
        {
            if (layout == null || layout.screens == null || layout.screens.Count == 0) return;

            selectedScreenIndex = Mathf.Clamp(selectedScreenIndex, 0, layout.screens.Count - 1);
            var screen = layout.screens[selectedScreenIndex];
            if (screen == null) return;

            InitializeFrames(screen);
            if (screen.frames == null || screen.frames.Count == 0) return;

            selectedFrameIndex = Mathf.Clamp(selectedFrameIndex, 0, screen.frames.Count - 1);
            var frame = screen.frames[selectedFrameIndex];
            if (frame == null) return;
            if (frame.layers == null)
                frame.layers = new System.Collections.Generic.List<OTTUIAtlasLayout.Layer>();

            int screenW = Mathf.Max(1, frame.atlasRectPx.width);
            int screenH = Mathf.Max(1, frame.atlasRectPx.height);

            if (!didInitView)
            {
                didInitView = true;
                zoom = 1f;
                canvasScroll = Vector2.zero;
                draggingItem = false;
                GUIUtility.hotControl = 0;
            }

            Rect viewRect = GUILayoutUtility.GetRect(10, 10, GUILayout.ExpandWidth(true), GUILayout.ExpandHeight(true));
            viewRect.height = Mathf.Max(300, viewRect.height);
            if (Event.current.type == EventType.Repaint) _lastViewRect = viewRect;

            float contentW = Mathf.Max(1f, screenW * zoom);
            float contentH = Mathf.Max(1f, screenH * zoom);
            Rect contentRect = new Rect(0, 0, contentW, contentH);

            GUI.Box(viewRect, GUIContent.none);
            canvasScroll = GUI.BeginScrollView(viewRect, canvasScroll, contentRect);

            int dragControlId = GUIUtility.GetControlID(FocusType.Passive);

            Event e = Event.current;
            Rect localView = new Rect(0, 0, viewRect.width, viewRect.height);
            bool mouseInView = localView.Contains(e.mousePosition);

            Vector2 mouseContent = e.mousePosition + canvasScroll;

            // Pan
            if (mouseInView)
            {
                bool panGesture = (e.button == 2) || (e.alt && e.button == 0);
                if (panGesture && e.type == EventType.MouseDrag)
                {
                    canvasScroll -= e.delta;
                    e.Use();
                    Repaint();
                }
            }

            // Zoom / Scroll
            if (mouseInView && e.type == EventType.ScrollWheel)
            {
                bool zoomGesture = e.control || e.command; // Ctrl/Cmd + wheel = zoom

                if (zoomGesture)
                {
                    float oldZoom = zoom;
                    float newZoom = Mathf.Clamp(oldZoom * (1f - e.delta.y * 0.03f), 0.1f, 8f);

                    if (!Mathf.Approximately(newZoom, oldZoom))
                    {
                        Vector2 pivot = mouseContent / oldZoom;
                        zoom = newZoom;
                        canvasScroll = pivot * zoom - e.mousePosition;
                        e.Use();
                        Repaint();
                    }
                }
                else
                {
                    canvasScroll += new Vector2(e.delta.x, e.delta.y) * 20f;
                    e.Use();
                    Repaint();
                }
            }

            // Background
            Rect screenRect = new Rect(0, 0, contentW, contentH);

            // Single group clips ALL canvas drawing (checker, grid, layers, Handles) to the
            // canvas boundary. screenRect starts at (0,0) so coordinates inside are unchanged.
            // GUI.BeginGroup nests correctly inside BeginScrollView; BeginClip does not.
            GUI.BeginGroup(screenRect);

            DrawChecker(screenRect);
            DrawGrid(screenRect, screenW, screenH);

            // Draw layers (from active frame)
            if (frame.layers != null)
            {
                var ordered = frame.layers.Where(l => l != null && l.enabled).OrderBy(l => l.order).ToList();

                foreach (var layer in ordered)
                {
                    if (layer == null) continue;

                    Rect r = ScreenPxToGUI(screenRect, screenW, screenH, layer.rectPx);

                    // Turned and repeated layers are painted by the baker, so the preview shows what the texture gets.
                    if (OTTUIAtlasBaker.IsTransformed(layer))
                    {
                        GUI.DrawTexture(screenRect, GetTransformedLayerPreview(layer, screenW, screenH), ScaleMode.StretchToFill, true);
                        continue;
                    }
                    if (r.width <= 0f || r.height <= 0f) continue;

                    var tex = GetLayerPreviewTexture(layer, out var uv);
                    // Full UV for plain textures; sprite UV comes from GetLayerPreviewTexture
                    Rect baseUV = uv ?? new Rect(0f, 0f, 1f, 1f);
                    // Crop boundary = layer rect intersected with canvas (and clip rect if enabled).
                    Rect cropBounds = RectIntersect(r, screenRect);
                    if (layer.clipToRect &&
                        (layer.sourceType == OTTUIAtlasLayout.Layer.LayerSourceType.Texture ||
                         layer.sourceType == OTTUIAtlasLayout.Layer.LayerSourceType.Sprite))
                    {
                        Rect clipGUI = ScreenPxToGUI(screenRect, screenW, screenH, layer.clipRectPx);
                        cropBounds = RectIntersect(cropBounds, clipGUI);
                    }
                    if (cropBounds.width <= 0f || cropBounds.height <= 0f) continue;

                    // Per-layer inner group: hard-clips the draw to cropBounds.
                    // Coords inside the group are offset so cropBounds.min == (0,0).
                    // Because UV is proportional to the draw rect, the group scissor
                    // automatically shows the correct texels at the boundary -- no manual
                    // UV math needed. This is more reliable than relying on the outer group.
                    GUI.BeginGroup(cropBounds);
                    float ox = r.x - cropBounds.x;
                    float oy = r.y - cropBounds.y;

                    var tileRect = new Rect(ox, oy, r.width, r.height);
                    if (tex != null)
                    {
                        var prevColor = GUI.color;
                        if (layer.useTintGradient && layer.tintGradient != null)
                        {
                            var previewTex = GetGradientTintPreview(tex, baseUV, layer.tintGradient, layer.tintGradientDirection);
                            GUI.color = Color.white;
                            if (previewTex != null)
                                GUI.DrawTexture(tileRect, previewTex, ScaleMode.StretchToFill, true);
                            else
                                GUI.DrawTextureWithTexCoords(tileRect, tex, baseUV, true);
                        }
                        else
                        {
                            GUI.color = layer.tint;
                            GUI.DrawTextureWithTexCoords(tileRect, tex, baseUV, true);
                        }
                        GUI.color = prevColor;
                    }
                    else if (layer.sourceType == OTTUIAtlasLayout.Layer.LayerSourceType.ColorFill)
                    {
                        if (layer.colorFillMode == OTTUIAtlasLayout.Layer.ColorFillMode.Gradient && layer.colorFillGradient != null)
                        {
                            DrawGradientPreviewRect(tileRect, layer.colorFillGradient, layer.gradientDirection);
                        }
                        else
                        {
                            EditorGUI.DrawRect(tileRect, layer.solidColor);
                        }
                    }
                    else if (layer.sourceType == OTTUIAtlasLayout.Layer.LayerSourceType.Text)
                    {
                        var ts = layer.textSource;
                        bool useGradTint = layer.useTintGradient && layer.tintGradient != null;
                        if (useGradTint)
                        {
                            int dispW = Mathf.Max(1, Mathf.RoundToInt(tileRect.width  * EditorGUIUtility.pixelsPerPoint));
                            int dispH = Mathf.Max(1, Mathf.RoundToInt(tileRect.height * EditorGUIUtility.pixelsPerPoint));
                            var textTex = GetTextPreviewTexture(layer, dispW, dispH);
                            if (textTex != null)
                            {
                                var previewTex = GetGradientTintPreview(textTex, new Rect(0f, 0f, 1f, 1f), layer.tintGradient, layer.tintGradientDirection, maxPx: 0);
                                GUI.DrawTexture(tileRect, previewTex != null ? previewTex : textTex, ScaleMode.StretchToFill, true);
                            }
                        }
                        else
                        {
                            int dispW = Mathf.Max(1, Mathf.RoundToInt(tileRect.width  * EditorGUIUtility.pixelsPerPoint));
                            int dispH = Mathf.Max(1, Mathf.RoundToInt(tileRect.height * EditorGUIUtility.pixelsPerPoint));
                            var textTex = GetTextPreviewTexture(layer, dispW, dispH);
                            if (textTex != null)
                                GUI.DrawTexture(tileRect, textTex, ScaleMode.StretchToFill, true);
                        }
                    }

                    GUI.EndGroup();
                }

            }

            // Draw interactables overlay (rect outlines + initial/placeholder text)
            if (screen.interactables != null)
            {
                foreach (var it in screen.interactables)
                {
                    if (it == null || !it.enabled) continue;
                    Rect r = ScreenPxToGUI(screenRect, screenW, screenH, it.rectPx);
                    DrawRectOutlineGUI(r, new Color(0.2f, 0.7f, 1f, 0.7f), 2f);

                    if (it.options is OTTUIAtlasLayout.TMPInputFieldOptions inOpt)
                    {
                        bool usePlaceholder = string.IsNullOrEmpty(inOpt.initialText) && !string.IsNullOrEmpty(inOpt.placeholderText);
                        string label = usePlaceholder ? inOpt.placeholderText : inOpt.initialText;
                        var ts = usePlaceholder ? inOpt.placeholderStyle : inOpt.textStyle;
                        if (!string.IsNullOrEmpty(label))
                            DrawInteractableTextPreview(r, label, ts, zoom);
                    }
                    else if (it.options is OTTUIAtlasLayout.TMPOutputFieldOptions outOpt && !string.IsNullOrEmpty(outOpt.initialText))
                    {
                        DrawInteractableTextPreview(r, outOpt.initialText, outOpt.textStyle, zoom);
                    }
                }
            }

            // Selection outline (active item)
            DrawSelectionOutline(screen, frame, screenRect, screenW, screenH);

            GUI.EndGroup(); // end canvas clip -- checker, grid, layers, Handles all clipped to screenRect

            // Interactions (dragging) -- event-only, no drawing, fine outside the group
            mouseContent = e.mousePosition + canvasScroll;
            HandleCanvasDrag(dragControlId, screen, frame, screenRect, screenW, screenH, mouseContent);

            GUI.EndScrollView();
        }

        private void DrawSelectionOutline(OTTUIAtlasLayout.Screen screen, OTTUIAtlasLayout.Frame frame, Rect screenRect, int screenW, int screenH)
        {
            Color fill = new Color(1f, 0.55f, 0f, 0.18f);

            if (activeKind == ActiveKind.Layer)
            {
                var layer = GetSelectedLayer(frame);
                if (layer != null)
                {
                    Rect r = ScreenPxToGUI(screenRect, screenW, screenH, layer.rectPx);
                    EditorGUI.DrawRect(r, fill);
                    DrawRectOutlineGUI(r, Color.yellow, 2f);
                }
            }
            else
            {
                var it = GetSelectedInteractable(screen);
                if (it != null)
                {
                    Rect r = ScreenPxToGUI(screenRect, screenW, screenH, it.rectPx);
                    EditorGUI.DrawRect(r, fill);
                    DrawRectOutlineGUI(r, new Color(0.2f, 0.7f, 1f, 1f), 2f);
                }
            }
        }

        private static void DrawInteractableTextPreview(Rect r, string text, OTTUIAtlasLayout.TMPTextStyle ts, float zoom)
        {
            int baseSize = ts.autoSize ? Mathf.Max(1, Mathf.RoundToInt(ts.fontSizeMax)) : Mathf.Max(1, Mathf.RoundToInt(ts.fontSize));
            var style = new GUIStyle(EditorStyles.label)
            {
                richText = ts.richText,
                wordWrap = ts.wordWrapping,
                clipping = TextClipping.Clip,
                fontSize = Mathf.Clamp(Mathf.RoundToInt(baseSize * zoom), 6, 512),
                alignment = TmpAlignToTextAnchor(ts.alignment),
            };
            style.normal.textColor = ts.vertexColor;
            if (ts.fontAsset != null && ts.fontAsset.sourceFontFile != null)
                style.font = ts.fontAsset.sourceFontFile;
            style.padding = new RectOffset(
                Mathf.RoundToInt(ts.margins.x * zoom),
                Mathf.RoundToInt(ts.margins.z * zoom),
                Mathf.RoundToInt(ts.margins.y * zoom),
                Mathf.RoundToInt(ts.margins.w * zoom));
            GUI.Label(r, text, style);
        }

        private static void DrawRectOutlineGUI(Rect r, Color color, float thickness)
        {
            // Top
            EditorGUI.DrawRect(new Rect(r.xMin, r.yMin, r.width, thickness), color);
            // Bottom
            EditorGUI.DrawRect(new Rect(r.xMin, r.yMax - thickness, r.width, thickness), color);
            // Left
            EditorGUI.DrawRect(new Rect(r.xMin, r.yMin, thickness, r.height), color);
            // Right
            EditorGUI.DrawRect(new Rect(r.xMax - thickness, r.yMin, thickness, r.height), color);
        }

        private OTTUIAtlasLayout.Layer GetSelectedLayer(OTTUIAtlasLayout.Frame frame)
        {
            if (frame == null || frame.layers == null) return null;
            if (selectedLayerIndex < 0 || selectedLayerIndex >= frame.layers.Count) return null;
            return frame.layers[selectedLayerIndex];
        }

        private OTTUIAtlasLayout.Interactable GetSelectedInteractable(OTTUIAtlasLayout.Screen screen)
        {
            if (screen == null || screen.interactables == null) return null;
            if (selectedInteractableIndex < 0 || selectedInteractableIndex >= screen.interactables.Count) return null;
            return screen.interactables[selectedInteractableIndex];
        }

        private bool TryGetActiveScreenFrame(out OTTUIAtlasLayout.Screen screen, out OTTUIAtlasLayout.Frame frame)
        {
            screen = null;
            frame = null;

            if (layout == null || layout.screens == null || layout.screens.Count == 0)
                return false;

            selectedScreenIndex = Mathf.Clamp(selectedScreenIndex, 0, layout.screens.Count - 1);
            screen = layout.screens[selectedScreenIndex];
            if (screen == null)
                return false;

            InitializeFrames(screen);
            if (screen.frames == null || screen.frames.Count == 0)
                return false;

            selectedFrameIndex = Mathf.Clamp(selectedFrameIndex, 0, screen.frames.Count - 1);
            frame = screen.frames[selectedFrameIndex];
            return frame != null;
        }

        private void DrawAtlasMiniMapInline(OTTUIAtlasLayout.Screen activeScreen, OTTUIAtlasLayout.Frame activeFrame)
        {
            using (new EditorGUILayout.VerticalScope("box"))
            {
                using (new EditorGUILayout.HorizontalScope())
                {
                    GUILayout.Label("Atlas Mini Map", EditorStyles.miniBoldLabel);
                    GUILayout.FlexibleSpace();
                    atlasMiniMapShowBackground = GUILayout.Toggle(atlasMiniMapShowBackground, new GUIContent("Atlas", "Show the baked atlas image as the background (falls back to a flat fill when nothing is baked yet)."), EditorStyles.miniButton, GUILayout.Width(50));
                    atlasMiniMapShowLayers = GUILayout.Toggle(atlasMiniMapShowLayers, "Layers", EditorStyles.miniButton, GUILayout.Width(60));
                    atlasMiniMapShowInteractables = GUILayout.Toggle(atlasMiniMapShowInteractables, "Interactables", EditorStyles.miniButton, GUILayout.Width(80));
                }

                // Reserve a fixed drawing area inside the panel
                float w = Mathf.Max(120f, atlasMiniMapWidth - 16f);
                var rect = GUILayoutUtility.GetRect(w, 240f, GUILayout.ExpandWidth(true), GUILayout.ExpandHeight(false));

                if (layout == null)
                {
                    EditorGUI.DrawRect(rect, new Color(0, 0, 0, 0.1f));
                    GUI.Label(rect, "(no layout)", EditorStyles.centeredGreyMiniLabel);
                    return;
                }

                if (activeScreen == null || activeFrame == null)
                {
                    EditorGUI.DrawRect(rect, new Color(0, 0, 0, 0.1f));
                    GUI.Label(rect, "(no active screen/frame)", EditorStyles.centeredGreyMiniLabel);
                    return;
                }

                DrawAtlasMiniMapContent(rect, activeScreen, activeFrame);
            }
        }

        // Canvas drag: does NOT change selection. It only moves the currently selected item
        // if the click starts inside that item rect.
        private void HandleCanvasDrag(int dragControlId, OTTUIAtlasLayout.Screen screen, OTTUIAtlasLayout.Frame frame, Rect screenDrawRect, int screenW, int screenH, Vector2 mouseContent)
        {
            var e = Event.current;

            RectInt currentRect;
            bool locked;
            bool hasTarget;

            if (activeKind == ActiveKind.Layer)
            {
                var layer = GetSelectedLayer(frame);
                hasTarget = layer != null;
                currentRect = hasTarget ? layer.rectPx : default;
                locked = hasTarget && layer.locked;
            }
            else
            {
                var it = GetSelectedInteractable(screen);
                hasTarget = it != null;
                currentRect = hasTarget ? it.rectPx : default;
                locked = hasTarget && it.locked;
            }

            if (!hasTarget) return;

            // Start drag ONLY if inside the selected rect
            if (e.type == EventType.MouseDown && e.button == 0 && !e.alt)
            {
                if (!locked)
                {
                    Rect targetRectGui = ScreenPxToGUI(screenDrawRect, screenW, screenH, currentRect);
                    if (targetRectGui.Contains(mouseContent))
                    {
                        Undo.RecordObject(layout, activeKind == ActiveKind.Layer ? "Move Layer" : "Move Interactable");
                        draggingItem = true;
                        dragStartMouseScreen = GUIUtility.GUIToScreenPoint(e.mousePosition);
                        dragStartRect = currentRect;
                        GUIUtility.hotControl = dragControlId;
                        e.Use();
                    }
                }
            }

            // Drag move
            if (e.type == EventType.MouseDrag && draggingItem && GUIUtility.hotControl == dragControlId)
            {
                if (!locked)
                {
                    Vector2 curMouseScreen = GUIUtility.GUIToScreenPoint(e.mousePosition);
                    Vector2 deltaGUI = curMouseScreen - dragStartMouseScreen;
                    Vector2 deltaPx = new Vector2(deltaGUI.x / zoom, -deltaGUI.y / zoom);

                    int dx = Mathf.RoundToInt(deltaPx.x);
                    int dy = Mathf.RoundToInt(deltaPx.y);

                    var r = dragStartRect;
                    r.x += dx;
                    r.y += dy;

                    if (layout.snapToGrid && layout.gridSize > 1)
                    {
                        r.x = Snap(r.x, layout.gridSize);
                        r.y = Snap(r.y, layout.gridSize);
                    }

                    // Apply
                    if (activeKind == ActiveKind.Layer)
                    {
                        var layer = GetSelectedLayer(frame);
                        if (layer != null) layer.rectPx = r;
                    }
                    else
                    {
                        var it = GetSelectedInteractable(screen);
                        if (it != null) it.rectPx = r;
                    }

                    EditorUtility.SetDirty(layout);
                }

                e.Use();
                Repaint();
            }

            // End drag
            if ((e.type == EventType.MouseUp || e.rawType == EventType.MouseUp) && e.button == 0)
            {
                if (GUIUtility.hotControl == dragControlId)
                    GUIUtility.hotControl = 0;

                draggingItem = false;
            }
        }

        private Rect ScreenPxToGUI(Rect screenDrawRect, int screenW, int screenH, RectInt rectPx)
        {
            float sx = screenDrawRect.width / screenW;
            float sy = screenDrawRect.height / screenH;

            float x = screenDrawRect.xMin + rectPx.x * sx;
            float yTop = screenDrawRect.yMax - (rectPx.y + rectPx.height) * sy; // flip Y (bottom-left px)
            float w = rectPx.width * sx;
            float h = rectPx.height * sy;

            return new Rect(x, yTop, w, h);
        }
        private static bool ConfirmRemove(string kind, string name, string extra = null)
        {
            string safeName = string.IsNullOrWhiteSpace(name) ? "(unnamed)" : name.Trim();
            string msg = $"Remove {kind} '{safeName}'?";
            if (!string.IsNullOrWhiteSpace(extra))
                msg += $"\n\n{extra}";

            return EditorUtility.DisplayDialog(
                $"Remove {kind}?",
                msg,
                "Remove",
                "Cancel"
            );
        }

        private static int Snap(int v, int grid)
        {
            if (grid <= 1) return v;
            return Mathf.RoundToInt(v / (float)grid) * grid;
        }

        // Returns the intersection of two rects, or Rect.zero if they don't overlap.
        private static Rect RectIntersect(Rect a, Rect b)
        {
            float xMin = Mathf.Max(a.xMin, b.xMin);
            float yMin = Mathf.Max(a.yMin, b.yMin);
            float xMax = Mathf.Min(a.xMax, b.xMax);
            float yMax = Mathf.Min(a.yMax, b.yMax);
            if (xMax <= xMin || yMax <= yMin) return Rect.zero;
            return Rect.MinMaxRect(xMin, yMin, xMax, yMax);
        }


        private void DrawAtlasMiniMapContent(Rect contentRect, OTTUIAtlasLayout.Screen activeScreen, OTTUIAtlasLayout.Frame activeFrame)
        {
            if (layout == null) return;
            int aw = Mathf.Max(1, layout.atlasWidth);
            int ah = Mathf.Max(1, layout.atlasHeight);

            // Fit the whole atlas into the content rect (keep aspect)
            float atlasAspect = aw / (float)ah;
            float targetW = contentRect.width;
            float targetH = targetW / atlasAspect;
            if (targetH > contentRect.height)
            {
                targetH = contentRect.height;
                targetW = targetH * atlasAspect;
            }

            var atlasRect = new Rect(
                contentRect.x + (contentRect.width - targetW) * 0.5f,
                contentRect.y + (contentRect.height - targetH) * 0.5f,
                targetW,
                targetH
            );

            // Baked atlas image as background. When toggled off, or nothing has been baked yet,
            // this falls through to the panel's existing flat fill (unchanged look).
            if (atlasMiniMapShowBackground && layout.existingAtlasPreview != null)
                GUI.DrawTexture(atlasRect, layout.existingAtlasPreview, ScaleMode.StretchToFill, true);

            // Atlas border
            Handles.BeginGUI();
            Handles.color = EditorGUIUtility.isProSkin ? new Color(1f, 1f, 1f, 0.12f) : new Color(0f, 0f, 0f, 0.15f);
            Handles.DrawAAPolyLine(1.5f,
                new Vector3(atlasRect.xMin, atlasRect.yMin),
                new Vector3(atlasRect.xMax, atlasRect.yMin),
                new Vector3(atlasRect.xMax, atlasRect.yMax),
                new Vector3(atlasRect.xMin, atlasRect.yMax),
                new Vector3(atlasRect.xMin, atlasRect.yMin));

            if (layout.screens != null)
            {
                foreach (var s in layout.screens)
                {
                    if (s == null) continue;
                    InitializeFrames(s);
                    if (s.frames == null) continue;

                    foreach (var f in s.frames)
                    {
                        if (f == null) continue;

                        // Frame rect in atlas pixels -> minimap GUI rect
                        Rect fr = AtlasPxToMiniMap(atlasRect, aw, ah, f.atlasRectPx);

                        bool isActive = (s == activeScreen) && (f == activeFrame);
                        bool isDisabled = !s.enabled || !f.enabled;

                        // Frame outline (disabled frames stay visible - they still reserve atlas space - but dimmed gray)
                        Handles.color = isDisabled ? new Color(0.6f, 0.6f, 0.6f, isActive ? 0.6f : 0.2f)
                                      : isActive ? new Color(1f, 0.85f, 0.2f, 0.95f) : new Color(0.4f, 0.8f, 1f, 0.25f);
                        Handles.DrawAAPolyLine(isActive ? 2.5f : 1.5f,
                            new Vector3(fr.xMin, fr.yMin),
                            new Vector3(fr.xMax, fr.yMin),
                            new Vector3(fr.xMax, fr.yMax),
                            new Vector3(fr.xMin, fr.yMax),
                            new Vector3(fr.xMin, fr.yMin));

                        // Optional: layer boxes (relative to the frame)
                        if (atlasMiniMapShowLayers && f.layers != null && f.atlasRectPx.width > 0 && f.atlasRectPx.height > 0)
                        {
                            foreach (var l in f.layers.Where(x => x != null && x.enabled))
                            {
                                Rect lr = LayerPxToMiniMap(fr, f.atlasRectPx.width, f.atlasRectPx.height, l.rectPx);
                                // Outline only (no fill): layers stack/overlap, so per-layer fills would flood the frame and hide the atlas background.
                                // Warm-orange reads clearly over the baked image and stays distinct from the green interactables.
                                Handles.color = isActive ? new Color(1f, 0.75f, 0.25f, 0.95f) : new Color(1f, 0.75f, 0.25f, 0.7f);
                                Handles.DrawAAPolyLine(isActive ? 2f : 1.5f,
                                    new Vector3(lr.xMin, lr.yMin),
                                    new Vector3(lr.xMax, lr.yMin),
                                    new Vector3(lr.xMax, lr.yMax),
                                    new Vector3(lr.xMin, lr.yMax),
                                    new Vector3(lr.xMin, lr.yMin));
                            }
                        }

                        // Optional: interactable boxes (relative to the frame)
                        if (atlasMiniMapShowInteractables && s.interactables != null && f.atlasRectPx.width > 0 && f.atlasRectPx.height > 0)
                        {
                            foreach (var it in s.interactables.Where(x => x != null && x.enabled))
                            {
                                Rect ir = LayerPxToMiniMap(fr, f.atlasRectPx.width, f.atlasRectPx.height, it.rectPx);
                                // Interactables are the primary elements: bold green fill + outline so they pop over the atlas image.
                                Color iFill = isActive ? new Color(0.3f, 1f, 0.55f, 0.32f) : new Color(0.3f, 1f, 0.55f, 0.18f);
                                Color iLine = isActive ? new Color(0.25f, 1f, 0.5f, 1f) : new Color(0.3f, 1f, 0.55f, 0.85f);
                                Handles.DrawSolidRectangleWithOutline(ir, iFill, new Color(0f, 0f, 0f, 0f));
                                Handles.color = iLine;
                                Handles.DrawAAPolyLine(isActive ? 2.5f : 2f,
                                    new Vector3(ir.xMin, ir.yMin),
                                    new Vector3(ir.xMax, ir.yMin),
                                    new Vector3(ir.xMax, ir.yMax),
                                    new Vector3(ir.xMin, ir.yMax),
                                    new Vector3(ir.xMin, ir.yMin));
                            }
                        }
                    }
                }
            }

            Handles.EndGUI();

            // Click-to-select and hover tooltip for each frame
            var evt = Event.current;
            bool mouseInMap = contentRect.Contains(evt.mousePosition);

            if (layout.screens != null)
            {
                for (int si = 0; si < layout.screens.Count; si++)
                {
                    var s = layout.screens[si];
                    if (s == null || s.frames == null) continue;

                    for (int fi = 0; fi < s.frames.Count; fi++)
                    {
                        var f = s.frames[fi];
                        if (f == null) continue;

                        Rect fr = AtlasPxToMiniMap(atlasRect, aw, ah, f.atlasRectPx);
                        string disabledTag = !s.enabled ? "  (screen disabled)" : !f.enabled ? "  (disabled)" : "";
                        string tip = $"{s.name}  /  {f.name}{disabledTag}\n{f.atlasRectPx.width} x {f.atlasRectPx.height} px  @  ({f.atlasRectPx.x}, {f.atlasRectPx.y})";

                        EditorGUIUtility.AddCursorRect(fr, MouseCursor.Link);

                        if (GUI.Button(fr, new GUIContent("", tip), GUIStyle.none))
                        {
                            selectedScreenIndex = si;
                            selectedFrameIndex = fi;
                            selectedLayerIndex = Mathf.Clamp(selectedLayerIndex, -1, (f.layers?.Count ?? 1) - 1);
                            activeKind = ActiveKind.Layer;
                            GUI.FocusControl(null);
                            Repaint();
                        }
                    }
                }
            }

            // Custom floating tooltip near the cursor
            if (mouseInMap && !string.IsNullOrEmpty(GUI.tooltip))
            {
                var tipContent = new GUIContent(GUI.tooltip);
                var tipStyle = EditorStyles.helpBox;
                var sz = tipStyle.CalcSize(tipContent);
                sz.x = Mathf.Max(sz.x, 120f);
                float tx = evt.mousePosition.x + 14f;
                float ty = evt.mousePosition.y + 6f;
                if (tx + sz.x > contentRect.xMax) tx = evt.mousePosition.x - sz.x - 6f;
                if (ty + sz.y > contentRect.yMax) ty = evt.mousePosition.y - sz.y - 6f;
                GUI.Box(new Rect(tx, ty, sz.x, sz.y), tipContent, tipStyle);
                Repaint();
            }

            // Tiny legend/footer
            var footer = new Rect(contentRect.x, contentRect.yMax - 18, contentRect.width, 18);
            GUI.Label(footer, $"{aw}x{ah}" + (atlasMiniMapShowLayers ? "  (frames + layers)" : "  (frames)"), EditorStyles.centeredGreyMiniLabel);
        }

        private static Rect AtlasPxToMiniMap(Rect atlasRectGui, int atlasW, int atlasH, RectInt atlasPx)
        {
            // atlasPx origin is bottom-left; GUI y grows downward, so flip Y
            float sx = atlasRectGui.width / atlasW;
            float sy = atlasRectGui.height / atlasH;

            float x = atlasRectGui.xMin + atlasPx.x * sx;
            float yTop = atlasRectGui.yMax - (atlasPx.y + atlasPx.height) * sy;
            float w = atlasPx.width * sx;
            float h = atlasPx.height * sy;
            return new Rect(x, yTop, w, h);
        }

        private static Rect LayerPxToMiniMap(Rect frameRectGui, int frameW, int frameH, RectInt layerPx)
        {
            // layerPx origin bottom-left in screen space (frame space)
            float sx = frameRectGui.width / Mathf.Max(1, frameW);
            float sy = frameRectGui.height / Mathf.Max(1, frameH);

            float x = frameRectGui.xMin + layerPx.x * sx;
            float yTop = frameRectGui.yMax - (layerPx.y + layerPx.height) * sy;
            float w = layerPx.width * sx;
            float h = layerPx.height * sy;
            return new Rect(x, yTop, w, h);
        }

        private static Texture2D GetLayerPreviewTexture(OTTUIAtlasLayout.Layer layer, out Rect? uvRect)
        {
            uvRect = null;
            if (layer == null) return null;

            if (layer.sourceType == OTTUIAtlasLayout.Layer.LayerSourceType.Sprite)
            {
                var spr = layer.sprite;
                if (spr == null || spr.texture == null) return null;

                var tex = spr.texture;
                var tr = spr.textureRect;
                uvRect = new Rect(
                    tr.x / tex.width,
                    tr.y / tex.height,
                    tr.width / tex.width,
                    tr.height / tex.height
                );
                return tex;
            }

            if (layer.sourceType == OTTUIAtlasLayout.Layer.LayerSourceType.Text)
            {
                return null; // drawn as placeholder in canvas; rasterization happens in baker
            }

            if (layer.sourceType == OTTUIAtlasLayout.Layer.LayerSourceType.ColorFill)
            {
                return null; // drawn as EditorGUI.DrawRect / gradient slices in the preview
            }

            return layer.texture;
        }

        private void DrawCustomGradientField(OTTUIAtlasLayout layout, OTTUIAtlasLayout.Layer layer)
        {
            using (new EditorGUILayout.HorizontalScope())
            {
                EditorGUILayout.PrefixLabel("Gradient");

                // Clickable preview bar.
                var barRect = GUILayoutUtility.GetRect(GUIContent.none, GUIStyle.none,
                    GUILayout.Height(EditorGUIUtility.singleLineHeight), GUILayout.ExpandWidth(true));

                GradientEditorPopup.DrawGradientBar(barRect, layer.colorFillGradient);

                if (Event.current.type == EventType.MouseDown && barRect.Contains(Event.current.mousePosition))
                {
                    Event.current.Use();
                    GradientEditorPopup.Open(
                        GUIUtility.GUIToScreenRect(barRect),
                        layer.colorFillGradient,
                        () => { EditorUtility.SetDirty(layout); Repaint(); });
                }
            }
        }

        private void DrawTintGradientField(OTTUIAtlasLayout layout, OTTUIAtlasLayout.Layer layer)
        {
            using (new EditorGUILayout.HorizontalScope())
            {
                EditorGUILayout.PrefixLabel("Gradient");

                var barRect = GUILayoutUtility.GetRect(GUIContent.none, GUIStyle.none,
                    GUILayout.Height(EditorGUIUtility.singleLineHeight), GUILayout.ExpandWidth(true));

                GradientEditorPopup.DrawGradientBar(barRect, layer.tintGradient);

                if (Event.current.type == EventType.MouseDown && barRect.Contains(Event.current.mousePosition))
                {
                    Event.current.Use();
                    GradientEditorPopup.Open(
                        GUIUtility.GUIToScreenRect(barRect),
                        layer.tintGradient,
                        () => { EditorUtility.SetDirty(layout); Repaint(); });
                }
            }
        }

        private static Gradient CopyGradient(Gradient src)
        {
            if (src == null) return new Gradient();
            var dst = new Gradient();
            dst.SetKeys(src.colorKeys, src.alphaKeys);
            dst.mode = src.mode;
            return dst;
        }

        private static OTTUIAtlasLayout.Layer DeepCopyLayer(OTTUIAtlasLayout.Layer src, int order)
        {
            return new OTTUIAtlasLayout.Layer
            {
                name              = src.name + " (Clone)",
                order             = order,
                enabled           = src.enabled,
                locked            = src.locked,
                sourceType        = src.sourceType,
                texture           = src.texture,
                sprite            = src.sprite,
                solidColor        = src.solidColor,
                colorFillMode     = src.colorFillMode,
                gradientDirection = src.gradientDirection,
                colorFillGradient = CopyGradient(src.colorFillGradient),
                tint              = src.tint,
                useTintGradient   = src.useTintGradient,
                tintGradient      = CopyGradient(src.tintGradient),
                tintGradientDirection = src.tintGradientDirection,
                textSource = src.textSource == null ? null : new OTTUIAtlasLayout.Layer.TextSource
                {
                    text      = src.textSource.text,
                    font      = src.textSource.font,
                    fontStyle = src.textSource.fontStyle,
                    autoSize  = src.textSource.autoSize,
                    fontSize  = src.textSource.fontSize,
                    minSize   = src.textSource.minSize,
                    maxSize   = src.textSource.maxSize,
                    color     = src.textSource.color,
                    alignment = src.textSource.alignment,
                    wordWrap  = src.textSource.wordWrap,
                    padding   = src.textSource.padding,
                },
                rectPx         = src.rectPx,
                rotationDeg    = src.rotationDeg,
                repeatX        = src.repeatX,
                repeatY        = src.repeatY,
                repeatSpacingX = src.repeatSpacingX,
                repeatSpacingY = src.repeatSpacingY,
                clipToRect     = src.clipToRect,
                clipRectPx     = src.clipRectPx,
                preserveAlpha  = src.preserveAlpha,
            };
        }

        private static readonly Dictionary<string, Texture2D> s_gradTexCache = new();
        private static readonly Dictionary<string, Texture2D> s_gradTintPreviewCache = new();
        private static readonly Dictionary<string, Texture2D> s_textPreviewCache = new();
        private static readonly Dictionary<OTTUIAtlasLayout.Layer, (string key, Texture2D tex)> s_transformedPreviewCache = new();

        private static string TextPreviewCacheKey(OTTUIAtlasLayout.Layer.TextSource ts, int w, int h, bool white)
        {
            if (ts == null) return $"null:{w}:{h}:{white}";
            int fontId = ts.font != null ? ts.font.GetInstanceID() : 0;
            return $"{ts.text}|{fontId}|{(int)ts.fontStyle}|{ts.autoSize}|{ts.fontSize}|{ts.minSize}|{ts.maxSize}|{ColorUtility.ToHtmlStringRGBA(white ? Color.white : ts.color)}|{(int)ts.alignment}|{ts.wordWrap}|{ts.padding.x:F1},{ts.padding.y:F1}|{w}:{h}";
        }

        private static Texture2D GetTextPreviewTexture(OTTUIAtlasLayout.Layer layer, int renderW, int renderH)
        {
            var ts = layer.textSource;
            if (ts == null) return null;
            bool white = layer.useTintGradient && layer.tintGradient != null;
            string key = TextPreviewCacheKey(ts, renderW, renderH, white);
            if (s_textPreviewCache.TryGetValue(key, out var cached) && cached != null)
                return cached;
            // Scale font sizes proportionally from atlas pixel space to display pixel space so text
            // occupies the same fraction of the canvas at any zoom level.
            int atlasW = Mathf.Max(1, layer.rectPx.width);
            int atlasH = Mathf.Max(1, layer.rectPx.height);
            float fontScale = Mathf.Min(renderW / (float)atlasW, renderH / (float)atlasH);
            var scaledTs = ScaleTextSource(ts, fontScale);
            var tex = OTTUIAtlasBaker.RenderTextTexture(scaledTs, renderW, renderH, white ? Color.white : null);
            if (tex != null) tex.hideFlags = HideFlags.HideAndDontSave;
            s_textPreviewCache[key] = tex;
            return tex;
        }

        private static Texture2D GetTransformedLayerPreview(OTTUIAtlasLayout.Layer layer, int frameW, int frameH)
        {
            var source = layer.sourceType == OTTUIAtlasLayout.Layer.LayerSourceType.Sprite ? (layer.sprite != null ? layer.sprite.texture : null) : layer.texture;
            string key = $"{frameW}:{frameH}:{(source != null ? source.imageContentsHash.ToString() : "")}:{EditorJsonUtility.ToJson(layer)}";
            if (s_transformedPreviewCache.TryGetValue(layer, out var cached))
            {
                if (cached.key == key && cached.tex != null) return cached.tex;
                DestroyImmediate(cached.tex);
            }
            else if (s_transformedPreviewCache.Count >= 64)
            {
                foreach (var old in s_transformedPreviewCache.Values) DestroyImmediate(old.tex);
                s_transformedPreviewCache.Clear();
            }
            var tex = OTTUIAtlasBaker.RenderLayer(layer, frameW, frameH);
            s_transformedPreviewCache[layer] = (key, tex);
            return tex;
        }

        private static OTTUIAtlasLayout.Layer.TextSource ScaleTextSource(OTTUIAtlasLayout.Layer.TextSource ts, float scale)
        {
            if (Mathf.Approximately(scale, 1f)) return ts;
            return new OTTUIAtlasLayout.Layer.TextSource
            {
                text      = ts.text,
                font      = ts.font,
                fontStyle = ts.fontStyle,
                autoSize  = ts.autoSize,
                fontSize  = Mathf.Max(1, Mathf.RoundToInt(ts.fontSize * scale)),
                minSize   = Mathf.Max(1, Mathf.RoundToInt(ts.minSize  * scale)),
                maxSize   = Mathf.Max(1, Mathf.RoundToInt(ts.maxSize  * scale)),
                color     = ts.color,
                alignment = ts.alignment,
                wordWrap  = ts.wordWrap,
                padding   = ts.padding * scale,
            };
        }

        private static string GradientCacheKey(Gradient g, OTTUIAtlasLayout.Layer.GradientDirection dir)
        {
            var sb = new System.Text.StringBuilder();
            sb.Append((int)dir).Append(':').Append((int)g.mode);
            foreach (var k in g.colorKeys)
                sb.Append(',').Append(k.time.ToString("F4")).Append(':').Append(ColorUtility.ToHtmlStringRGBA(k.color));
            sb.Append('|');
            foreach (var k in g.alphaKeys)
                sb.Append(',').Append(k.time.ToString("F4")).Append(':').Append(k.alpha.ToString("F4"));
            return sb.ToString();
        }

        private static Texture2D BuildGradientPreviewTex(Gradient g, OTTUIAtlasLayout.Layer.GradientDirection dir)
        {
            bool horiz = dir == OTTUIAtlasLayout.Layer.GradientDirection.Horizontal;
            bool vert  = dir == OTTUIAtlasLayout.Layer.GradientDirection.Vertical;
            int w = horiz ? 256 : (vert ?   1 : 64);
            int h = horiz ?   1 : (vert ? 256 : 64);
            var tex = new Texture2D(w, h, TextureFormat.RGBA32, false)
            {
                filterMode = FilterMode.Bilinear,
                wrapMode   = TextureWrapMode.Clamp,
            };
            var pixels = new Color32[w * h];
            for (int yi = 0; yi < h; yi++)
            {
                // Mirror the baker: SetPixels y=0 is bottom row, flip so ny=0 is top (GUI convention).
                float ny = h > 1 ? 1f - (float)yi / (h - 1) : 0f;
                for (int xi = 0; xi < w; xi++)
                {
                    float nx = w > 1 ? (float)xi / (w - 1) : 0f;
                    float t;
                    switch (dir)
                    {
                        case OTTUIAtlasLayout.Layer.GradientDirection.Horizontal:   t = nx; break;
                        case OTTUIAtlasLayout.Layer.GradientDirection.Vertical:     t = ny; break;
                        case OTTUIAtlasLayout.Layer.GradientDirection.DiagonalTLBR: t = (nx + ny) * 0.5f; break;
                        case OTTUIAtlasLayout.Layer.GradientDirection.DiagonalBLTR: t = (nx + (1f - ny)) * 0.5f; break;
                        default: // Radial
                            float cx = nx - 0.5f, cy = ny - 0.5f;
                            t = Mathf.Clamp01(Mathf.Sqrt(cx * cx + cy * cy) * 2f);
                            break;
                    }
                    pixels[yi * w + xi] = g.Evaluate(t);
                }
            }
            tex.SetPixels32(pixels);
            tex.Apply(false);
            return tex;
        }

        private static void DrawGradientPreviewRect(Rect r, Gradient gradient, OTTUIAtlasLayout.Layer.GradientDirection direction)
        {
            var key = GradientCacheKey(gradient, direction);
            if (!s_gradTexCache.TryGetValue(key, out var tex) || tex == null)
            {
                tex = BuildGradientPreviewTex(gradient, direction);
                s_gradTexCache[key] = tex;
            }
            GUI.DrawTexture(r, tex, ScaleMode.StretchToFill, true);
        }

        // Builds and caches a gradient-tinted preview of src. Max 128px on either axis so it stays fast.
        // Applies the same multiply-blend and y-flip as the baker, so the preview matches the bake exactly.
        private static Texture2D GetGradientTintPreview(
            Texture2D src, Rect uv,
            Gradient gradient, OTTUIAtlasLayout.Layer.GradientDirection dir,
            int maxPx = 128)
        {
            if (src == null || gradient == null) return null;

            string key = $"{src.GetInstanceID()}:{uv.x:F3},{uv.y:F3},{uv.width:F3},{uv.height:F3}:{GradientCacheKey(gradient, dir)}:{maxPx}";
            if (s_gradTintPreviewCache.TryGetValue(key, out var cached) && cached != null)
                return cached;

            // GPU->CPU copy if the texture isn't directly readable.
            bool createdReadable = false;
            Texture2D readable = src;
            if (!src.isReadable)
            {
                var prevRT = RenderTexture.active;
                var rt = RenderTexture.GetTemporary(src.width, src.height, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Default);
                try
                {
                    Graphics.Blit(src, rt);
                    RenderTexture.active = rt;
                    readable = new Texture2D(src.width, src.height, TextureFormat.RGBA32, false, false);
                    readable.hideFlags = HideFlags.HideAndDontSave;
                    readable.ReadPixels(new Rect(0, 0, src.width, src.height), 0, 0, false);
                    readable.Apply(false, false);
                    createdReadable = true;
                }
                finally
                {
                    RenderTexture.active = prevRT;
                    RenderTexture.ReleaseTemporary(rt);
                }
            }

            try
            {
                int sw = readable.width;
                int sh = readable.height;

                int ux0 = Mathf.Clamp(Mathf.RoundToInt(uv.x      * sw), 0, sw - 1);
                int uy0 = Mathf.Clamp(Mathf.RoundToInt(uv.y      * sh), 0, sh - 1);
                int uw  = Mathf.Clamp(Mathf.RoundToInt(uv.width  * sw), 1, sw - ux0);
                int uh  = Mathf.Clamp(Mathf.RoundToInt(uv.height * sh), 1, sh - uy0);

                float scale = maxPx > 0 ? Mathf.Min(1f, maxPx / (float)Mathf.Max(uw, uh, 1)) : 1f;
                int pw = Mathf.Max(1, Mathf.RoundToInt(uw * scale));
                int ph = Mathf.Max(1, Mathf.RoundToInt(uh * scale));

                var srcPx = readable.GetPixels32();
                var dstPx = new Color32[pw * ph];

                for (int y = 0; y < ph; y++)
                {
                    int sy = Mathf.Clamp(uy0 + (y * uh) / ph, uy0, uy0 + uh - 1);
                    // Mirror baker: y=0 is bottom row -> flip so t=0 means top.
                    float ny = ph > 1 ? 1f - y / (float)(ph - 1) : 0f;

                    for (int x = 0; x < pw; x++)
                    {
                        int sx = Mathf.Clamp(ux0 + (x * uw) / pw, ux0, ux0 + uw - 1);
                        var s = srcPx[sy * sw + sx];

                        float nx = pw > 1 ? x / (float)(pw - 1) : 0f;
                        float t;
                        switch (dir)
                        {
                            case OTTUIAtlasLayout.Layer.GradientDirection.Horizontal:   t = nx; break;
                            case OTTUIAtlasLayout.Layer.GradientDirection.Vertical:     t = ny; break;
                            case OTTUIAtlasLayout.Layer.GradientDirection.DiagonalTLBR: t = (nx + ny) * 0.5f; break;
                            case OTTUIAtlasLayout.Layer.GradientDirection.DiagonalBLTR: t = (nx + (1f - ny)) * 0.5f; break;
                            default: // Radial
                                float cx = nx - 0.5f, cy = ny - 0.5f;
                                t = Mathf.Clamp01(Mathf.Sqrt(cx * cx + cy * cy) * 2f);
                                break;
                        }

                        Color tint = gradient.Evaluate(t);
                        dstPx[y * pw + x] = new Color32(
                            (byte)(s.r * tint.r),
                            (byte)(s.g * tint.g),
                            (byte)(s.b * tint.b),
                            (byte)(s.a * tint.a)
                        );
                    }
                }

                var result = new Texture2D(pw, ph, TextureFormat.RGBA32, false)
                {
                    filterMode = FilterMode.Bilinear,
                    wrapMode   = TextureWrapMode.Clamp,
                    hideFlags  = HideFlags.HideAndDontSave,
                };
                result.SetPixels32(dstPx);
                result.Apply(false);
                s_gradTintPreviewCache[key] = result;
                return result;
            }
            finally
            {
                if (createdReadable && readable != null)
                    UnityEngine.Object.DestroyImmediate(readable);
            }
        }

        private void DrawChecker(Rect r)
        {
            // Use EditorGUI.DrawRect (goes through GUI.DrawTexture internally) instead of Handles,
            // so the scroll view's scissor rect is correctly inherited and tiles never bleed outside
            // the viewport -- Handles.BeginGUI resets the scissor to the full editor window.
            int size = 16;
            var even = new Color(0.2f,  0.2f,  0.2f,  1f);
            var odd  = new Color(0.25f, 0.25f, 0.25f, 1f);

            for (float y = r.yMin; y < r.yMax; y += size)
            for (float x = r.xMin; x < r.xMax; x += size)
            {
                bool isOdd = (((int)((x - r.xMin) / size) + (int)((y - r.yMin) / size)) & 1) == 1;
                float tw = Mathf.Min(size, r.xMax - x);
                float th = Mathf.Min(size, r.yMax - y);
                EditorGUI.DrawRect(new Rect(x, y, tw, th), isOdd ? odd : even);
            }
        }

        private void DrawGrid(Rect r, int screenW, int screenH)
        {
            if (!layout.snapToGrid || layout.gridSize <= 1) return;

            float sx = r.width / screenW;
            float sy = r.height / screenH;
            var lineColor = new Color(1f, 1f, 1f, 0.08f);

            // Use 1px EditorGUI.DrawRect strips instead of Handles lines so the scroll view's
            // scissor is inherited correctly (Handles.BeginGUI resets it to the full window).
            for (int x = 0; x <= screenW; x += layout.gridSize)
            {
                float gx = r.xMin + x * sx;
                EditorGUI.DrawRect(new Rect(gx, r.yMin, 1f, r.height), lineColor);
            }

            for (int y = 0; y <= screenH; y += layout.gridSize)
            {
                float gy = r.yMax - y * sy;
                EditorGUI.DrawRect(new Rect(r.xMin, gy, r.width, 1f), lineColor);
            }
        }
    }
}
#endif
