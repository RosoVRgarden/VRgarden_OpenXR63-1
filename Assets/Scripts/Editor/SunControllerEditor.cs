using UnityEditor;
using UnityEngine;

/// <summary>Shows the Sun Controller settings plus a live read-out of the sun.</summary>
[CustomEditor(typeof(SunController))]
public class SunControllerEditor : Editor
{
    public override bool RequiresConstantRepaint() =>
        Application.isPlaying && ((SunController)target).animate;

    public override void OnInspectorGUI()
    {
        var sun = (SunController)target;
        serializedObject.Update();

        // Script field, then the Synchronise Clock button, then all settings.
        using (new EditorGUI.DisabledScope(true))
            EditorGUILayout.PropertyField(serializedObject.FindProperty("m_Script"));

        EditorGUILayout.Space(2);
        if (GUILayout.Button(new GUIContent("Synchronise Clock",
                "Sets month, day and time to the current date and time in the chosen city (from this computer's Taiwan clock)."),
                GUILayout.Height(24)))
        {
            Undo.RecordObject(sun, "Sun: synchronise clock");
            sun.UseComputerClock();
            EditorUtility.SetDirty(sun);
            serializedObject.Update();
        }
        EditorGUILayout.Space(2);

        // All settings in order, with the day bar right after Time Of Day
        // and colour-temperature sliders instead of plain number sliders.
        var it = serializedObject.GetIterator();
        bool enter = true;
        while (it.NextVisible(enter))
        {
            enter = false;
            if (it.propertyPath == "m_Script") continue;

            if (it.name == "horizonTemperature")
            {
                DrawKelvinSlider(it, new GUIContent("Horizon Temperature", it.tooltip), 1500f, 6500f);
                continue;
            }
            if (it.name == "middayTemperature")
            {
                DrawKelvinSlider(it, new GUIContent("Midday Temperature", it.tooltip), 3000f, 12000f);
                continue;
            }

            EditorGUILayout.PropertyField(it, true);

            if (it.name == "timeOfDay")
            {
                serializedObject.ApplyModifiedProperties();
                sun.GetSunTimes(out string sunrise, out string noon, out string sunset, out _, out _);
                DrawDayBar(sun, sunrise, noon, sunset);
                serializedObject.Update();
            }
        }
        serializedObject.ApplyModifiedProperties();

        if (Application.isPlaying && GUILayout.Button("Restart animation from start date/time"))
            sun.RestartAnimation();

        var light = sun.GetComponent<Light>();
        if (light != null && light.lightmapBakeType != LightmapBakeType.Realtime)
            EditorGUILayout.HelpBox("This light is set to Mixed/Baked: baked bounce light won't follow the moving sun. " +
                                    "For a moving sun, set the light Mode to Realtime.", MessageType.Info);

        EditorGUILayout.Space(6);
        DrawSunNow(sun);
    }

    static void DrawSunNow(SunController sun)
    {
        var p = sun.place;
        using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
        {
            EditorGUILayout.LabelField("Sun now", EditorStyles.boldLabel);

            string ns = p.latitude >= 0 ? "N" : "S", ew = p.longitude >= 0 ? "E" : "W";
            EditorGUILayout.LabelField("Place", p.name);
            EditorGUILayout.LabelField("Location",
                $"Lat {Mathf.Abs(p.latitude):0.00}°{ns}, Long {Mathf.Abs(p.longitude):0.00}°{ew}");
            EditorGUILayout.LabelField("Time of day", sun.currentDateTime.ToString("HH:mm"));
            EditorGUILayout.LabelField("Height above horizon", $"{sun.elevation:0.0}°" + (sun.elevation < 0 ? "  (night)" : ""));
            EditorGUILayout.LabelField("Compass direction", $"{sun.azimuth:0}° ({Compass(sun.azimuth)})");

            sun.GetSunTimes(out string sunrise, out string noon, out string sunset, out string length, out string note);
            // (sunrise, solar noon and sunset are shown on the 'Sun Over The Day' bar above)
            EditorGUILayout.LabelField("Day length", length);
            if (!string.IsNullOrEmpty(note))
                EditorGUILayout.LabelField(" ", note, EditorStyles.wordWrappedLabel);

            if (sun.animate)
            {
                double periodHours = sun.simulatedPeriod == SunController.Period.OneDay ? 24 : sun.simulatedPeriod == SunController.Period.OneWeek ? 168 : 30 * 24;
                double hoursPerSecond = periodHours / (sun.durationMinutes * 60.0);
                EditorGUILayout.LabelField("Speed", $"1 real second ≈ {hoursPerSecond * 60:0} simulated minutes");
            }
        }
    }

    static string Compass(float az)
    {
        string[] dirs = { "N", "NE", "E", "SE", "S", "SW", "W", "NW" };
        return dirs[Mathf.RoundToInt(((az % 360) + 360) % 360 / 45f) % 8];
    }


    // ------------------------------------------------ day bar

