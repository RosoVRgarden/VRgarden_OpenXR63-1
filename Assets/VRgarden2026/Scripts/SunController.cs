using System;
using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>
/// Places the Directional Light where the real sun would be, for a chosen city,
/// date and time of day (local standard time, no daylight saving).
/// In Play mode it can animate the sun: e.g. 1 real minute = 1 simulated day.
/// Put this on the Directional Light. Set "North Offset" so that North matches
/// your site (a gizmo arrow shows North when the light is selected).
/// </summary>
[ExecuteAlways]
[RequireComponent(typeof(Light))]
[AddComponentMenu("VR Helpers/Sun Controller")]
public class SunController : MonoBehaviour
{
    public enum City { Taichung, Taipei, Kaohsiung, Tokyo, Sapporo, London, Antarctica }
    public enum Period
    {
        [InspectorName("3 hours")] Hours3,
        [InspectorName("6 hours")] Hours6,
        [InspectorName("12 hours")] Hours12,
        [InspectorName("24 hours")] Hours24,
    }

    public struct Place
    {
        public string name;
        public float latitude, longitude, utcOffset;
        public Place(string name, float lat, float lon, float utc) { this.name = name; latitude = lat; longitude = lon; utcOffset = utc; }
    }

    // Same order as the City menu: the menu's number picks the line here.
    static readonly Place[] k_Places =
    {
        new Place("Taichung", 24.148f, 120.674f, 8f),
        new Place("Taipei", 25.033f, 121.565f, 8f),
        new Place("Kaohsiung", 22.627f, 120.301f, 8f),
        new Place("Tokyo", 35.676f, 139.650f, 9f),
        new Place("Sapporo", 43.062f, 141.354f, 9f),
        new Place("London", 51.507f, -0.128f, 0f),
        new Place("Antarctica (McMurdo Station)", -77.846f, 166.676f, 12f),
    };

    [Header("Location")]
    public City city = City.Taichung;
    [Tooltip("Direction of geographic North in your scene, in degrees clockwise from the scene's +Z axis (seen from above). Select the light to see the North arrow in the Scene view.")]
    [Range(0f, 360f)] public float northOffset = 0f;
    [Tooltip("Hour of the day in the chosen city, e.g. 14.5 = 14:30. When animating, this is the start time.")]
    [Range(0f, 24f)] public float timeOfDay = 12f;

    // The date is set by the Synchronise Clock button (hidden in the Inspector).
    [HideInInspector, Range(1, 12)] public int month = 6;
    [HideInInspector, Range(1, 31)] public int day = 21;

    [Header("Animation (Play mode)")]
    [Tooltip("Move the sun over time when you press Play.")]
    public bool animate = false;
    [Tooltip("How many real minutes the simulated period takes.")]
    [Range(1f, 5f)] public float durationMinutes = 1f;
    [Tooltip("How much simulated time passes during that duration.")]
    public Period simulatedPeriod = Period.Hours24;
    [Tooltip("Start again at the beginning when the period ends.")]
    public bool loop = true;
    [Tooltip("VR button that starts the sun animation in Play mode; press again to pause. Default: X on the left Quest controller.")]
    public InputActionProperty startButton = new InputActionProperty(new InputAction("Start Sun", InputActionType.Button, "<XRController>{LeftHand}/{PrimaryButton}"));
    [Tooltip("While the sun is animating, show the simulated time at the top right of the headset view (hidden when the animation is off).")]
    public bool showTimeInHeadset = true;

    [Header("Light")]
    [Tooltip("Fade the light out when the sun is below the horizon (otherwise it would light the scene from below).")]
    public bool dimAtNight = true;
    [Tooltip("Light intensity when the sun is well above the horizon.")]
    [Min(0f)] public float daylightIntensity = 2f;

    [Header("Sunrise & sunset colours")]
    [Tooltip("Make the light orange near the horizon and white when the sun is high (uses the light's colour temperature).")]
    public bool warmColoursNearHorizon = true;
    [Tooltip("Colour temperature when the sun is at or below the horizon (about 2000 K = deep orange).")]
    [Range(1500f, 6500f)] public float horizonTemperature = 2000f;
    [Tooltip("Colour temperature when the sun is high (30° and above). Real midday sun is about 5500-6500 K.")]
    [Range(3000f, 12000f)] public float middayTemperature = 6000f;

    [Header("Night (Play mode only)")]
    [Tooltip("In Play mode, dim the sky and the ambient light at night. Your skybox material and scene settings are not changed on disk.")]
    public bool darkerNights = true;
    [Tooltip("Ambient (sky) light at night, compared with daytime.")]
    [Range(0f, 1f)] public float nightAmbient = 0.15f;
    [Tooltip("Skybox brightness at night, compared with daytime.")]
    [Range(0f, 1f)] public float nightSkyBrightness = 0.08f;
    [Tooltip("Colour the sky is tinted towards at night.")]
    public Color nightSkyTint = new Color(0.35f, 0.45f, 0.75f);

