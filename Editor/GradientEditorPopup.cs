#if UNITY_EDITOR
using System.Collections.Generic;
using System.Reflection;
using UnityEditor;
using UnityEngine;

namespace OTTLabs.UIBuilder.Editor
{
    // -- Unity internal preset-library bridge ---------------------------------
    // Diagnostics revealed:
    //   GetLibrary[T](ScriptableObjectSaveLoadHelper<T>, string path)  -- loads existing file
    //   CreateLibrary[T](ScriptableObjectSaveLoadHelper<T>, string path) -- creates new file
    //   SaveLibrary[T](ScriptableObjectSaveLoadHelper<T>, T lib, string path) -- persists changes
    // File lives at Library/GradientPresets.gradients -- same as Unity's built-in picker.
    internal static class GradientPresetBridge
    {
        static readonly Assembly    s_Asm        = typeof(EditorWindow).Assembly;
        static readonly System.Type s_LibType    = s_Asm.GetType("UnityEditor.GradientPresetLibrary");
        static readonly System.Type s_ManType    = s_Asm.GetType("UnityEditor.PresetLibraryManager");
        static readonly System.Type s_HelperOpen = s_Asm.GetType("UnityEditor.ScriptableObjectSaveLoadHelper`1");
        static readonly System.Type s_SaveType   = s_Asm.GetType("UnityEditor.SaveType");

        const string k_Path = "Library/GradientPresets";
        static readonly BindingFlags k_BF = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

        // -- Cached helper ----------------------------------------------------
        static object s_Helper;
        static object Helper()
        {
            if (s_Helper != null) return s_Helper;
            if (s_HelperOpen == null || s_LibType == null || s_SaveType == null) return null;
            var closed = s_HelperOpen.MakeGenericType(s_LibType);
            var ctor   = closed.GetConstructor(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic,
                             null, new[] { typeof(string), s_SaveType }, null);
            if (ctor == null) return null;
            try { s_Helper = ctor.Invoke(new object[] { "gradients", System.Enum.Parse(s_SaveType, "Text") }); }
            catch { return null; }
            return s_Helper;
        }

        // -- Cached method infos ----------------------------------------------
        static MethodInfo s_GetLib, s_CreateLib, s_SaveLib;
        static void CacheMethods()
        {
            if (s_GetLib != null) return;
            if (s_ManType == null || s_LibType == null) return;
            foreach (var m in s_ManType.GetMethods(k_BF))
            {
                if (!m.IsGenericMethodDefinition) continue;
                int pc = m.GetParameters().Length;
                if (m.Name == "GetLibrary"    && pc == 2) s_GetLib    = m.MakeGenericMethod(s_LibType);
                if (m.Name == "CreateLibrary" && pc == 2) s_CreateLib = m.MakeGenericMethod(s_LibType);
                if (m.Name == "SaveLibrary"   && pc == 3) s_SaveLib   = m.MakeGenericMethod(s_LibType);
            }
        }

        // -- Manager singleton ------------------------------------------------
        static object Manager =>
            s_ManType?.GetProperty("instance",
                BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.FlattenHierarchy)
                     ?.GetValue(null);

        // -- GetLibrary: load existing, fall back to CreateLibrary ------------
        static object GetLibrary()
        {
            CacheMethods();
            var man    = Manager;
            var helper = Helper();
            if (man == null || helper == null) return null;

            // Try to load an existing library file first.
            try
            {
                var lib = s_GetLib?.Invoke(man, new object[] { helper, k_Path });
                if (lib != null) return lib;
            }
            catch { }

            // File doesn't exist yet -- create it (also writes the .gradients file).
            try { return s_CreateLib?.Invoke(man, new object[] { helper, k_Path }); }
            catch { return null; }
        }

        // -- SaveLibrary ------------------------------------------------------
        static void SaveLibrary(object lib)
        {
            CacheMethods();
            var man    = Manager;
            var helper = Helper();
            if (man == null || helper == null || lib == null) return;
            try { s_SaveLib?.Invoke(man, new object[] { helper, lib, k_Path }); }
            catch { }
        }

        // -- Library method helpers -------------------------------------------
        static readonly Dictionary<string, MethodInfo> s_LibMethods = new Dictionary<string, MethodInfo>();
        static MethodInfo LibMethod(string name)
        {
            if (s_LibType == null) return null;
            if (!s_LibMethods.TryGetValue(name, out var m))
                s_LibMethods[name] = m = s_LibType.GetMethod(name, k_BF);
            return m;
        }