    static readonly int k_DayBarHash = "SunDayBar".GetHashCode();

    static void DrawDayBar(SunController sun, string sunrise, string noon, string sunset)
    {
        Rect row = EditorGUILayout.GetControlRect(false, 22f);
        Rect bar = EditorGUI.PrefixLabel(row, new GUIContent("Sun Over The Day",
            "One day from 0:00 to 24:00, coloured by the sun's height. ↑ sunrise, ☀ solar noon, ↓ sunset. Click or drag to set the time of day."));
        bar.y += 2f; bar.height -= 4f;
        Rect labels = EditorGUILayout.GetControlRect(false, 14f);
        labels.xMin = bar.xMin; labels.xMax = bar.xMax;

        // 1. Gradient: the colour of the sky for every moment of the day.
        if (Event.current.type == EventType.Repaint)
        {
            var date = sun.currentDateTime.Date;
            int samples = Mathf.Clamp((int)(bar.width / 3f), 24, 240);
            float w = bar.width / samples;
            for (int i = 0; i < samples; i++)
            {
                double hour = (i + 0.5) * 24.0 / samples;
                SunController.SolarPosition(sun.place, date.AddHours(hour), out float el, out _);
                EditorGUI.DrawRect(new Rect(bar.x + i * w, bar.y, w + 1f, bar.height), SkyColor(el));
            }

            // hour ticks every 6 h
            for (int h = 6; h < 24; h += 6)
            {
                float x = bar.x + bar.width * h / 24f;
                EditorGUI.DrawRect(new Rect(x, bar.yMax - 4f, 1f, 4f), new Color(1f, 1f, 1f, 0.5f));
            }

            // sunrise / sunset / noon markers
            DrawMarker(bar, sunrise, new Color(1f, 1f, 1f, 0.9f));
            DrawMarker(bar, sunset, new Color(1f, 1f, 1f, 0.9f));
            DrawMarker(bar, noon, new Color(1f, 0.9f, 0.2f, 0.9f));

            // handle = current time of day (like a slider knob)
            float now = (float)sun.currentDateTime.TimeOfDay.TotalHours;
            float hx = bar.x + bar.width * now / 24f;
            EditorGUI.DrawRect(new Rect(hx - 3f, bar.y - 3f, 6f, bar.height + 6f), Color.black);
            EditorGUI.DrawRect(new Rect(hx - 2f, bar.y - 2f, 4f, bar.height + 4f), Color.white);
            EditorGUI.DrawRect(new Rect(bar.x - 1f, bar.y - 1f, bar.width + 2f, 1f), new Color(0f, 0f, 0f, 0.4f));
            EditorGUI.DrawRect(new Rect(bar.x - 1f, bar.yMax, bar.width + 2f, 1f), new Color(0f, 0f, 0f, 0.4f));

            // labels under the markers
            var style = new GUIStyle(EditorStyles.miniLabel) { alignment = TextAnchor.UpperCenter };
            DrawLabel(labels, sunrise, "↑ " + sunrise, style);
            DrawLabel(labels, noon, "☀ " + noon, style);
            DrawLabel(labels, sunset, "↓ " + sunset, style);
        }

        // 2. Drag on the bar to set the time of day.
        int id = GUIUtility.GetControlID(k_DayBarHash, FocusType.Passive, bar);
        EditorGUIUtility.AddCursorRect(bar, MouseCursor.SlideArrow);
        var e = Event.current;
        switch (e.GetTypeForControl(id))
        {
            case EventType.MouseDown:
                if (e.button == 0 && bar.Contains(e.mousePosition))
                {
                    GUIUtility.hotControl = id;
                    SetTimeFromMouse(sun, bar, e.mousePosition.x);
                    e.Use();
                }
                break;
            case EventType.MouseDrag:
                if (GUIUtility.hotControl == id)
                {
                    SetTimeFromMouse(sun, bar, e.mousePosition.x);
                    e.Use();
                }
                break;
            case EventType.MouseUp:
                if (GUIUtility.hotControl == id)
                {
                    GUIUtility.hotControl = 0;
                    e.Use();
                }
                break;
        }
    }

    static void SetTimeFromMouse(SunController sun, Rect bar, float mouseX)
    {
        float hours = Mathf.Clamp01((mouseX - bar.x) / bar.width) * 24f;
        hours = Mathf.Round(hours * 12f) / 12f; // snap to 5 minutes
        Undo.RecordObject(sun, "Sun: time of day");
        sun.timeOfDay = Mathf.Min(hours, 23.999f);
        sun.RestartAnimation();
        sun.Apply();
        EditorUtility.SetDirty(sun);
    }

    static bool TryHours(string hhmm, out float hours)
    {
        hours = 0f;
        if (string.IsNullOrEmpty(hhmm) || hhmm.Length < 5 || hhmm[2] != ':') return false;
        if (!int.TryParse(hhmm.Substring(0, 2), out int h) || !int.TryParse(hhmm.Substring(3, 2), out int m)) return false;
        hours = h + m / 60f;
        return true;
    }