    // ---- read-only results (shown by the custom Inspector)
    public DateTime currentDateTime { get; private set; }
    public float elevation { get; private set; }   // degrees above the horizon
    public float azimuth { get; private set; }     // degrees clockwise from North
    public Place place => k_Places[(int)city];

    const int k_Year = 2026; // non-leap year, only used for calendar maths
    double m_ElapsedHours;
    TextMesh m_TimeLabel;
    Light m_Light;

    // Night: values captured when Play starts, restored when this component is disabled.
    bool m_NightCaptured;
    float m_DayAmbient, m_DayReflection, m_DayExposure = 1f;
    Color m_DayTint = Color.gray;
    Material m_OriginalSkybox, m_SkyboxInstance;

    void Reset()
    {
        var l = GetComponent<Light>();
        if (l != null) daylightIntensity = l.intensity;
    }

    void OnEnable()
    {
        if (Application.isPlaying && startButton.reference == null) startButton.action?.Enable();
        m_Light = GetComponent<Light>();
        m_ElapsedHours = 0;
        if (Application.isPlaying) CaptureNight();
        Apply();
    }

    void OnDisable()
    {
        if (Application.isPlaying && startButton.reference == null) startButton.action?.Disable();
        if (m_TimeLabel != null) Destroy(m_TimeLabel.gameObject);
        RestoreNight();
    }

    void CaptureNight()
    {
        if (m_NightCaptured) return;
        m_DayAmbient = RenderSettings.ambientIntensity;
        m_DayReflection = RenderSettings.reflectionIntensity;
        m_OriginalSkybox = RenderSettings.skybox;
        if (m_OriginalSkybox != null)
        {
            // Work on a copy so the skybox material asset is never modified.
            m_SkyboxInstance = new Material(m_OriginalSkybox) { name = m_OriginalSkybox.name + " (sun controller)" };
            if (m_SkyboxInstance.HasProperty("_Exposure")) m_DayExposure = m_SkyboxInstance.GetFloat("_Exposure");
            if (m_SkyboxInstance.HasProperty("_Tint")) m_DayTint = m_SkyboxInstance.GetColor("_Tint");
            RenderSettings.skybox = m_SkyboxInstance;
        }
        m_NightCaptured = true;
    }

    void RestoreNight()
    {
        if (!m_NightCaptured) return;
        RenderSettings.ambientIntensity = m_DayAmbient;
        RenderSettings.reflectionIntensity = m_DayReflection;
        if (m_OriginalSkybox != null) RenderSettings.skybox = m_OriginalSkybox;
        if (m_SkyboxInstance != null) Destroy(m_SkyboxInstance);
        m_SkyboxInstance = null;
        m_NightCaptured = false;
    }

    void OnValidate()
    {
        day = Mathf.Clamp(day, 1, DateTime.DaysInMonth(k_Year, month));
        m_Light = GetComponent<Light>();
        Apply();
    }

    void Update()
    {
        var button = startButton.action;
        if (Application.isPlaying && button != null && button.enabled && button.WasPressedThisFrame()) ToggleAnimation();

        if (Application.isPlaying && animate)
        {
            double span = SpanHours();
            m_ElapsedHours += Time.deltaTime / (durationMinutes * 60.0) * span;
            if (m_ElapsedHours >= span)
            {
                if (loop) m_ElapsedHours %= span;
                else { m_ElapsedHours = span; animate = false; }
            }
        }
        Apply();
        UpdateTimeLabel();
    }

    /// <summary>Simulated time in the headset (just "14:30"), only while the sun is animating.</summary>
    void UpdateTimeLabel()
    {
        if (!Application.isPlaying) return;
        bool show = showTimeInHeadset && animate;
        if (show && m_TimeLabel == null) CreateTimeLabel();
        if (m_TimeLabel == null) return;
        if (m_TimeLabel.gameObject.activeSelf != show) m_TimeLabel.gameObject.SetActive(show);
        if (show) m_TimeLabel.text = currentDateTime.ToString("HH:mm");
    }

    void CreateTimeLabel()
    {
        var cam = Camera.main;
        if (cam == null) return;
        var go = new GameObject("Sun Time (headset)");
        go.transform.SetParent(cam.transform, false);
        go.transform.localPosition = new Vector3(0.3f, 0.2f, 0.9f);   // top right of the view, about 18° right and 12° up
        go.transform.localRotation = Quaternion.identity;
        m_TimeLabel = go.AddComponent<TextMesh>();
        m_TimeLabel.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        go.GetComponent<MeshRenderer>().sharedMaterial = m_TimeLabel.font.material;
        m_TimeLabel.fontSize = 64;
        m_TimeLabel.characterSize = 0.006f;
        m_TimeLabel.anchor = TextAnchor.MiddleRight;
        m_TimeLabel.alignment = TextAlignment.Center;
        m_TimeLabel.color = new Color(1f, 1f, 1f, 0.85f);
    }

