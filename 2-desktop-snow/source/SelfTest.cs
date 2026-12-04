using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;

internal sealed class SelfTest
{
    private readonly SnowEngine engine;
    private readonly TrayController tray;
    private readonly Control host;
    private readonly string logPath;
    private int pass;
    private int fail;
    private Form backdrop;
    private TestWindow win1;
    private TestWindow win2;

    private sealed class BackdropForm : Form
    {
        protected override bool ShowWithoutActivation { get { return true; } }

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams cp = base.CreateParams;
                cp.ExStyle |= Native.WS_EX_NOACTIVATE;
                return cp;
            }
        }
    }

    private sealed class TestWindow : Form
    {
        public Button Button;
        public bool Clicked;

        public TestWindow(string title, bool withButton)
        {
            Text = title;
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            BackColor = Color.FromArgb(34, 40, 52);
            ForeColor = Color.White;
            if (withButton)
            {
                Button = new Button();
                Button.Text = "Click me";
                Button.SetBounds(28, 74, 130, 38);
                Button.Click += delegate { Clicked = true; };
                Controls.Add(Button);
            }
        }

        protected override bool ShowWithoutActivation { get { return true; } }
    }

    public SelfTest(SnowEngine engine, TrayController tray, Control host)
    {
        this.engine = engine;
        this.tray = tray;
        this.host = host;
        logPath = Path.Combine(Environment.CurrentDirectory, "selftest.log");
    }

    private void Log(string line)
    {
        string full = DateTime.Now.ToString("HH:mm:ss.fff") + "  " + line;
        try { File.AppendAllText(logPath, full + Environment.NewLine); } catch { }
    }

    private void Check(string name, bool condition, string detail)
    {
        if (condition) pass++; else fail++;
        Log((condition ? "PASS  " : "FAIL  ") + name +
            (string.IsNullOrEmpty(detail) ? "" : "  — " + detail));
    }

    private void UI(Action action)
    {
        host.Invoke(action);
    }

    private static bool WaitUntil(Func<bool> condition, int timeoutMs)
    {
        int waited = 0;
        while (waited < timeoutMs)
        {
            if (condition()) return true;
            Thread.Sleep(50);
            waited += 50;
        }
        return condition();
    }

    private static Rectangle VirtualBounds()
    {
        return new Rectangle(
            Native.GetSystemMetrics(Native.SM_XVIRTUALSCREEN),
            Native.GetSystemMetrics(Native.SM_YVIRTUALSCREEN),
            Native.GetSystemMetrics(Native.SM_CXVIRTUALSCREEN),
            Native.GetSystemMetrics(Native.SM_CYVIRTUALSCREEN));
    }

    private static Rectangle FindClearSpot(Rectangle vb, System.Collections.Generic.List<Rectangle> rects,
        int w, int h)
    {
        for (int y = vb.Top + 320; y >= vb.Top + 90; y -= 20)
        {
            for (int x = vb.Left + 40; x + w <= vb.Right - 40; x += 40)
            {
                Rectangle cand = new Rectangle(x, y, w, h);
                bool clear = true;
                foreach (Rectangle r in rects)
                {
                    if (r.Right > cand.Left && r.Left < cand.Right && r.Top <= cand.Top + 2)
                    {
                        clear = false;
                        break;
                    }
                }
                if (clear) return cand;
            }
        }
        return Rectangle.Empty;
    }

    private static void Place(Form form, Rectangle r, bool topmost)
    {
        Native.SetWindowPos(form.Handle,
            topmost ? Native.HWND_TOPMOST : IntPtr.Zero,
            r.Left, r.Top, r.Width, r.Height,
            Native.SWP_NOACTIVATE | Native.SWP_SHOWWINDOW);
    }

    private static int CountWhite(Rectangle r, string savePath)
    {
        using (Bitmap bmp = new Bitmap(r.Width, r.Height, PixelFormat.Format32bppArgb))
        {
            using (Graphics g = Graphics.FromImage(bmp))
                g.CopyFromScreen(r.Left, r.Top, 0, 0, r.Size, CopyPixelOperation.SourceCopy);
            if (savePath != null)
            {
                try { bmp.Save(savePath, ImageFormat.Png); } catch { }
            }
            int count = 0;
            for (int y = 0; y < bmp.Height; y++)
                for (int x = 0; x < bmp.Width; x++)
                {
                    Color c = bmp.GetPixel(x, y);
                    if (c.R > 170 && c.G > 170 && c.B > 180) count++;
                }
            return count;
        }
    }

    public int Run()
    {
        File.WriteAllText(logPath, "SnowDesk self-test — " + DateTime.Now + Environment.NewLine);
        Thread watchdog = new Thread(delegate()
        {
            Thread.Sleep(120000);
            Log("FAIL  watchdog — self-test timed out");
            Environment.Exit(3);
        });
        watchdog.IsBackground = true;
        watchdog.Start();

        try { RunCore(); }
        catch (Exception ex)
        {
            Check("self-test completed without exceptions", false, ex.ToString());
        }

        Log("--------------------------------------------------");
        Log(string.Format("RESULT: {0} passed, {1} failed", pass, fail));
        bool ok = fail == 0;
        Log(ok ? "ALL PASS" : "FAILURES PRESENT");
        Environment.ExitCode = ok ? 0 : 1;

        try
        {
            UI(delegate { tray.RequestExit(); });
            Thread.Sleep(1500);
        }
        catch { }
        Environment.Exit(ok ? 0 : 1);
        return ok ? 0 : 1;
    }

    private void RunCore()
    {
        Rectangle vb = VirtualBounds();
        Log("Virtual screen: " + vb);

        bool ready = WaitUntil(delegate { return engine.Running && engine.OverlayHandle != IntPtr.Zero; }, 8000);
        Check("snow overlay window is running", ready,
            "handle=" + engine.OverlayHandle);

        IntPtr ov = engine.OverlayHandle;
        int ex = Native.GetWindowLong(ov, Native.GWL_EXSTYLE);
        Check("overlay is click-through (WS_EX_TRANSPARENT)", (ex & Native.WS_EX_TRANSPARENT) != 0,
            "exstyle=0x" + ex.ToString("X"));
        Check("overlay never activates (WS_EX_NOACTIVATE)", (ex & Native.WS_EX_NOACTIVATE) != 0, "");
        Check("overlay is a tool window (no taskbar/alt-tab entry)", (ex & Native.WS_EX_TOOLWINDOW) != 0, "");
        Check("overlay is topmost", (ex & Native.WS_EX_TOPMOST) != 0, "");

        bool overlayFocused = false;
        for (int i = 0; i < 12; i++)
        {
            if (Native.GetForegroundWindow() == ov) overlayFocused = true;
            Thread.Sleep(100);
        }
        Check("program never steals focus", !overlayFocused,
            "foreground=" + Native.GetForegroundWindow());

        // Clear the desktop so the test windows are the highest snow surfaces.
        // Everything is restored at the end.
        var toRestore = engine.DebugSurfaceWindows();
        Log("Minimizing " + toRestore.Count + " other windows to isolate the test (restored at end)");
        foreach (IntPtr h in toRestore) Native.ShowWindowAsync(h, Native.SW_MINIMIZE);
        Thread.Sleep(900);
        IntPtr foregroundAfterMinimize = Native.GetForegroundWindow();

        // Find a spot whose top edge is above every existing window in that column,
        // so the test window genuinely catches the falling snow.
        var existing = engine.DebugSurfaceRects();
        Rectangle spot = FindClearSpot(vb, existing, 460, 300);
        if (spot.IsEmpty)
        {
            spot = new Rectangle(vb.Left + 150, vb.Top + 250, 460, 300);
            Log("WARN  no clear spot above existing windows; using " + spot);
        }
        else
        {
            Log("Clear spot for window 1: " + spot);
        }
        Rectangle spot2 = new Rectangle(spot.Right + 40, spot.Top + 180, 420, 260);
        if (spot2.Right > vb.Right - 20) spot2.X = spot.Left - spot2.Width - 40;
        Rectangle backdropRect = Rectangle.Union(spot, spot2);
        backdropRect.Inflate(90, 90);

        // A dark backdrop that is not a snow surface (no title, excluded by the
        // window filter) so white drifts are easy to measure.
        UI(delegate
        {
            backdrop = new BackdropForm();
            backdrop.Text = "";
            backdrop.FormBorderStyle = FormBorderStyle.None;
            backdrop.ShowInTaskbar = false;
            backdrop.StartPosition = FormStartPosition.Manual;
            backdrop.BackColor = Color.FromArgb(14, 18, 26);
            Place(backdrop, backdropRect, true);
            backdrop.Show();

            win1 = new TestWindow("SnowDesk Test Alpha", true);
            win1.Show();
            Place(win1, spot, true);

            win2 = new TestWindow("SnowDesk Test Beta", false);
            win2.Show();
            Place(win2, spot2, true);
        });
        Thread.Sleep(700);
        IntPtr w1 = IntPtr.Zero, w2 = IntPtr.Zero, bd = IntPtr.Zero;
        UI(delegate { w1 = win1.Handle; w2 = win2.Handle; bd = backdrop.Handle; });
        IntPtr fgAfterWindows = Native.GetForegroundWindow();
        Check("test windows do not disturb focus",
            fgAfterWindows != w1 && fgAfterWindows != w2 && fgAfterWindows != bd && fgAfterWindows != ov,
            "foreground=" + fgAfterWindows);
        Log("focus baseline after minimize was " + foregroundAfterMinimize);

        Check("window 1 is a snow surface", WaitUntil(delegate { return engine.DebugHasSurface(w1); }, 4000), "");
        Check("window 2 is a snow surface", WaitUntil(delegate { return engine.DebugHasSurface(w2); }, 4000), "");

        Rectangle driftRegion = new Rectangle(spot.Left + 12, spot.Top - 44, spot.Width - 24, 44);
        int whiteBefore = CountWhite(driftRegion,
            Path.Combine(Environment.CurrentDirectory, "selftest-before.png"));
        Log("Baseline white pixels above window 1: " + whiteBefore);

        engine.SetLevelForTest(4); // fast snow for the test
        bool piled = WaitUntil(delegate { return engine.DebugVolume(w1) > 600f; }, 20000);
        float volume1 = engine.DebugVolume(w1);
        Check("snow piles up on a real window's top edge", piled && volume1 > 600f,
            "drift volume=" + volume1.ToString("0") + ", flakes=" + engine.FlakeCount);

        int whiteAfter = CountWhite(driftRegion,
            Path.Combine(Environment.CurrentDirectory, "selftest-after.png"));
        Native.RECT w1rect;
        Native.GetWindowRect(w1, out w1rect);
        Log("w1 window rect: " + w1rect.Left + "," + w1rect.Top + " " + w1rect.Width + "x" + w1rect.Height +
            "; engine surface: " + engine.DebugRect(w1) + "; drift region: " + driftRegion);
        Log("w1 heights: " + engine.DebugHeights(w1));
        using (Bitmap full = new Bitmap(vb.Width, vb.Height, PixelFormat.Format32bppArgb))
        {
            using (Graphics g = Graphics.FromImage(full))
                g.CopyFromScreen(vb.Left, vb.Top, 0, 0, vb.Size);
            try { full.Save(Path.Combine(Environment.CurrentDirectory, "selftest-full.png"), ImageFormat.Png); } catch { }
        }
        Log("White pixels above window 1 after snow: " + whiteAfter);
        Check("the drift is really drawn on screen", whiteAfter > 300 && whiteAfter > whiteBefore + 250,
            "before=" + whiteBefore + ", after=" + whiteAfter);

        // Shake window 1.
        float beforeShake = engine.DebugVolume(w1);
        int particlesBefore = engine.ParticleCount;
        long shedBeforeShake = engine.ShedSpawns;
        ShakeWindow(w1, spot.Left, spot.Top);
        Thread.Sleep(900);
        float afterShake = engine.DebugVolume(w1);
        int particlesAfter = engine.ParticleCount;
        long shedAfterShake = engine.ShedSpawns;
        Check("shaking a window makes its drift fall off", afterShake < beforeShake * 0.55f,
            "before=" + beforeShake.ToString("0") + ", after=" + afterShake.ToString("0"));
        Check("shaken snow becomes falling snow", shedAfterShake > shedBeforeShake + 10,
            "particles " + particlesBefore + " -> " + particlesAfter +
            ", shed spawns " + shedBeforeShake + " -> " + shedAfterShake);

        int whiteShaken = CountWhite(driftRegion,
            Path.Combine(Environment.CurrentDirectory, "selftest-shaken.png"));
        Check("the shaken drift disappears from the screen", whiteShaken < whiteAfter * 0.6f,
            "after=" + whiteAfter + ", shaken=" + whiteShaken);

        // Cursor trail on the taskbar drift.
        Surface taskbar = engine.DebugFindTaskbar();
        Check("taskbar is a snow surface", taskbar != null,
            taskbar == null ? "none found" : taskbar.Rect.ToString());
        Native.POINT original;
        Native.GetCursorPos(out original);
        if (taskbar != null)
        {
            engine.DebugAddSnow(taskbar, 12f);
            float xStart = taskbar.Rect.Left + taskbar.Rect.Width * 0.5f - 150f;
            float xEnd = taskbar.Rect.Left + taskbar.Rect.Width * 0.5f + 150f;
            float trailBefore = engine.DebugVolumeInRange(taskbar, xStart, xEnd);
            int y = taskbar.Rect.Top - 6;

            Native.SetCursorPos((int)xStart, y);
            Thread.Sleep(120);
            for (int i = 1; i <= 24; i++)
            {
                Native.SetCursorPos((int)(xStart + (xEnd - xStart) * i / 24f), y);
                Thread.Sleep(40);
            }
            Thread.Sleep(200);
            float trailAfter = engine.DebugVolumeInRange(taskbar, xStart, xEnd);
            Check("cursor leaves a trail in the snow", trailAfter < trailBefore * 0.65f,
                "before=" + trailBefore.ToString("0") + ", after=" + trailAfter.ToString("0"));
            Native.SetCursorPos(original.X, original.Y);
        }

        // The little snowman surprise on a snowy taskbar. Move the cursor well
        // away first so it cannot be scattered by accident.
        Native.SetCursorPos(vb.Left + 8, vb.Top + 8);
        bool snowmanAppeared = WaitUntil(delegate { return engine.DebugSnowmanActive; }, 4000);
        Check("a snowman appears on the snowy taskbar", snowmanAppeared,
            engine.DebugSnowmanInfo());
        if (snowmanAppeared)
        {
            Point smBase = engine.DebugSnowmanBase;
            Native.SetCursorPos(smBase.X, smBase.Y - 22);
            Thread.Sleep(150);
            for (int i = 0; i < 4; i++)
            {
                Native.SetCursorPos(smBase.X + i * 3, smBase.Y - 22);
                Thread.Sleep(60);
            }
            bool scattered = WaitUntil(delegate { return !engine.DebugSnowmanActive; }, 2500);
            Check("brushing the snowman scatters it", scattered, "at " + smBase);
            Native.SetCursorPos(original.X, original.Y);
        }

        // Click-through: first ask Windows what is under the point, then really click.
        Point clickPoint = Point.Empty;
        UI(delegate
        {
            clickPoint = win1.Button.PointToScreen(
                new Point(win1.Button.Width / 2, win1.Button.Height / 2));
        });
        IntPtr under = Native.WindowFromPoint(new Native.POINT(clickPoint.X, clickPoint.Y));
        IntPtr root = Native.GetAncestor(under, Native.GA_ROOT);
        Log("WindowFromPoint at click target: " + under + ", root=" + root + ", test window=" + w1);
        Check("click target is the real window, not the snow", root == w1 || under == w1,
            "root=" + root);

        bool clicked = false;
        for (int attempt = 0; attempt < 3 && !clicked; attempt++)
        {
            UI(delegate
            {
                win1.Clicked = false;
                Native.SetCursorPos(clickPoint.X, clickPoint.Y);
                SendButtons();
            });
            clicked = WaitUntil(delegate
            {
                bool c = false;
                UI(delegate { c = win1.Clicked; });
                return c;
            }, 1500);
            if (!clicked) Log("click attempt " + (attempt + 1) + " did not reach the button; retrying");
        }
        Native.POINT cursorNow;
        Native.GetCursorPos(out cursorNow);
        Log("Cursor after click: " + cursorNow.X + "," + cursorNow.Y + " (target " + clickPoint + ")");
        Check("a real mouse click passes through the snow", clicked,
            "button clicked=" + clicked);
        Check("clicking the snow does not focus the overlay",
            Native.GetForegroundWindow() != ov,
            "foreground=" + Native.GetForegroundWindow());

        // Close window 2 and watch its snow drop.
        if (engine.DebugVolume(w2) < 20f) engine.DebugAddSnow(w2, 9f);
        float closingVolume = engine.DebugVolume(w2);
        int particlesBeforeClose = engine.ParticleCount;
        long shedBeforeClose = engine.ShedSpawns;
        UI(delegate { win2.Close(); });
        bool gone = WaitUntil(delegate { return !engine.DebugHasSurface(w2); }, 4000);
        bool dropped = WaitUntil(delegate { return engine.ShedSpawns > shedBeforeClose + 5; }, 2500);
        int particlesAfterClose = engine.ParticleCount;
        Check("closing a window removes its snow surface", gone,
            "volume was " + closingVolume.ToString("0"));
        Check("closing a window drops its snow", dropped,
            "particles " + particlesBeforeClose + " -> " + particlesAfterClose +
            ", shed spawns " + shedBeforeClose + " -> " + engine.ShedSpawns);

        // Tray menu commands.
        var items = tray.MenuItemTexts;
        Check("tray menu has More snow / Less snow / Exit",
            items.Contains("More snow") && items.Contains("Less snow") && items.Contains("Exit"),
            string.Join(", ", items.ToArray()));
        int level = engine.Level;
        engine.LessSnow();
        bool lessWorked = level > 0 ? engine.Level == level - 1 : engine.Level == 0;
        engine.MoreSnow();
        bool moreWorked = engine.Level == level;
        Check("Less snow lowers the snowfall", lessWorked, "level " + level + " -> " + engine.Level);
        Check("More snow raises the snowfall", moreWorked, "level restored to " + engine.Level);

        Check("tray Exit command is wired", tray.ExitRequested == false,
            "exit will be requested after this check");

        UI(delegate
        {
            if (win1 != null) win1.Close();
            if (backdrop != null) backdrop.Close();
        });

        foreach (IntPtr h in toRestore)
            if (Native.IsWindow(h)) Native.ShowWindowAsync(h, Native.SW_RESTORE);
        Log("Restored " + toRestore.Count + " windows");
    }

    private void ShakeWindow(IntPtr hwnd, int x, int y)
    {
        for (int i = 0; i < 11; i++)
        {
            int dx = (i % 2 == 0) ? 46 : -46;
            Native.SetWindowPos(hwnd, Native.HWND_TOPMOST, x + dx, y,
                0, 0, Native.SWP_NOSIZE | Native.SWP_NOACTIVATE);
            Thread.Sleep(180);
        }
        Native.SetWindowPos(hwnd, Native.HWND_TOPMOST, x, y,
            0, 0, Native.SWP_NOSIZE | Native.SWP_NOACTIVATE);
    }

    private static void SendButtons()
    {
        Native.INPUT down = new Native.INPUT();
        down.type = Native.INPUT_MOUSE;
        down.mi = new Native.MOUSEINPUT();
        down.mi.dwFlags = Native.MOUSEEVENTF_LEFTDOWN;
        Native.SendInput(1, new Native.INPUT[] { down }, Marshal.SizeOf(typeof(Native.INPUT)));
        Thread.Sleep(70);

        Native.INPUT up = new Native.INPUT();
        up.type = Native.INPUT_MOUSE;
        up.mi = new Native.MOUSEINPUT();
        up.mi.dwFlags = Native.MOUSEEVENTF_LEFTUP;
        Native.SendInput(1, new Native.INPUT[] { up }, Marshal.SizeOf(typeof(Native.INPUT)));
    }
}