    static void DrawMarker(Rect bar, string hhmm, Color color)
    {
        if (!TryHours(hhmm, out float h)) return;
        float x = bar.x + bar.width * h / 24f;
        EditorGUI.DrawRect(new Rect(x - 1f, bar.y, 2f, bar.height), color);
    }

    static void DrawLabel(Rect row, string hhmm, string text, GUIStyle style)
    {
        if (!TryHours(hhmm, out float h)) return;
        float x = row.x + row.width * h / 24f;
        var r = new Rect(x - 32f, row.y, 64f, row.height);
        if (r.x < row.x) r.x = row.x;
        if (r.xMax > row.xMax) r.x = row.xMax - r.width;
        GUI.Label(r, text, style);
    }

    static Color SkyColor(float el)
    {
        var night = new Color(0.06f, 0.08f, 0.18f);
        var twilight = new Color(0.30f, 0.22f, 0.45f);
        var dawn = new Color(0.98f, 0.55f, 0.25f);
        var low = new Color(1.00f, 0.85f, 0.55f);
        var day = new Color(0.55f, 0.78f, 1.00f);
        if (el < -12f) return night;
        if (el < -6f) return Color.Lerp(night, twilight, Mathf.InverseLerp(-12f, -6f, el));
        if (el < 0f) return Color.Lerp(twilight, dawn, Mathf.InverseLerp(-6f, 0f, el));
        if (el < 10f) return Color.Lerp(dawn, low, Mathf.InverseLerp(0f, 10f, el));
        return Color.Lerp(low, day, Mathf.InverseLerp(10f, 40f, el));
    }


    // ------------------------------------------------ colour-temperature slider
    // Looks like the Temperature slider on a Light: a colour track, a handle and a small number field.

    static readonly int k_KelvinHash = "SunKelvinSlider".GetHashCode();

    static void DrawKelvinSlider(SerializedProperty prop, GUIContent label, float min, float max)
    {
        Rect row = EditorGUILayout.GetControlRect(false, 18f);
        Rect content = EditorGUI.PrefixLabel(row, label);
        Rect field = new Rect(content.xMax - 55f, content.y, 55f, content.height);
        Rect track = new Rect(content.x, content.y + 3f, content.width - 61f, content.height - 6f);

        float value = prop.floatValue;
        if (Event.current.type == EventType.Repaint)
        {
            int samples = Mathf.Clamp((int)(track.width / 3f), 16, 160);
            float w = track.width / samples;
            for (int i = 0; i < samples; i++)
            {
                float k = Mathf.Lerp(min, max, (i + 0.5f) / samples);
                EditorGUI.DrawRect(new Rect(track.x + i * w, track.y, w + 1f, track.height), KelvinColor(k));
            }
            float hx = track.x + track.width * Mathf.InverseLerp(min, max, value);
            EditorGUI.DrawRect(new Rect(hx - 3f, track.y - 3f, 6f, track.height + 6f), Color.black);
            EditorGUI.DrawRect(new Rect(hx - 2f, track.y - 2f, 4f, track.height + 4f), Color.white);
        }

        int id = GUIUtility.GetControlID(k_KelvinHash, FocusType.Passive, track);
        EditorGUIUtility.AddCursorRect(track, MouseCursor.SlideArrow);
        var e = Event.current;
        switch (e.GetTypeForControl(id))
        {
            case EventType.MouseDown:
                if (e.button == 0 && track.Contains(e.mousePosition))
                {
                    GUIUtility.hotControl = id;
                    prop.floatValue = KelvinAt(track, e.mousePosition.x, min, max);
                    e.Use();
                }
                break;
            case EventType.MouseDrag:
                if (GUIUtility.hotControl == id)
                {
                    prop.floatValue = KelvinAt(track, e.mousePosition.x, min, max);
                    e.Use();
                }
                break;
            case EventType.MouseUp:
                if (GUIUtility.hotControl == id) { GUIUtility.hotControl = 0; e.Use(); }
                break;
        }

        EditorGUI.BeginChangeCheck();
        float typed = EditorGUI.DelayedFloatField(field, prop.floatValue);
        if (EditorGUI.EndChangeCheck())
            prop.floatValue = Mathf.Clamp(typed, min, max);
    }

    static float KelvinAt(Rect track, float mouseX, float min, float max) =>
        Mathf.Round(Mathf.Lerp(min, max, Mathf.Clamp01((mouseX - track.x) / track.width)) / 50f) * 50f;

    static Color KelvinColor(float kelvin)
    {
        Color c = Mathf.CorrelatedColorTemperatureToRGB(kelvin);
        float m = Mathf.Max(c.r, Mathf.Max(c.g, c.b));
        if (m > 0f) c /= m;
        c.a = 1f;
        return c.gamma; // linear -> display colour, like the Light's Temperature slider
    }
}
