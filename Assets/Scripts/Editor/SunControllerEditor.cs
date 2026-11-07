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
        var p = sun.place;

        DrawNowButtons(sun);
        EditorGUILayout.Space(4);
        DrawDefaultInspector();
        EditorGUILayout.Space(6);

        using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
        {
            EditorGUILayout.LabelField("Sun now", EditorStyles.boldLabel);
            string ns = p.latitude >= 0 ? "N" : "S", ew = p.longitude >= 0 ? "E" : "W";
            EditorGUILayout.LabelField("Place", $"{p.name}  ({Mathf.Abs(p.latitude):0.00}°{ns}, {Mathf.Abs(p.longitude):0.00}°{ew}, UTC{(p.utcOffset >= 0 ? "+" : "")}{p.utcOffset:0})");
            EditorGUILayout.LabelField("Date & time", sun.currentDateTime.ToString("d MMMM, HH:mm"));
            EditorGUILayout.LabelField("Height above horizon", $"{sun.elevation:0.0}°" + (sun.elevation < 0 ? "  (night)" : ""));
            EditorGUILayout.LabelField("Compass direction", $"{sun.azimuth:0}° ({Compass(sun.azimuth)})");
            string times = sun.SunTimesText(out string length);
            EditorGUILayout.LabelField("Sun times", times, EditorStyles.wordWrappedLabel);
            EditorGUILayout.LabelField("Day length", length);

            if (sun.animate)
            {
                double periodHours = sun.simulatedPeriod == SunController.Period.OneDay ? 24 : sun.simulatedPeriod == SunController.Period.OneWeek ? 168 : 30 * 24;
                double hoursPerSecond = periodHours / (sun.durationMinutes * 60.0);
                EditorGUILayout.LabelField("Speed", $"1 real second ≈ {hoursPerSecond * 60:0} simulated minutes");
            }
        }

        if (Application.isPlaying && GUILayout.Button("Restart animation from start date/time"))
            sun.RestartAnimation();

        var light = sun.GetComponent<Light>();
        if (light != null && light.lightmapBakeType != LightmapBakeType.Realtime)
            EditorGUILayout.HelpBox("This light is set to Mixed/Baked: baked bounce light won't follow the moving sun. " +
                                    "For a moving sun, set the light Mode to Realtime.", MessageType.Info);
    }

    static string Compass(float az)
    {
        string[] dirs = { "N", "NE", "E", "SE", "S", "SW", "W", "NW" };
        return dirs[Mathf.RoundToInt(((az % 360) + 360) % 360 / 45f) % 8];
    }


    // ------------------------------------------------ "now" button

    void DrawNowButtons(SunController sun)
    {
        if (GUILayout.Button(new GUIContent("Use computer clock (now)",
                "Sets month, day and time to the current date and time in the chosen city (from this computer's Taiwan clock)."),
                GUILayout.Height(24)))
        {
            Undo.RecordObject(sun, "Sun: use computer clock");
            sun.UseComputerClock();
            EditorUtility.SetDirty(sun);
        }
    }




}
