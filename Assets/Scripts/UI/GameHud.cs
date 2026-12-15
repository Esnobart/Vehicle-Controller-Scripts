using UnityEngine;
using UnityEngine.InputSystem;

// Drawn only by the active player or the occupied vehicle, during Repaint.
internal static class GameHud
{
    internal struct Instruments
    {
        public string Mode, Speed, Gear, GearCaption, Rpm, Power, Torque, Throttle;
        public bool Abs, AbsActive, Tcs, TcsActive, Esp, EspActive, AssistsOff, Handbrake, FuelCut;
    }

    private static readonly Color Back = new Color32(12, 17, 24, 221);
    internal static readonly Color Ink = new Color32(246, 249, 252, 255);
    internal static readonly Color Muted = new Color32(177, 192, 205, 255);
    internal static readonly Color Mint = new Color32(108, 239, 203, 255);
    internal static readonly Color Amber = new Color32(255, 195, 94, 255);
    private static readonly Color Red = new Color32(255, 104, 95, 255);
    private static readonly Color Line = new Color32(206, 225, 244, 40);
    private static readonly Color KeyFill = new Color32(166, 191, 217, 42);
    private const float Margin = 22f, DashWidth = 360f, DashHeight = 216f;
    private static bool hidden;
    private static GUIStyle label;
    private static readonly GUIContent Content = new GUIContent();

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void Reset()
    {
        hidden = false;
        label = null;
    }

	// Toggle the visibility of the HUD when the H key is pressed.
	internal static void ReadHintToggle()
    {
        if (Keyboard.current != null && Keyboard.current.hKey.wasPressedThisFrame)
            hidden = !hidden;
    }

    // On narrow displays stack the two panels instead of reducing both to half width.
    private static float Scale
    {
        get
        {
            float preferred = Mathf.Clamp(Screen.height / 960f, .85f, 2.5f);
            float fit = Mathf.Max(Mathf.Min(Screen.width / 812f, Screen.height / 505f),
                Mathf.Min(Screen.width / 430f, Screen.height / 800f));
            return Mathf.Min(preferred, fit);
        }
    }

	// A simple panel for visualizing instructions.
	internal readonly struct Panel
    {
        private readonly float x, y, scale;
        public Panel(float left, float top, float width, float height, float zoom, bool background = true)
        {
            x = left;
            y = top;
            scale = zoom;
            if (background) Box(0, 0, width, height, Back, 16);
        }

        private Rect Area(float left, float top, float width, float height) =>
            new Rect(Mathf.Round(x + left * scale), Mathf.Round(y + top * scale),
                Mathf.Round(width * scale), Mathf.Max(1, Mathf.Round(height * scale)));

        public void Box(float left, float top, float width, float height, Color color, float radius = 0f)
        {
            GUI.DrawTexture(Area(left, top, width, height), Texture2D.whiteTexture,
                ScaleMode.StretchToFill, true, 0, color, 0, radius * scale);
        }

        public void Text(float left, float top, float width, float height, string text,
            int size, Color color, bool bold = false, TextAnchor align = TextAnchor.MiddleLeft)
        {
            label ??= new GUIStyle { clipping = TextClipping.Clip, richText = false };
            label.fontSize = Mathf.Max(1, Mathf.RoundToInt(size * scale));
            label.fontStyle = bold ? FontStyle.Bold : FontStyle.Normal;
            label.alignment = align;
            label.normal.textColor = color;
            Content.text = text;
            label.Draw(Area(left, top, width, height), Content, false, false, false, false);
        }

        public void Header(string title, float width)
        {
            Text(18, 12, width - 97, 28, title, 14, Ink, true);
            Text(width - 85, 12, 67, 28, "H   Hide", 13, Muted, false, TextAnchor.MiddleRight);
        }

        public void Hint(float top, string key, string action)
        {
            Box(18, top + 2, 81, 21, KeyFill, 5);
            Text(18, top, 81, 25, key, 13, Ink, true, TextAnchor.MiddleCenter);
            Text(113, top, 192, 25, action, 15, Ink);
        }
    }

	// Shows the on-foot controls.
	internal static void OnFoot()
    {
        if (hidden) return;

        float s = Scale;
        bool locked = Cursor.lockState == CursorLockMode.Locked;
        var p = new Panel(Margin * s, Margin * s, 278, locked ? 163 : 189, s);
        p.Header("ON FOOT", 278);
        p.Hint(44, "E", "Enter vehicle");
        p.Hint(70, "Space", "Climb at a ledge");
        p.Hint(96, "Backspace", "Return to start");
        p.Hint(122, "Esc", "Pause");

        if (!locked) p.Hint(148, "LMB", "Lock cursor");
    }