        static T LibCall<T>(object lib, string method, params object[] args)
        {
            if (lib == null) return default;
            try { return (T)LibMethod(method)?.Invoke(lib, args); } catch { return default; }
        }
        static void LibCallVoid(object lib, string method, params object[] args)
        {
            if (lib == null) return;
            try { LibMethod(method)?.Invoke(lib, args); } catch { }
        }

        // -- Public API -------------------------------------------------------
        public static bool IsAvailable =>
            s_LibType != null && s_ManType != null && s_HelperOpen != null && s_SaveType != null;

        public static int Count()
        {
            var lib = GetLibrary();
            return lib == null ? 0 : LibCall<int>(lib, "Count");
        }

        public static string GetName(int i) => LibCall<string>(GetLibrary(), "GetName", i);
        public static Gradient GetAt(int i) => LibCall<Gradient>(GetLibrary(), "GetPreset", i);

        public static bool Add(Gradient g, string name)
        {
            var lib = GetLibrary();
            if (lib == null) return false;
            LibCallVoid(lib, "Add", g, name);
            SaveLibrary(lib);
            return true;
        }

        public static void Remove(int i)
        {
            var lib = GetLibrary();
            if (lib == null) return;
            LibCallVoid(lib, "Remove", i);
            SaveLibrary(lib);
        }
    }

    // -- Gradient editor popup window -----------------------------------------
    public class GradientEditorPopup : EditorWindow
    {
        private Gradient      _gradient;
        private System.Action _onChanged;
        private string[]      _hexFields = System.Array.Empty<string>();
        private Vector2       _scroll;
        private Vector2       _presetScroll;

        // -- Open -------------------------------------------------------------
        public static GradientEditorPopup Open(Rect screenRect, Gradient gradient, System.Action onChanged)
        {
            // Close any existing instance.
            var existing = Resources.FindObjectsOfTypeAll<GradientEditorPopup>();
            foreach (var e in existing) e.Close();

            var win          = CreateInstance<GradientEditorPopup>();
            win.titleContent = new GUIContent("Gradient");
            win._gradient    = gradient;
            win._onChanged   = onChanged;
            win.SyncHexFields();
            win.minSize      = new Vector2(300f, 340f);
            win.position     = new Rect(screenRect.x, screenRect.yMax + 4f, 320f, 420f);
            win.ShowUtility();
            return win;
        }

        // -- Hex sync ---------------------------------------------------------
        private void SyncHexFields()
        {
            var keys = _gradient.colorKeys;
            _hexFields = new string[keys.Length];
            for (int i = 0; i < keys.Length; i++)
                _hexFields[i] = ColorUtility.ToHtmlStringRGB(keys[i].color);
        }

        // -- GUI --------------------------------------------------------------
        private void OnGUI()
        {
            if (_gradient == null) { Close(); return; }

            EditorGUILayout.Space(6);

            // Preview bar.
            var barRect = GUILayoutUtility.GetRect(GUIContent.none, GUIStyle.none,
                GUILayout.Height(36), GUILayout.ExpandWidth(true));
            barRect = new Rect(barRect.x + 6, barRect.y, barRect.width - 12, barRect.height);
            DrawGradientBar(barRect, _gradient);

            EditorGUILayout.Space(6);

            // Mode + Invert on the same row.
            using (new EditorGUILayout.HorizontalScope())
            {
                using (var cc = new EditorGUI.ChangeCheckScope())
                {
                    var mode = (GradientMode)EditorGUILayout.EnumPopup("Mode", _gradient.mode);
                    if (cc.changed) { _gradient.mode = mode; NotifyChanged(); }
                }
                if (GUILayout.Button("Invert", GUILayout.Width(54)))
                {
                    var cKeys = _gradient.colorKeys;
                    for (int i = 0; i < cKeys.Length; i++) cKeys[i].time = 1f - cKeys[i].time;
                    var aKeys = _gradient.alphaKeys;
                    for (int i = 0; i < aKeys.Length; i++) aKeys[i].time = 1f - aKeys[i].time;
                    _gradient.SetKeys(cKeys, aKeys);
                    SyncHexFields();
                    NotifyChanged();
                }
            }

            EditorGUILayout.Space(6);
            _scroll = EditorGUILayout.BeginScrollView(_scroll);

            DrawColorStops();
            EditorGUILayout.Space(8);
            DrawAlphaStops();

            EditorGUILayout.EndScrollView();

            EditorGUILayout.Space(6);
            DrawPresetBar();
            EditorGUILayout.Space(4);
        }

