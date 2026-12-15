using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using static GameHud;

// The menu owns a draft. Controllers are touched only when Apply succeeds.
internal sealed class VehicleSetupMenu
{
    internal sealed class Setting
    {
        public string Label, Unit;
        public string[] Choices;
        public float Min, Max, Step, Factory, Current, Draft;
        public Func<float> Read;
        public Action<float> Write;

        public void Set(float value)
        {
            Draft = Mathf.Clamp(Mathf.Round(value / Step) * Step, Min, Max);
            if (Mathf.Abs(Draft - Factory) < .000001f) Draft = Factory;
        }

        public string Display => Choices != null ? Choices[Mathf.RoundToInt(Draft)] :
            Draft.ToString(Step >= 1 ? "0" : Step >= .1f ? "0.0" : Step >= .01f ? "0.00" : "0.000") + Unit;
    }

    private sealed class Section
    {
        public string Title, Hint;
        public Action Refresh;
        public readonly List<Setting> Rows = new List<Setting>();
    }

    [Serializable]
    private sealed class Preset
    {
        public string schema;
        public float[] values;
    }

    private readonly List<Section> sections = new List<Section>();
    private readonly List<Setting> all = new List<Setting>();
    private readonly List<Func<string>> checks = new List<Func<string>>();
    private readonly string vehicle, key;
    private readonly Action applied;
    private string schema = "";
    private int tab;
    private string message;
    private bool error;
    private float oldTimeScale;
    private CursorLockMode oldLock;
    private bool oldVisible;
    private static VehicleSetupMenu owner;
    private static int closedFrame = -1;
    internal static bool BlockGameplay => owner != null || closedFrame == Time.frameCount;
    internal bool IsOpen => owner == this;

    internal VehicleSetupMenu(string title, string id, Action onApply)
    {
        vehicle = title;
        key = "VehicleSetup.v1." + id;
        applied = onApply;
    }

    internal void Group(string title, string hint, Action refresh = null)
    {
        sections.Add(new Section { Title = title, Hint = hint, Refresh = refresh });
        schema += "/" + title;
    }

    internal Setting Add(string label, float min, float max, float step, Func<float> read,
        Action<float> write, string unit = "")
    {
        float initial = read();
        var field = new Setting
        {
            Label = label, Unit = unit, Min = Mathf.Min(min, initial), Max = Mathf.Max(max, initial),
            Step = step, Read = read, Write = write, Factory = initial
        };
        sections[sections.Count - 1].Rows.Add(field);
        all.Add(field);
        schema += "|" + label;

        return field;
    }

    internal Setting Toggle(string label, Func<bool> read, Action<bool> write)
    {
        var field = Add(label, 0, 1, 1, () => read() ? 1 : 0, v => write(v > .5f));
        field.Choices = new[] { "Off", "On" };

        return field;
    }

    internal void Require(Func<bool> valid, string reason) => checks.Add(() => valid() ? null : reason);

    internal void Open()
    {
        if (owner != null) return;

        foreach (var f in all) f.Current = f.Draft = f.Read();

        owner = this;
        oldTimeScale = Time.timeScale;
        oldLock = Cursor.lockState;
        oldVisible = Cursor.visible;
        Time.timeScale = 0;
        Cursor.lockState = CursorLockMode.None;
        Cursor.visible = true;
        message = null;
        drag = null;
    }

    internal void Close()
    {
        if (!IsOpen) return;

        owner = null;
        closedFrame = Time.frameCount;
        drag = null;
        Time.timeScale = oldTimeScale;
        Cursor.lockState = oldLock;
        Cursor.visible = oldVisible;
    }

    private void Notify(string text, bool failed = false)
    {
        message = text;
        error = failed;
    }

    private bool Valid()
    {
        foreach (var check in checks)
        {
            string reason = check();

            if (reason == null) continue;

            Notify(reason, true);

            return false;
        }

        return true;
    }