    /// <summary>Starts the sun animation, or pauses it if it is running. After a period that doesn't loop, it starts again from the beginning.</summary>
    public void ToggleAnimation()
    {
        if (!animate && m_ElapsedHours >= SpanHours()) m_ElapsedHours = 0;
        animate = !animate;
    }




    /// <summary>
    /// Use the computer's current date and time exactly as its clock shows it
    /// (the lab computers are set to Taiwan time). No time-zone conversion.
    /// </summary>
    /// <summary>
    /// Use the computer's current date and time. The computer is in Taiwan (UTC+8),
    /// so the time is shifted to the chosen city's time zone (e.g. London = 8 hours earlier).
    /// </summary>
    public void UseComputerClock()
    {
        const float computerUtcOffset = 8f; // Taiwan
        DateTime now = DateTime.Now.AddHours(place.utcOffset - computerUtcOffset);
        month = now.Month;
        day = Mathf.Min(now.Day, DateTime.DaysInMonth(k_Year, now.Month)); // 29 Feb -> 28 Feb
        timeOfDay = (float)now.TimeOfDay.TotalHours;
        m_ElapsedHours = 0;
        Apply();
    }

    /// <summary>Restart the animation from the chosen date and time.</summary>
    public void RestartAnimation() => m_ElapsedHours = 0;

    public double SpanHours()
    {
        switch (simulatedPeriod)
        {
            case Period.Hours3: return 3;
            case Period.Hours6: return 6;
            case Period.Hours12: return 12;
            default: return 24;
        }
    }

    DateTime StartDateTime() =>
        new DateTime(k_Year, month, Mathf.Clamp(day, 1, DateTime.DaysInMonth(k_Year, month))).AddHours(Mathf.Clamp(timeOfDay, 0f, 23.999f));

    public void Apply()
    {
        currentDateTime = StartDateTime().AddHours(Application.isPlaying ? m_ElapsedHours : 0);
        SolarPosition(place, currentDateTime, out float el, out float az);
        elevation = el;
        azimuth = az;

        // A directional light shines along its forward axis: point it from the sun towards the ground.
        transform.rotation = Quaternion.Euler(el, az + northOffset + 180f, 0f);

        if (m_Light == null) m_Light = GetComponent<Light>();
        if (dimAtNight && m_Light != null)
            m_Light.intensity = daylightIntensity * Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(-2f, 6f, el));

