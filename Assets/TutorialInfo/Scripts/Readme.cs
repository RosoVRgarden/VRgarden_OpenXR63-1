using System;
using UnityEngine;

public class Readme : ScriptableObject
{
    public Texture2D icon;
    public string title;
    public Section[] sections;
    public bool loadedLayout;

    [Serializable]
    public class Section
    {
        public string heading;
        [TextArea(1, 6)] public string text;
        public string linkText;
        [Tooltip("A web address, or a scene path such as Assets/_VRgarden2026.unity")]
        public string url;
    }
}