    private void Apply()
    {
        if (!Valid()) return;

        bool changed = false;

        foreach (var group in sections)
        {
            bool dirty = false;

            foreach (var f in group.Rows)
            {
                if (f.Current == f.Draft) continue;

                f.Write(f.Draft);
                dirty = true;
            }
            if (!dirty) continue;

            group.Refresh?.Invoke();
            changed = true;
        }
        if (changed) applied();
        Close();
    }

    // Presets are opt-in. Saving a draft never changes the startup scene.
    private void Save()
    {
        if (!Valid()) return;

        var preset = new Preset { schema = schema, values = all.ConvertAll(f => f.Draft).ToArray() };

        try
        {
            PlayerPrefs.SetString(key, JsonUtility.ToJson(preset));
            PlayerPrefs.Save();
            Notify("Preset saved for " + vehicle + ". Apply to use it now.");
        }
        catch (PlayerPrefsException) { Notify("Could not save the preset.", true); }
    }

    private void Load()
    {
        if (!PlayerPrefs.HasKey(key)) { Notify("No saved preset for " + vehicle + ".", true); return; }

        Preset preset = null;

        preset = JsonUtility.FromJson<Preset>(PlayerPrefs.GetString(key));

        if (preset?.schema != schema || preset.values == null || preset.values.Length != all.Count)
        {
            Notify("This preset is incompatible with the current setup.", true);
            return;
        }
        for (int i = 0; i < all.Count; i++)
        {
            float v = preset.values[i];
            var f = all[i];
            if (!(v >= f.Min && v <= f.Max) || (f.Choices != null && v != Mathf.Round(v)))
            {
                Notify("Invalid preset value for " + f.Label, true);
                return;
            }
        }
        for (int i = 0; i < all.Count; i++) all[i].Draft = preset.values[i];
        Notify("Preset loaded. Apply to use it.");
    }

    private const float Width = 960, Height = 670, TrackX = 512, TrackWidth = 234;
    private static readonly Color Surface = new Color32(16, 22, 30, 249);
    private static readonly Color Tile = new Color32(39, 49, 62, 255);
    private static readonly Color Hover = new Color32(57, 73, 86, 255);
    private static readonly Color Selected = new Color32(28, 64, 62, 255);
    private Setting drag;
    private Vector2 mouse;
    private bool click, paint;
    private Panel panel;

    // Read mouse input through the project's Input System. Both passes share the
    // same rectangles, so resizing the Game view never offsets the hit targets.
    internal void Tick() => Layout(false);
    internal void Draw() => Layout(true);