        // 1. Warm light near the horizon, white light when the sun is high.
        if (warmColoursNearHorizon && m_Light != null)
        {
            m_Light.useColorTemperature = true;
            float high = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0f, 30f, el));
            m_Light.colorTemperature = Mathf.Lerp(horizonTemperature, middayTemperature, high);
        }

        // 2. Darker sky and ambient light at night (Play mode only; twilight from -12° to +4°).
        if (Application.isPlaying)
        {
            if (darkerNights)
            {
                CaptureNight();
                float day = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(-12f, 4f, el));
                RenderSettings.ambientIntensity = m_DayAmbient * Mathf.Lerp(nightAmbient, 1f, day);
                RenderSettings.reflectionIntensity = m_DayReflection * Mathf.Lerp(nightAmbient, 1f, day);
                if (m_SkyboxInstance != null)
                {
                    if (m_SkyboxInstance.HasProperty("_Exposure"))
                        m_SkyboxInstance.SetFloat("_Exposure", m_DayExposure * Mathf.Lerp(nightSkyBrightness, 1f, day));
                    if (m_SkyboxInstance.HasProperty("_Tint"))
                        m_SkyboxInstance.SetColor("_Tint", Color.Lerp(nightSkyTint * m_DayTint, m_DayTint, day));
                }
            }
            else RestoreNight();
        }
    }

    // ------------------------------------------------------------- solar maths
    // NOAA solar position equations (accurate to well under a degree).

    static void SolarTerms(int dayOfYear, double hour, out double eqTimeMinutes, out double declination)
    {
        double g = 2.0 * Math.PI / 365.0 * (dayOfYear - 1 + (hour - 12.0) / 24.0);
        eqTimeMinutes = 229.18 * (0.000075 + 0.001868 * Math.Cos(g) - 0.032077 * Math.Sin(g)
                                  - 0.014615 * Math.Cos(2 * g) - 0.040849 * Math.Sin(2 * g));
        declination = 0.006918 - 0.399912 * Math.Cos(g) + 0.070257 * Math.Sin(g)
                      - 0.006758 * Math.Cos(2 * g) + 0.000907 * Math.Sin(2 * g)
                      - 0.002697 * Math.Cos(3 * g) + 0.00148 * Math.Sin(3 * g);
    }

    public static void SolarPosition(Place p, DateTime local, out float elevationDeg, out float azimuthDeg)
    {
        double hour = local.TimeOfDay.TotalHours;
        SolarTerms(local.DayOfYear, hour, out double eqTime, out double decl);

        double trueSolarMinutes = hour * 60.0 + eqTime + 4.0 * p.longitude - 60.0 * p.utcOffset;
        double hourAngle = (trueSolarMinutes / 4.0 - 180.0) * Mathf.Deg2Rad;
        double lat = p.latitude * Mathf.Deg2Rad;

        double cosZenith = Math.Sin(lat) * Math.Sin(decl) + Math.Cos(lat) * Math.Cos(decl) * Math.Cos(hourAngle);
        cosZenith = Math.Max(-1.0, Math.Min(1.0, cosZenith));
        elevationDeg = (float)(90.0 - Math.Acos(cosZenith) * Mathf.Rad2Deg);

        double az = Math.Atan2(Math.Sin(hourAngle), Math.Cos(hourAngle) * Math.Sin(lat) - Math.Tan(decl) * Math.Cos(lat)) * Mathf.Rad2Deg + 180.0;
        azimuthDeg = (float)((az % 360.0 + 360.0) % 360.0);
    }

    /// <summary>Sunrise / sunset for the current date at the chosen city, as readable text.</summary>
    /// <summary>
    /// Sunrise, solar noon and sunset for the current date at the chosen city (local standard time).
    /// Returns false on days without sunrise/sunset (midnight sun or polar night); 'note' then explains.
    /// </summary>
    public bool GetSunTimes(out string sunrise, out string solarNoon, out string sunset, out string dayLength, out string note)
    {
        var date = currentDateTime.Date;
        SolarTerms(date.DayOfYear, 12.0, out double eqTime, out double decl);
        double lat = place.latitude * Mathf.Deg2Rad;
        double noon = 12.0 - (eqTime + 4.0 * place.longitude - 60.0 * place.utcOffset) / 60.0;
        double cosH = (Math.Sin(-0.833 * Mathf.Deg2Rad) - Math.Sin(lat) * Math.Sin(decl)) / (Math.Cos(lat) * Math.Cos(decl));

        solarNoon = Hm(noon);
        if (cosH < -1 || cosH > 1)
        {
            sunrise = sunset = "-";
            dayLength = cosH < -1 ? "24 h" : "0 h";
            note = cosH < -1 ? "Midnight sun: the sun does not set today" : "Polar night: the sun does not rise today";
            return false;
        }

        double h = Math.Acos(cosH) * Mathf.Rad2Deg / 15.0;
        sunrise = Hm(noon - h);
        sunset = Hm(noon + h);
        dayLength = Hm(2 * h).Replace(":", " h ") + " min";
        note = null;
        return true;
    }

    static string Hm(double hours)
    {
        hours = (hours % 24 + 24) % 24;
        int hh = (int)hours, mm = (int)Math.Round((hours - hh) * 60);
        if (mm == 60) { hh = (hh + 1) % 24; mm = 0; }
        return $"{hh:00}:{mm:00}";
    }

#if UNITY_EDITOR
    void OnDrawGizmosSelected()
    {
        // Compass at the scene origin: North arrow and the direction of the sun.
        Vector3 o = new Vector3(0f, 0.05f, 0f);
        Vector3 north = Quaternion.Euler(0f, northOffset, 0f) * Vector3.forward;
        Vector3 east = Quaternion.Euler(0f, northOffset + 90f, 0f) * Vector3.forward;
        Gizmos.color = Color.red;
        Gizmos.DrawLine(o, o + north * 3f);
        Gizmos.DrawLine(o + north * 3f, o + north * 2.6f + east * 0.2f);
        Gizmos.DrawLine(o + north * 3f, o + north * 2.6f - east * 0.2f);
        Gizmos.color = Color.white;
        Gizmos.DrawLine(o - north, o + north * 0f);
        Gizmos.DrawLine(o - east, o + east);
        UnityEditor.Handles.Label(o + north * 3.3f, "N");
        UnityEditor.Handles.Label(o + east * 1.2f, "E");
        UnityEditor.Handles.Label(o - east * 1.2f, "W");
        UnityEditor.Handles.Label(o - north * 1.2f, "S");

        Gizmos.color = elevation > 0 ? Color.yellow : new Color(0.4f, 0.4f, 0.8f);
        Gizmos.DrawLine(o, o - transform.forward * 4f);
        UnityEditor.Handles.Label(o - transform.forward * 4.3f, elevation > 0 ? "Sun" : "Sun (below horizon)");
    }
#endif
}