        // -- Color stops -------------------------------------------------------
        private void DrawColorStops()
        {
            EditorGUILayout.LabelField("Color Stops", EditorStyles.boldLabel);
            var keys      = new List<GradientColorKey>(_gradient.colorKeys);
            bool dirty    = false;

            for (int i = 0; i < keys.Count; i++)
            {
                var k = keys[i];
                using (new EditorGUILayout.HorizontalScope())
                {
                    float newT = Mathf.Clamp01(EditorGUILayout.FloatField(k.time, GUILayout.Width(44)));
                    if (!Mathf.Approximately(newT, k.time)) { k.time = newT; dirty = true; }

                    // Color swatch -- RGB only (alpha lives in alpha stops).
                    Color newC = EditorGUILayout.ColorField(GUIContent.none, k.color, true, false, false, GUILayout.Width(38));
                    if (newC != k.color)
                    {
                        k.color = new Color(newC.r, newC.g, newC.b, k.color.a);
                        if (i < _hexFields.Length) _hexFields[i] = ColorUtility.ToHtmlStringRGB(newC);
                        dirty = true;
                    }

                    EditorGUILayout.LabelField("#", GUILayout.Width(10));

                    if (i < _hexFields.Length)
                    {
                        EditorGUI.BeginChangeCheck();
                        _hexFields[i] = EditorGUILayout.TextField(_hexFields[i], GUILayout.Width(56));
                        if (EditorGUI.EndChangeCheck())
                        {
                            string raw = _hexFields[i].TrimStart('#');
                            if ((raw.Length == 6 || raw.Length == 8) &&
                                ColorUtility.TryParseHtmlString("#" + raw, out Color parsed))
                            {
                                k.color = new Color(parsed.r, parsed.g, parsed.b, k.color.a);
                                dirty = true;
                            }
                        }
                    }

                    GUILayout.FlexibleSpace();

                    using (new EditorGUI.DisabledScope(keys.Count <= 2))
                        if (GUILayout.Button("x", GUILayout.Width(22))) { keys.RemoveAt(i); dirty = true; break; }

                    keys[i] = k;
                }
            }

            using (new EditorGUI.DisabledScope(keys.Count >= 8))
                if (GUILayout.Button("+ Color Stop"))
                {
                    float pos = keys.Count > 0 ? Mathf.Min(keys[keys.Count - 1].time + 0.1f, 1f) : 0f;
                    keys.Add(new GradientColorKey(Color.white, pos));
                    dirty = true;
                }

            if (dirty) { _gradient.SetKeys(keys.ToArray(), _gradient.alphaKeys); SyncHexFields(); NotifyChanged(); }
        }

        // -- Alpha stops -------------------------------------------------------
        private void DrawAlphaStops()
        {
            EditorGUILayout.LabelField("Alpha Stops", EditorStyles.boldLabel);
            var keys   = new List<GradientAlphaKey>(_gradient.alphaKeys);
            bool dirty = false;

            for (int i = 0; i < keys.Count; i++)
            {
                var k = keys[i];
                using (new EditorGUILayout.HorizontalScope())
                {
                    float newT = Mathf.Clamp01(EditorGUILayout.FloatField(k.time, GUILayout.Width(44)));
                    if (!Mathf.Approximately(newT, k.time)) { k.time = newT; dirty = true; }

                    EditorGUILayout.LabelField("alpha", GUILayout.Width(14));
                    float newA = EditorGUILayout.Slider(k.alpha, 0f, 1f);
                    if (!Mathf.Approximately(newA, k.alpha)) { k.alpha = newA; dirty = true; }

                    using (new EditorGUI.DisabledScope(keys.Count <= 2))
                        if (GUILayout.Button("x", GUILayout.Width(22))) { keys.RemoveAt(i); dirty = true; break; }

                    keys[i] = k;
                }
            }

            using (new EditorGUI.DisabledScope(keys.Count >= 8))
                if (GUILayout.Button("+ Alpha Stop"))
                {
                    float pos = keys.Count > 0 ? Mathf.Min(keys[keys.Count - 1].time + 0.1f, 1f) : 0f;
                    keys.Add(new GradientAlphaKey(1f, pos));
                    dirty = true;
                }

            if (dirty) { _gradient.SetKeys(_gradient.colorKeys, keys.ToArray()); NotifyChanged(); }
        }

