using UnityEngine;
using UnityEngine.InputSystem;
using static GameHud;

// Pause Menu that blocks gameplay and allows the player to resume or quit the game.
[DefaultExecutionOrder(-200)]
public sealed class PauseMenu : MonoBehaviour
{
    private static PauseMenu active;
    private static int closedFrame = -1;
    public static bool BlockGameplay => active != null || closedFrame == Time.frameCount;
    private float previousScale;
    private bool oldVisible;
    private CursorLockMode oldLock;
    private int choice;
    private Vector2 lastPointer;
    private static readonly string[] Rows = { "Resume", "Quit" };
    private static float Scale => Mathf.Min(Screen.width / 354f, Screen.height / 300f,
        Mathf.Clamp(Screen.height / 960f, .8f, 2.5f));
    private static Rect Button(int row) => new Rect(50, 130 + row * 65, 254, 54);

    private void OnDisable()
    {
        if (active == this) Resume();
    }

    private void Resume()
    {
        active = null;
        closedFrame = Time.frameCount;
        Time.timeScale = previousScale;
        Cursor.lockState = oldLock;
        Cursor.visible = oldVisible;
    }

    private void Update()
    {
        if (VehicleSetupMenu.BlockGameplay || !Application.isFocused) return;

        var k = Keyboard.current;

        if (k != null && k.escapeKey.wasPressedThisFrame)
        {
            if (active == this) { Resume(); return; }

            active = this;
            previousScale = Time.timeScale;
            oldLock = Cursor.lockState;
            oldVisible = Cursor.visible;
            Time.timeScale = 0;
            Cursor.lockState = CursorLockMode.None;
            Cursor.visible = true;
            choice = 0;
            lastPointer = Mouse.current?.position.ReadValue() ?? Vector2.zero;
            return;
        }

        if (active != this) return;

        if (k != null && (k.upArrowKey.wasPressedThisFrame || k.downArrowKey.wasPressedThisFrame))
            choice = 1 - choice;

        bool accept = k != null && k.enterKey.wasPressedThisFrame;
        var mouse = Mouse.current;

        if (mouse != null)
        {
            var pos = mouse.position.ReadValue();
            var local = new Vector2(pos.x, Screen.height - pos.y) / Scale;

            for (int i = 0; i < Rows.Length; i++)
            {
                if (!Button(i).Contains(local)) continue;
                if (lastPointer != pos || mouse.leftButton.wasPressedThisFrame) choice = i;
                if (mouse.leftButton.wasPressedThisFrame) accept = true;
            }

            lastPointer = pos;
        }

        if (!accept) return;

        Resume();

        if (choice == 1)
        {
            #if UNITY_EDITOR
            UnityEditor.EditorApplication.isPlaying = false;
            #else
            Application.Quit();
            #endif
        }
    }

    private void OnGUI()
    {
        if (active != this || Event.current.type != EventType.Repaint) return;

        float s = Scale;
        var p = new Panel(0, 0, 0, 0, s, false);
        p.Box(0, 0, Screen.width / s, Screen.height / s, new Color32(5, 9, 15, 166));
        p.Text(49, 41, 270, 64, "Paused", 46, Ink, true);

        for (int i = 0; i < Rows.Length; i++)
        {
            Rect r = Button(i);
            bool selected = i == choice;
            p.Box(r.x, r.y, r.width, r.height, selected ? Ink : new Color32(23, 30, 41, 218), 9);
            p.Text(r.x + 20, r.y, r.width - 40, r.height, Rows[i], 19,
                selected ? new Color32(14, 21, 30, 255) : Ink, true);
        }
    }
}