    private void Layout(bool draw)
    {
        paint = draw;
        float scale = Mathf.Min(Screen.width / (Width + 48), Screen.height / (Height + 48));

        if (scale <= 0) return;

        float x = (Screen.width - Width * scale) / 2, y = (Screen.height - Height * scale) / 2;
        var pointer = Mouse.current;
        click = false;

        if (!paint)
        {
            if (pointer == null || !Application.isFocused) { drag = null; return; }
            var pos = pointer.position.ReadValue();
            mouse = new Vector2((pos.x - x) / scale, (Screen.height - pos.y - y) / scale);
            click = pointer.leftButton.wasPressedThisFrame;
            if (!pointer.leftButton.isPressed) drag = null;
        }
        else
        {
            panel = new Panel(x, y, Width, Height, scale, false);
            panel.Box(-x / scale, -y / scale, Screen.width / scale, Screen.height / scale, new Color(0, .02f, .05f, .58f));
            panel.Box(0, 0, Width, Height, Surface, 20);
            panel.Text(22, 13, 347, 42, "Vehicle setup", 25, Ink, true);
            panel.Text(370, 14, 312, 40, vehicle, 17, Mint, true, TextAnchor.MiddleCenter);
            panel.Text(714, 14, 222, 40, "PAUSED     /     T or Esc   Cancel", 14, Muted, false, TextAnchor.MiddleRight);
            panel.Box(22, 64, 916, 1, Tile);
        }

        for (int i = 0; i < sections.Count; i++)
            if (Button(22, 82 + i * 39, 192, 34, sections[i].Title, tab == i, false, true))
            {
                tab = i;
                drag = null;
            }

        Section page = sections[tab];

        if (paint)
        {
            panel.Text(240, 77, 690, 28, page.Hint, 15, Muted);
            panel.Box(240, 111, 695, 1, Tile);
        }
        for (int i = 0; i < page.Rows.Count; i++) Row(page.Rows[i], 118 + i * 43);
        if (paint)
        {
            int changes = 0;
            foreach (var field in all) if (field.Draft != field.Current) changes++;
            panel.Box(22, 558, 916, 1, Tile);
            panel.Text(22, 563, 190, 32, changes + " pending changes", 14, changes == 0 ? Muted : Mint, true);
            if (!string.IsNullOrEmpty(message))
                panel.Text(240, 563, 696, 32, message, 14, error ? Amber : Muted);
        }
        if (Button(22, 607, 125, 40, "Defaults"))
        {
            foreach (var f in all) f.Draft = f.Factory;
            Notify("All defaults restored in the draft. Apply to confirm.");
        }
        if (Button(157, 607, 130, 40, "Reset tab"))
        {
            foreach (var f in page.Rows) f.Draft = f.Factory;
            Notify("This tab now uses its original values.");
        }
        if (Button(312, 607, 130, 40, "Load preset")) Load();
        if (Button(452, 607, 130, 40, "Save preset")) Save();
        if (Button(668, 607, 115, 40, "Cancel")) Close();
        if (Button(793, 607, 145, 40, "Apply", false, true)) Apply();
    }

    private bool Button(float x, float y, float width, float height, string text,
        bool selected = false, bool primary = false, bool left = false)
    {
        bool hover = new Rect(x, y, width, height).Contains(mouse);

        if (paint)
        {
            panel.Box(x, y, width, height, primary ? Mint : selected ? Selected : hover ? Hover : Tile, 7);
            panel.Text(x + (left ? 13 : 0), y, width - (left ? 14 : 0), height, text, 15,
                primary ? Surface : selected ? Mint : Ink, true, left ? TextAnchor.MiddleLeft : TextAnchor.MiddleCenter);
        }

        return click && hover;
    }

    private void Row(Setting f, float top)
    {
        bool changed = f.Current != f.Draft;
        if (paint)
        {
            panel.Text(240, top, 235, 40, f.Label, 16, changed ? Mint : Ink);
            panel.Box(240, top + 41, 695, 1, Tile);
        }
        if (f.Choices != null)
        {
            float w = 302f / f.Choices.Length;
            for (int i = 0; i < f.Choices.Length; i++)
                if (Button(479 + i * w, top + 5, w - 5, 30, f.Choices[i], i == (int)f.Draft))
                {
                    f.Draft = i;
                    message = null;
                }
            return;
        }
        if (Button(475, top + 5, 29, 30, "-")) { f.Set(f.Draft - f.Step); message = null; }
        if (Button(754, top + 5, 29, 30, "+")) { f.Set(f.Draft + f.Step); message = null; }
        if (click && new Rect(TrackX - 5, top + 4, TrackWidth + 10, 32).Contains(mouse)) drag = f;
        if (!paint && drag == f)
        {
            f.Set(Mathf.Lerp(f.Min, f.Max, (mouse.x - TrackX) / TrackWidth));
            message = null;
        }
        if (!paint) return;

        float width = Mathf.InverseLerp(f.Min, f.Max, f.Draft) * TrackWidth;
        panel.Box(TrackX, top + 18, TrackWidth, 4, Hover, 2);

        if (width > 0) panel.Box(TrackX, top + 18, width, 4, Mint, 2);

        panel.Box(TrackX + width - 6, top + 14, 12, 12, drag == f ? Ink : Mint, 6);
        panel.Text(792, top, 143, 40, f.Display, 16, changed ? Mint : Ink, true, TextAnchor.MiddleRight);
    }
}