        // -- Preset swatch strip -----------------------------------------------
        private void DrawPresetBar()
        {
            if (!GradientPresetBridge.IsAvailable)
            {
                EditorGUILayout.HelpBox("Gradient preset bridge unavailable.", MessageType.Warning);
                return;
            }

            const float swatchW = 32f;
            const float swatchH = 20f;
            const float gap     = 2f;
            const float stripH  = swatchH + 6f;
            const float plusW   = 24f;

            int   count  = GradientPresetBridge.Count();
            float innerW = count * (swatchW + gap);

            var outerRect = GUILayoutUtility.GetRect(GUIContent.none, GUIStyle.none,
                GUILayout.Height(stripH), GUILayout.ExpandWidth(true));
            outerRect = new Rect(outerRect.x + 4f, outerRect.y, outerRect.width - 8f, stripH);

            var scrollRect = new Rect(outerRect.x, outerRect.y, outerRect.width - plusW - 4f, stripH);
            var viewRect   = new Rect(0f, 0f, Mathf.Max(innerW, scrollRect.width), stripH);

            _presetScroll = GUI.BeginScrollView(scrollRect, _presetScroll, viewRect,
                false, false, GUIStyle.none, GUIStyle.none);

            var evt = Event.current;
            for (int i = 0; i < count; i++)
            {
                var sr = new Rect(i * (swatchW + gap), (stripH - swatchH) * 0.5f, swatchW, swatchH);

                if (evt.type == EventType.MouseDown && sr.Contains(evt.mousePosition))
                {
                    if (evt.button == 0)
                    {
                        var src = GradientPresetBridge.GetAt(i);
                        if (src != null)
                        {
                            _gradient.SetKeys(src.colorKeys, src.alphaKeys);
                            _gradient.mode = src.mode;
                            SyncHexFields();
                            NotifyChanged();
                        }
                        evt.Use();
                    }
                    else if (evt.button == 1)
                    {
                        int captured = i;
                        var menu = new GenericMenu();
                        menu.AddItem(new GUIContent("Delete"), false, () =>
                        {
                            GradientPresetBridge.Remove(captured);
                            Repaint();
                        });
                        menu.ShowAsContext();
                        evt.Use();
                    }
                }

                var preset = GradientPresetBridge.GetAt(i);
                if (preset != null) DrawGradientBar(sr, preset);
            }

            GUI.EndScrollView();

            var plusRect = new Rect(outerRect.xMax - plusW, outerRect.y + (stripH - 20f) * 0.5f, plusW, 20f);
            if (GUI.Button(plusRect, "+"))
            {
                var copy = new Gradient();
                copy.SetKeys(_gradient.colorKeys, _gradient.alphaKeys);
                copy.mode = _gradient.mode;
                GradientPresetBridge.Add(copy, "");
                Repaint();
            }
        }

        // -- Helpers ----------------------------------------------------------
        private void NotifyChanged() { _onChanged?.Invoke(); Repaint(); }

        internal static void DrawGradientBar(Rect r, Gradient g)
        {
            // Checker for transparency.
            const int check = 8;
            var dark  = new Color(0.33f, 0.33f, 0.33f);
            var light = new Color(0.55f, 0.55f, 0.55f);
            for (float cy = r.yMin; cy < r.yMax; cy += check)
            for (float cx = r.xMin; cx < r.xMax; cx += check)
            {
                bool even = ((int)((cx - r.xMin) / check) + (int)((cy - r.yMin) / check)) % 2 == 0;
                EditorGUI.DrawRect(
                    new Rect(cx, cy, Mathf.Min(check, r.xMax - cx), Mathf.Min(check, r.yMax - cy)),
                    even ? dark : light);
            }

            const int slices = 64;
            for (int i = 0; i < slices; i++)
            {
                float t = i / (float)(slices - 1);
                EditorGUI.DrawRect(
                    new Rect(r.x + r.width * i / slices, r.y, r.width / slices + 1f, r.height),
                    g.Evaluate(t));
            }

            var border = new Color(0.18f, 0.18f, 0.18f);
            EditorGUI.DrawRect(new Rect(r.x,         r.y,         r.width, 1f),      border);
            EditorGUI.DrawRect(new Rect(r.x,         r.yMax - 1f, r.width, 1f),      border);
            EditorGUI.DrawRect(new Rect(r.x,         r.y,         1f, r.height),     border);
            EditorGUI.DrawRect(new Rect(r.xMax - 1f, r.y,         1f, r.height),     border);
        }
    }
}
#endif