	// Shows the driving controls.
	internal static void Driving(bool automatic, bool assists, string partialGas)
    {
        if (hidden) return;

        float s = Scale;
        int side = assists ? 386 : 362;
        var p = new Panel(Margin * s, Margin * s, side, side + 72, s);
        p.Header("DRIVING CONTROLS", side);
        p.Hint(42, "W / S", "Throttle / brake");
        p.Hint(66, "A / D", "Steer left / right");
        p.Hint(90, "Shift + W", partialGas);
        p.Hint(114, "Space", "Handbrake");
        p.Box(18, 144, side - 36, 1, Line);
        p.Hint(150, automatic ? "X" : "Z / X", automatic ? "Select forward gear" : "Shift down / up");
        p.Hint(174, "Ctrl", "Hold clutch pedal");
        p.Hint(198, "N", "Neutral");
        p.Hint(222, "R", "Reverse / forward");
        p.Text(18, 247, side - 36, 20, "Stop and release W to switch direction.", 13, Muted);
        p.Box(18, 272, side - 36, 1, Line);

        if (assists) p.Hint(277, "V", "Normal / Sport / Off");

        int row = assists ? 301 : 277;
        p.Hint(row, "F3", "Detailed telemetry");
        p.Hint(row + 24, "T", "Vehicle setup");
        p.Hint(row + 48, "F4", "Wheel forces");
        p.Hint(row + 72, "Backspace", "Recover vehicle");
        p.Hint(row + 96, "Esc", "Pause");
        p.Hint(row + 120, "E", "Exit when stopped");
    }

	// Shows the driving dashboard.
	internal static void Dashboard(in Instruments d, float rpmFraction, string warning)
    {
        float s = Scale;
        float left = Screen.width - (Margin + DashWidth) * s;
        float top = Screen.height - (Margin + DashHeight) * s;
        var p = new Panel(left, top, DashWidth, DashHeight, s);
        p.Text(18, 10, 195, 24, d.Mode, 14, Mint, true);

        if (d.Handbrake)
            p.Text(219, 10, 123, 24, "HANDBRAKE", 13, Red, true, TextAnchor.MiddleRight);
        else
        {
            if (d.Abs) Lamp(p, 226, "ABS", d.AbsActive, false);
            if (d.Tcs) Lamp(p, 268, "TCS", d.TcsActive, d.AssistsOff);
            if (d.Esp) Lamp(p, 310, "ESP", d.EspActive, d.AssistsOff);
        }

        p.Box(18, 39, 324, 1, Line);
        p.Text(10, 40, 121, 77, d.Speed, 64, Ink, true, TextAnchor.MiddleRight);
        p.Text(139, 77, 49, 27, "km/h", 16, Muted, true);
        p.Box(192, 50, 58, 60, KeyFill, 10);
        p.Text(192, 51, 58, 39, d.Gear, 34, Mint, true, TextAnchor.MiddleCenter);
        p.Text(192, 88, 58, 18, d.GearCaption, 11, Muted, true, TextAnchor.MiddleCenter);
        Color revColor = d.FuelCut || rpmFraction >= .93f ? Red : rpmFraction >= .8f ? Amber : Ink;
        p.Text(254, 54, 88, 34, d.Rpm, 26, revColor, true, TextAnchor.MiddleRight);
        p.Text(254, 86, 88, 20, "RPM", 12, Muted, true, TextAnchor.MiddleRight);

        const int count = 30;
        int lit = Mathf.RoundToInt(Mathf.Clamp01(rpmFraction) * count);

        for (int i = 0; i < count; i++)
        {
            Color color = i >= 28 ? Red : i >= 24 ? Amber : Mint;
            if (i >= lit) color.a = i >= 24 ? .32f : .15f;
            p.Box(18 + i * 10.9f, 121, 8, 10, color, 2);
        }

        Metric(p, 18, "POWER   kW", d.Power);
        Metric(p, 132, "TORQUE   Nm", d.Torque);
        Metric(p, 247, "THROTTLE", d.Throttle);

        if (string.IsNullOrEmpty(warning)) return;

        var note = new Panel(left, top - 57 * s, DashWidth, 48, s);
        note.Text(8, 0, 344, 48, warning, 13, Amber, true, TextAnchor.MiddleCenter);
    }

	// Draws a lamp with a label.
	private static void Lamp(Panel p, float x, string name, bool active, bool off)
    {
        Color color = off ? Muted : active ? Amber : Mint;
        p.Text(x, 10, 34, 24, name, 12, color, true, TextAnchor.MiddleCenter);

        if (off) p.Box(x + 2, 21, 30, 2, Red);
    }

	// Draws a metric with a label and value.
	private static void Metric(Panel p, float x, string name, string value)
    {
        p.Text(x, 145, 108, 20, name, 12, Muted, true);
        p.Text(x, 163, 108, 39, value, 25, Ink, true);
    }

	// Shows a simple diagnostics panel with the given text.
	internal static void Diagnostics(string text)
    {
        float s = Scale;
        float zoom = Mathf.Min(s, (Screen.width - 2 * Margin * s) / 960f,
            (Screen.height - (3 * Margin + DashHeight + 57) * s) / 264f);
        var p = new Panel(Margin * s, Margin * s, 960, 264, zoom);
        p.Text(18, 9, 925, 24, "TELEMETRY     /     F3  Close", 14, Mint, true);
        p.Text(18, 39, 925, 213, text, 14, Ink, false, TextAnchor.UpperLeft);
    }
}
