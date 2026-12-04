using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

internal sealed class Surface
{
    public long Key;
    public IntPtr Hwnd;
    public bool IsTaskbar;
    public bool Hang;
    public Rectangle Rect;
    public int Z;
    public float Cell = 3f;
    public float[] H;

    public Point LastCenter;
    public long LastMoveMs;
    public int Direction;
    public int Flips;
    public long LastFlipMs;
    public bool Shaking;
    public float VelocityX;

    public void EnsureWidth()
    {
        int n = Math.Max(2, (int)Math.Ceiling(Rect.Width / Cell) + 1);
        if (H == null)
        {
            H = new float[n];
        }
        else if (H.Length != n)
        {
            float[] old = H;
            H = new float[n];
            for (int i = 0; i < n; i++)
            {
                float t = (i / (float)(n - 1)) * (old.Length - 1);
                int a = (int)t;
                int b = Math.Min(old.Length - 1, a + 1);
                H[i] = old[a] + (old[b] - old[a]) * (t - a);
            }
        }
    }

    public float HeightAt(float x)
    {
        if (H == null) return 0f;
        float f = (x - Rect.Left) / Cell;
        if (f < 0 || f > H.Length - 1) return 0f;
        int i = (int)f;
        if (i >= H.Length - 1) return H[H.Length - 1];
        float t = f - i;
        return H[i] * (1f - t) + H[i + 1] * t;
    }

    public float Volume()
    {
        if (H == null) return 0f;
        float v = 0f;
        for (int i = 0; i < H.Length; i++) v += H[i];
        return v;
    }

    public float VolumeInRange(float x1, float x2)
    {
        if (H == null) return 0f;
        float v = 0f;
        for (int i = 0; i < H.Length; i++)
        {
            float x = Rect.Left + i * Cell;
            if (x >= x1 && x <= x2) v += H[i];
        }
        return v;
    }
}

internal sealed class Flake
{
    public float X, Y, VY, Size, Phase, Age;
}

internal sealed class Particle
{
    public float X, Y, VX, VY, Size, Life, MaxLife;
    public bool Dust;
    public Surface Source;
    public float SourceGrace;
}

internal sealed class Snowman
{
    public Surface Surface;
    public float X;
    public float Scale = 1f;
}

internal sealed class SnowEngine
{
    public readonly object Sync = new object();

    private static readonly float[] Levels = new float[] { 0.35f, 0.7f, 1f, 1.8f, 3f };
    private static readonly long StartTicks = Stopwatch.GetTimestamp();

    private readonly Random rng = new Random();
    private readonly List<Flake> flakes = new List<Flake>();
    private readonly List<Particle> particles = new List<Particle>();
    private readonly List<Particle> dust = new List<Particle>();
    private readonly Dictionary<long, Surface> surfaces = new Dictionary<long, Surface>();

    private OverlayWindow overlay;
    private Rectangle bounds;
    private Thread thread;
    private volatile bool stop;
    private volatile bool running;
    private volatile int level = 2;
    private long blizzardUntil;
    private bool paused;
    private double time;
    private float wind;
    private float gust;
    private float gustDir = 1f;
    private double spawnAccum;
    private int frame;
    private int surfaceTick;
    private Point lastCursor;
    private bool cursorSeen;
    private Snowman snowman;
    private long nextSnowmanAt;
    private long shedSpawns;
    private int snowmanSpawns;
    private int snowmanRemovals;
    private string snowmanEvent = "";

    private SolidBrush[] flakeBrushes;
    private Pen[] flakePens;
    private SolidBrush[] particleBrushes;
    private SolidBrush[] dustBrushes;
    private Pen driftPen;

    public IntPtr OverlayHandle { get { var o = overlay; return o == null ? IntPtr.Zero : o.Handle; } }
    public bool Running { get { return running; } }
    public int Level { get { return level; } }
    public int FlakeCount { get { lock (Sync) return flakes.Count; } }
    public int ParticleCount { get { lock (Sync) return particles.Count + dust.Count; } }
    public long ShedSpawns { get { lock (Sync) return shedSpawns; } }

    public static long NowMs
    {
        get { return (long)((Stopwatch.GetTimestamp() - StartTicks) * 1000.0 / Stopwatch.Frequency); }
    }

    public float Rate
    {
        get
        {
            int l = Math.Max(0, Math.Min(Levels.Length - 1, level));
            float r = Levels[l];
            if (NowMs < blizzardUntil) r *= 2.5f;
            return r;
        }
    }

    public string StatusText
    {
        get
        {
            int l = Math.Max(0, Math.Min(Levels.Length - 1, level));
            return string.Format("SnowDesk — {0} flakes · snow ×{1}{2}",
                FlakeCount, Levels[l].ToString("0.##"),
                NowMs < blizzardUntil ? " · blizzard!" : "");
        }
    }

    public SnowEngine()
    {
        flakeBrushes = new SolidBrush[20];
        flakePens = new Pen[20];
        for (int i = 0; i < 20; i++)
        {
            int a = 90 + (int)(165 * i / 19.0);
            flakeBrushes[i] = new SolidBrush(Color.FromArgb(a, 255, 255, 255));
            flakePens[i] = new Pen(Color.FromArgb(Math.Min(255, a + 20), 255, 255, 255), 1f);
        }
        particleBrushes = new SolidBrush[16];
        dustBrushes = new SolidBrush[16];
        for (int i = 0; i < 16; i++)
        {
            int a = 40 + (int)(215 * i / 15.0);
            particleBrushes[i] = new SolidBrush(Color.FromArgb(a, 255, 255, 255));
            dustBrushes[i] = new SolidBrush(Color.FromArgb(a, 226, 240, 252));
        }
        driftPen = new Pen(Color.FromArgb(175, 255, 255, 255), 1f);
        nextSnowmanAt = NowMs + 12000;
    }

    public void Start()
    {
        thread = new Thread(Run);
        thread.IsBackground = true;
        thread.Name = "SnowDesk engine";
        thread.Start();
    }

    public void Stop()
    {
        stop = true;
    }

    public void MoreSnow()
    {
        if (level < Levels.Length - 1) level++;
        else Blizzard();
    }

    public void LessSnow()
    {
        if (level > 0) level--;
    }

    public void Blizzard()
    {
        blizzardUntil = NowMs + 9000;
    }

    public void SetLevelForTest(int value)
    {
        level = Math.Max(0, Math.Min(Levels.Length - 1, value));
    }

    private static Rectangle GetVirtualBounds()
    {
        return new Rectangle(
            Native.GetSystemMetrics(Native.SM_XVIRTUALSCREEN),
            Native.GetSystemMetrics(Native.SM_YVIRTUALSCREEN),
            Native.GetSystemMetrics(Native.SM_CXVIRTUALSCREEN),
            Native.GetSystemMetrics(Native.SM_CYVIRTUALSCREEN));
    }

    private void EnsureOverlay()
    {
        Rectangle vb = GetVirtualBounds();
        if (overlay == null || vb != bounds)
        {
            if (overlay != null) overlay.Dispose();
            bounds = vb;
            overlay = new OverlayWindow(bounds);
            if (paused) overlay.Hide();
        }
    }

    private void Run()
    {
        try
        {
            try { Native.timeBeginPeriod(1); } catch { }
            EnsureOverlay();
            running = true;
            long last = NowMs;
            while (!stop)
            {
                long frameStart = NowMs;
                PumpMessages();

                if (frame % 45 == 0)
                {
                    bool fs = IsFullscreen();
                    if (fs != paused)
                    {
                        paused = fs;
                        if (paused) overlay.Hide();
                        else { overlay.Show(); last = NowMs; }
                    }
                }

                if (paused)
                {
                    last = NowMs;
                    Thread.Sleep(200);
                    frame++;
                    continue;
                }

                if (frame % 90 == 0) EnsureOverlay();

                float dt = (float)(frameStart - last) / 1000f;
                last = frameStart;
                if (dt <= 0f) dt = 0.016f;
                if (dt > 0.1f) dt = 0.1f;

                lock (Sync)
                {
                    Simulate(dt);
                    if (overlay != null)
                    {
                        overlay.Clear();
                        Render(overlay.Graphics);
                        overlay.Present();
                    }
                }

                if (frame % 60 == 0 && overlay != null) overlay.KeepOnTop();
                frame++;

                long elapsed = NowMs - frameStart;
                int sleep = 33 - (int)elapsed;
                Thread.Sleep(sleep > 1 ? sleep : 1);
            }
        }
        catch
        {
            // The overlay must never take the desktop down with it.
        }
        finally
        {
            running = false;
            try { if (overlay != null) { overlay.Dispose(); overlay = null; } } catch { }
            try { Native.timeEndPeriod(1); } catch { }
        }
    }

    private static void PumpMessages()
    {
        Native.MSG msg;
        while (Native.PeekMessage(out msg, IntPtr.Zero, 0, 0, Native.PM_REMOVE))
        {
            Native.TranslateMessage(ref msg);
            Native.DispatchMessage(ref msg);
        }
    }

    private static bool IsFullscreen()
    {
        int state;
        if (Native.SHQueryUserNotificationState(out state) == 0)
            return state == Native.QUNS_RUNNING_D3D_FULL_SCREEN;
        return false;
    }

    private void Simulate(float dt)
    {
        time += dt;
        UpdateWind(dt);

        surfaceTick++;
        if (surfaceTick >= 5)
        {
            surfaceTick = 0;
            RefreshSurfaces();
        }

        UpdateFlakes(dt);
        UpdateParticles(dt);
        UpdateDust(dt);
        UpdateSnowman();
        UpdateCursor(dt);
        SmoothDrifts();
    }

    private void UpdateWind(float dt)
    {
        if (gust > 0)
        {
            gust -= dt;
        }
        else if (rng.NextDouble() < dt / 22.0)
        {
            gust = 1.5f + (float)rng.NextDouble() * 3.5f;
            gustDir = rng.NextDouble() < 0.5 ? -1f : 1f;
        }

        float target = (float)(Math.Sin(time * 0.11) * 16 + Math.Sin(time * 0.037 + 2.0) * 24);
        if (gust > 0) target += gustDir * (80f + 40f * (float)Math.Sin(time * 1.7));
        if (NowMs < blizzardUntil) target *= 2.1f;
        wind += (target - wind) * Math.Min(1f, dt * 0.7f);
    }

    private int TargetFlakes()
    {
        float area = bounds.Width * bounds.Height;
        int target = (int)(area / 6000f * Rate);
        if (target < 30) target = 30;
        if (target > 1800) target = 1800;
        return target;
    }

    private void SpawnFlake(bool initial)
    {
        Flake f = new Flake();
        f.X = bounds.Left + (float)rng.NextDouble() * bounds.Width;
        f.Y = initial
            ? bounds.Top - (float)rng.NextDouble() * bounds.Height
            : bounds.Top - 10 - (float)rng.NextDouble() * 80;
        f.Size = 0.8f + (float)rng.NextDouble() * 1.9f;
        f.VY = 35f + f.Size * 48f + (float)rng.NextDouble() * 25f;
        f.Phase = (float)rng.NextDouble() * 6.283f;
        f.Age = (float)rng.NextDouble() * 10f;
        flakes.Add(f);
    }

    private void UpdateFlakes(float dt)
    {
        int target = TargetFlakes();
        if (flakes.Count < target)
        {
            spawnAccum += dt * (90.0 + 190.0 * Rate);
            while (spawnAccum >= 1.0 && flakes.Count < target)
            {
                spawnAccum -= 1.0;
                SpawnFlake(false);
            }
        }
        else if (flakes.Count > target + 40)
        {
            flakes.RemoveRange(target, flakes.Count - target);
        }

        if (flakes.Count == 0 && target > 0)
        {
            int initial = Math.Min(target, 500);
            for (int i = 0; i < initial; i++) SpawnFlake(true);
        }

        for (int i = flakes.Count - 1; i >= 0; i--)
        {
            Flake f = flakes[i];
            float oldY = f.Y;
            f.Age += dt;
            float sway = (float)Math.Sin(f.Age * 2.1 + f.Phase) * 11f;
            f.X += (wind * (0.3f + f.Size * 0.3f) + sway) * dt;
            f.Y += f.VY * dt;

            if (f.X < bounds.Left - 40) f.X = bounds.Right + 30;
            else if (f.X > bounds.Right + 40) f.X = bounds.Left - 30;

            if (f.Y > bounds.Bottom + 30)
            {
                flakes.RemoveAt(i);
                continue;
            }

            Surface hit = null;
            float hitY = 0f;
            float bottom = f.Y + f.Size;
            foreach (var s in surfaces.Values)
            {
                if (s.H == null) continue;
                if (f.X < s.Rect.Left || f.X > s.Rect.Right) continue;
                float line = s.Rect.Top - (s.Hang ? 0f : s.HeightAt(f.X));
                if (oldY + f.Size <= line + 1f && bottom >= line)
                {
                    if (hit == null || line < hitY - 0.5f ||
                        (Math.Abs(line - hitY) <= 0.5f && s.Z < hit.Z))
                    {
                        hit = s;
                        hitY = line;
                    }
                }
            }

            if (hit != null)
            {
                Deposit(hit, f.X, 0.45f + f.Size * 0.5f);
                flakes.RemoveAt(i);
            }
        }
    }

    private float MaxDrift()
    {
        float m = 26f + Rate * 7f;
        if (m > 48f) m = 48f;
        return m;
    }

    private void Deposit(Surface s, float x, float amount)
    {
        if (s.H == null) return;
        int i = (int)((x - s.Rect.Left) / s.Cell);
        if (i < 0 || i >= s.H.Length) return;
        float max = MaxDrift();
        s.H[i] = Math.Min(max, s.H[i] + amount);
        if (i > 0) s.H[i - 1] = Math.Min(max, s.H[i - 1] + amount * 0.35f);
        if (i + 1 < s.H.Length) s.H[i + 1] = Math.Min(max, s.H[i + 1] + amount * 0.35f);
    }

    private void SmoothDrifts()
    {
        float max = MaxDrift();
        foreach (var s in surfaces.Values)
        {
            if (s.H == null || s.H.Length < 3) continue;
            float[] h = s.H;
            for (int i = 0; i < h.Length; i++)
            {
                float left = h[i > 0 ? i - 1 : i];
                float right = h[i + 1 < h.Length ? i + 1 : i];
                float avg = (left + h[i] + right) / 3f;
                float v = h[i] + (avg - h[i]) * 0.1f;
                if (v > max) v = max;
                h[i] = v;
            }
        }
    }

    private void UpdateParticles(float dt)
    {
        for (int i = particles.Count - 1; i >= 0; i--)
        {
            Particle p = particles[i];
            float oldY = p.Y;
            p.Life -= dt;
            p.VY += 760f * dt;
            p.X += (p.VX + wind * 0.35f) * dt;
            p.Y += p.VY * dt;

            if (p.SourceGrace > 0) p.SourceGrace -= dt;
            bool landed = false;
            if (p.VY > 0)
            {
                foreach (var s in surfaces.Values)
                {
                    if (s.H == null) continue;
                    if (s == p.Source && p.SourceGrace > 0) continue;
                    if (p.X < s.Rect.Left || p.X > s.Rect.Right) continue;
                    float line = s.Rect.Top - (s.Hang ? 0f : s.HeightAt(p.X));
                    if (oldY <= line && p.Y >= line)
                    {
                        Deposit(s, p.X, p.Size * 0.35f);
                        landed = true;
                        break;
                    }
                }
            }

            if (landed || p.Life <= 0 || p.Y > bounds.Bottom + 40 ||
                p.X < bounds.Left - 200 || p.X > bounds.Right + 200)
            {
                particles.RemoveAt(i);
            }
        }
    }

    private void UpdateDust(float dt)
    {
        for (int i = dust.Count - 1; i >= 0; i--)
        {
            Particle p = dust[i];
            p.Life -= dt;
            p.VY += 240f * dt;
            p.X += p.VX * dt;
            p.Y += p.VY * dt;
            if (p.Life <= 0) dust.RemoveAt(i);
        }
    }

    private void RefreshSurfaces()
    {
        var found = new Dictionary<long, Surface>();
        int zCounter = 0;

        Native.EnumWindows(delegate(IntPtr hWnd, IntPtr lParam)
        {
            string cls = GetClassName(hWnd);
            if (cls == "Shell_TrayWnd" || cls == "Shell_SecondaryTrayWnd")
            {
                Native.RECT tr;
                if (Native.GetWindowRect(hWnd, out tr) && tr.Right - tr.Left > 100)
                {
                    long key = hWnd.ToInt64();
                    Surface ts = new Surface();
                    ts.Key = key;
                    ts.Hwnd = hWnd;
                    ts.IsTaskbar = true;
                    ts.Z = zCounter++;
                    ts.Rect = new Rectangle(tr.Left, tr.Top, tr.Right - tr.Left, tr.Bottom - tr.Top);
                    found[key] = ts;
                }
                return true;
            }

            Rectangle rect;
            if (!TryGetSurfaceRect(hWnd, out rect)) return true;
            long k = hWnd.ToInt64();
            Surface s = new Surface();
            s.Key = k;
            s.Hwnd = hWnd;
            s.Rect = rect;
            s.Z = zCounter++;
            found[k] = s;
            return true;
        }, IntPtr.Zero);

        var removed = new List<Surface>();
        foreach (var kv in surfaces)
            if (!found.ContainsKey(kv.Key)) removed.Add(kv.Value);

        foreach (var s in removed)
        {
            if (s.Volume() > 1.5f) Shed(s, 1f, s.VelocityX);
            surfaces.Remove(s.Key);
        }

        long now = NowMs;
        foreach (var kv in found)
        {
            Surface fresh = kv.Value;
            Surface s;
            if (surfaces.TryGetValue(kv.Key, out s))
            {
                s.Rect = fresh.Rect;
                s.Hwnd = fresh.Hwnd;
                s.IsTaskbar = fresh.IsTaskbar;
                s.Z = fresh.Z;
            }
            else
            {
                s = fresh;
                surfaces[kv.Key] = s;
            }
            s.Hang = s.Rect.Top <= bounds.Top + 2;
            s.EnsureWidth();

            Point center = new Point(s.Rect.Left + s.Rect.Width / 2, s.Rect.Top + s.Rect.Height / 2);
            if (s.LastMoveMs != 0 && !s.IsTaskbar)
            {
                int dx = center.X - s.LastCenter.X;
                int dy = center.Y - s.LastCenter.Y;
                long dtms = Math.Max(1, now - s.LastMoveMs);
                s.VelocityX = dx * 1000f / dtms;

                if (Math.Abs(dx) > 2)
                {
                    int dir = Math.Sign(dx);
                    if (s.Direction != 0 && dir != s.Direction)
                    {
                        s.Flips++;
                        s.LastFlipMs = now;
                    }
                    s.Direction = dir;
                }

                s.Shaking = s.Flips >= 3 && (now - s.LastFlipMs) < 900;
                if (now - s.LastFlipMs > 1300) s.Flips = 0;

                if (s.Shaking) Shed(s, 0.24f, s.VelocityX);
                else if (Math.Abs(s.VelocityX) > 1100 && Math.Abs(dy) < 80) Shed(s, 0.035f, s.VelocityX);
            }
            s.LastCenter = center;
            s.LastMoveMs = now;
        }
    }

    private bool TryGetSurfaceRect(IntPtr hWnd, out Rectangle rect)
    {
        rect = Rectangle.Empty;
        if (overlay != null && hWnd == overlay.Handle) return false;
        if (!Native.IsWindowVisible(hWnd) || Native.IsIconic(hWnd)) return false;

        int cloaked = 0;
        Native.DwmGetWindowAttribute(hWnd, Native.DWMWA_CLOAKED, out cloaked, sizeof(int));
        if (cloaked != 0) return false;

        int ex = Native.GetWindowLong(hWnd, Native.GWL_EXSTYLE);
        bool tool = (ex & Native.WS_EX_TOOLWINDOW) != 0;
        bool app = (ex & Native.WS_EX_APPWINDOW) != 0;
        if (tool && !app) return false;
        if (Native.GetWindowTextLength(hWnd) == 0) return false;

        string cls = GetClassName(hWnd);
        if (cls == "Progman" || cls == "WorkerW" || cls == "SnowDeskOverlayClass" ||
            cls == "Shell_InputSwitchTopLevelWnd" || cls == "ForegroundStaging") return false;

        Native.RECT r;
        if (Native.DwmGetWindowAttribute(hWnd, Native.DWMWA_EXTENDED_FRAME_BOUNDS,
                out r, Marshal.SizeOf(typeof(Native.RECT))) != 0)
        {
            if (!Native.GetWindowRect(hWnd, out r)) return false;
        }
        if (r.Right - r.Left < 90 || r.Bottom - r.Top < 45) return false;
        if (r.Right < bounds.Left || r.Left > bounds.Right || r.Bottom < bounds.Top || r.Top > bounds.Bottom)
            return false;

        rect = new Rectangle(r.Left, r.Top, r.Right - r.Left, r.Bottom - r.Top);
        return true;
    }

    private static string GetClassName(IntPtr hWnd)
    {
        StringBuilder sb = new StringBuilder(128);
        Native.GetClassName(hWnd, sb, sb.Capacity);
        return sb.ToString();
    }

    private void Shed(Surface s, float fraction, float vx)
    {
        if (s.H == null) return;
        float[] before = (float[])s.H.Clone();
        float removedTotal = 0f;
        for (int i = 0; i < s.H.Length; i++)
        {
            if (s.H[i] > 0.15f)
            {
                float rem = s.H[i] * fraction;
                s.H[i] -= rem;
                removedTotal += rem;
            }
        }
        if (removedTotal < 0.8f) return;

        int count = Math.Min(240, (int)(removedTotal * 0.45f) + 6);
        for (int n = 0; n < count; n++)
        {
            if (particles.Count > 1500) break;
            float x = s.Rect.Left + (float)rng.NextDouble() * s.Rect.Width;
            int idx = (int)((x - s.Rect.Left) / s.Cell);
            if (idx < 0) idx = 0;
            if (idx >= before.Length) idx = before.Length - 1;
            float h = before[idx];
            Particle p = new Particle();
            p.X = x;
            p.Y = s.Rect.Top + (s.Hang ? h : -h) + (s.Hang ? 1f : -1f) * (float)rng.NextDouble() * 4f;
            p.VX = vx * 0.35f + (float)(rng.NextDouble() * 280 - 140);
            p.VY = (float)(rng.NextDouble() * 150 - 20);
            p.Size = 1.6f + (float)rng.NextDouble() * 3.2f;
            p.Life = 2.5f + (float)rng.NextDouble() * 2.5f;
            p.MaxLife = p.Life;
            p.Source = s;
            p.SourceGrace = 0.5f;
            particles.Add(p);
            shedSpawns++;
        }
    }

    private void UpdateCursor(float dt)
    {
        Native.POINT pt;
        if (!Native.GetCursorPos(out pt)) return;
        if (!cursorSeen)
        {
            lastCursor = new Point(pt.X, pt.Y);
            cursorSeen = true;
            return;
        }

        float dx = pt.X - lastCursor.X;
        float dy = pt.Y - lastCursor.Y;
        float dist = (float)Math.Sqrt(dx * dx + dy * dy);
        lastCursor = new Point(pt.X, pt.Y);
        if (dist < 1f) return;

        float strength = Math.Min(1.6f, 0.35f + dist / 18f);
        foreach (var s in surfaces.Values)
        {
            if (s.H == null) continue;
            if (pt.X < s.Rect.Left - 20 || pt.X > s.Rect.Right + 20) continue;
            if (s.Hang)
            {
                if (pt.Y < s.Rect.Top - 16 || pt.Y > s.Rect.Top + 70) continue;
            }
            else
            {
                if (pt.Y < s.Rect.Top - 70 || pt.Y > s.Rect.Top + 16) continue;
            }
            Carve(s, pt.X, strength);
        }

        if (snowman != null)
        {
            Surface s = snowman.Surface;
            float baseY = s.Rect.Top - s.HeightAt(snowman.X);
            if (Math.Abs(pt.X - snowman.X) < 20 * snowman.Scale &&
                pt.Y > baseY - 52 * snowman.Scale && pt.Y < baseY + 8)
            {
                ScatterSnowman();
            }
        }
    }

    private void Carve(Surface s, float x, float strength)
    {
        float radius = 19f;
        int i0 = Math.Max(0, (int)((x - radius - s.Rect.Left) / s.Cell));
        int i1 = Math.Min(s.H.Length - 1, (int)((x + radius - s.Rect.Left) / s.Cell));
        bool madeDust = false;
        for (int i = i0; i <= i1; i++)
        {
            float cx = s.Rect.Left + i * s.Cell;
            float d = Math.Abs(cx - x);
            if (d > radius) continue;
            float falloff = 1f - d / radius;
            float remove = Math.Min(s.H[i], (1.6f + s.H[i] * 0.32f) * falloff * strength);
            if (remove > 0.05f)
            {
                s.H[i] -= remove;
                if (!madeDust && remove > 0.4f)
                {
                    madeDust = true;
                    for (int n = 0; n < 4; n++)
                    {
                        Particle p = new Particle();
                        p.X = cx;
                        p.Y = s.Rect.Top + (s.Hang ? s.H[i] + 2 : -s.H[i] - 2);
                        p.VX = (float)(rng.NextDouble() * 150 - 75);
                        p.VY = (float)(rng.NextDouble() * -110 - 15);
                        p.Size = 0.8f + (float)rng.NextDouble() * 1.6f;
                        p.Life = 0.35f + (float)rng.NextDouble() * 0.45f;
                        p.MaxLife = p.Life;
                        p.Dust = true;
                        dust.Add(p);
                    }
                }
            }
        }
    }

    private void UpdateSnowman()
    {
        long now = NowMs;
        if (snowman == null)
        {
            if (now < nextSnowmanAt) return;
            int tbSeen = 0;
            int tbDeep = 0;
            float bestSeen = 0;
            string vols = "";
            foreach (var s in surfaces.Values)
            {
                if (!s.IsTaskbar || s.H == null) continue;
                tbSeen++;
                float vol = s.Volume();
                vols += " " + vol.ToString("0");
                if (vol < 500f) continue;
                float spotX = 0f;
                bool foundSpot = false;
                float bestH = 5f;
                for (float x = s.Rect.Left + s.Rect.Width * 0.15f;
                     x < s.Rect.Left + s.Rect.Width * 0.88f; x += 5f)
                {
                    float h = s.HeightAt(x);
                    if (h > bestH) { bestH = h; spotX = x; foundSpot = true; }
                }
                if (bestH > bestSeen) bestSeen = bestH;
                if (!foundSpot) continue;
                tbDeep++;
                snowman = new Snowman();
                snowman.Surface = s;
                snowman.X = spotX;
                snowman.Scale = 0.85f + (float)rng.NextDouble() * 0.35f;
                snowmanSpawns++;
                snowmanEvent = "spawned at " + spotX;
                break;
            }
            if (snowman == null)
                snowmanEvent = "scan tb=" + tbSeen + " deep=" + tbDeep +
                    " best=" + bestSeen.ToString("0.0") + " vols=" + vols;
        }
        else
        {
            Surface s = snowman.Surface;
            if (!surfaces.ContainsValue(s) || s.H == null || s.HeightAt(snowman.X) < 3f)
            {
                snowmanEvent = "removed: contains=" + surfaces.ContainsValue(s) +
                    " h=" + (s.H == null ? -1 : s.HeightAt(snowman.X));
                snowman = null;
                snowmanRemovals++;
                nextSnowmanAt = now + 15000;
            }
        }
    }

    private void ScatterSnowman()
    {
        if (snowman == null) return;
        Surface s = snowman.Surface;
        float baseY = s.Rect.Top - s.HeightAt(snowman.X);
        for (int n = 0; n < 16; n++)
        {
            Particle p = new Particle();
            p.X = snowman.X + (float)(rng.NextDouble() * 24 - 12);
            p.Y = baseY - (float)rng.NextDouble() * 40;
            p.VX = (float)(rng.NextDouble() * 260 - 130);
            p.VY = (float)(rng.NextDouble() * -160 - 20);
            p.Size = 1.8f + (float)rng.NextDouble() * 3.2f;
            p.Life = 1.5f + (float)rng.NextDouble() * 2f;
            p.MaxLife = p.Life;
            particles.Add(p);
        }
        snowman = null;
        snowmanRemovals++;
        snowmanEvent = "scattered by cursor";
        nextSnowmanAt = NowMs + 25000;
    }

    private void Render(Graphics g)
    {
        float ox = bounds.Left;
        float oy = bounds.Top;

        foreach (var f in flakes)
        {
            int bi = (int)((0.35f + 0.65f * (f.Size / 2.7f)) * 19f);
            if (bi < 0) bi = 0;
            if (bi > 19) bi = 19;
            float x = f.X - ox;
            float y = f.Y - oy;
            float r = f.Size;
            g.FillEllipse(flakeBrushes[bi], x - r, y - r, r * 2f, r * 2f);
            if (r > 2.05f)
            {
                Pen pen = flakePens[bi];
                float l = r * 1.7f;
                g.DrawLine(pen, x - l, y, x + l, y);
                g.DrawLine(pen, x, y - l, x, y + l);
                float d = l * 0.65f;
                g.DrawLine(pen, x - d, y - d, x + d, y + d);
                g.DrawLine(pen, x - d, y + d, x + d, y - d);
            }
        }

        foreach (var s in surfaces.Values)
            DrawDrift(g, s, ox, oy);

        foreach (var p in particles)
        {
            int bi = (int)(Math.Max(0f, Math.Min(1f, p.Life / 0.6f)) * 15f);
            float r = p.Size;
            g.FillEllipse(particleBrushes[bi], p.X - ox - r, p.Y - oy - r, r * 2f, r * 2f);
        }

        foreach (var p in dust)
        {
            int bi = (int)(Math.Max(0f, Math.Min(1f, p.Life / p.MaxLife)) * 15f);
            float r = p.Size;
            g.FillEllipse(dustBrushes[bi], p.X - ox - r, p.Y - oy - r, r * 2f, r * 2f);
        }

        if (snowman != null) DrawSnowman(g, ox, oy);
    }

    private void DrawDrift(Graphics g, Surface s, float ox, float oy)
    {
        if (s.H == null || s.H.Length < 2) return;
        float max = 0f;
        for (int i = 0; i < s.H.Length; i++) if (s.H[i] > max) max = s.H[i];
        if (max < 0.35f) return;

        int n = s.H.Length;
        float dir = s.Hang ? 1f : -1f;
        PointF[] profile = new PointF[n];
        for (int i = 0; i < n; i++)
        {
            float x = s.Rect.Left + i * s.Cell;
            profile[i] = new PointF(x - ox, s.Rect.Top + dir * s.H[i] - oy);
        }

        float baseY = s.Rect.Top + (s.Hang ? -1 : 1) - oy;
        PointF leftBase = new PointF(s.Rect.Left - ox, baseY);
        PointF rightBase = new PointF(s.Rect.Right - ox, baseY);

        using (GraphicsPath path = new GraphicsPath())
        {
            path.StartFigure();
            path.AddLine(leftBase, profile[0]);
            if (n >= 3) path.AddCurve(profile, 0.4f);
            else path.AddLine(profile[0], profile[1]);
            path.AddLine(profile[n - 1], rightBase);
            path.CloseFigure();

            RectangleF rect = new RectangleF(s.Rect.Left - ox,
                s.Hang ? s.Rect.Top - 1 - oy : s.Rect.Top - max - 2 - oy,
                Math.Max(1, s.Rect.Width), max + 4);
            using (LinearGradientBrush brush = new LinearGradientBrush(rect,
                Color.FromArgb(255, 255, 255, 255), Color.FromArgb(255, 211, 229, 243), 90f))
            {
                g.FillPath(brush, path);
            }
            g.DrawPath(driftPen, path);
        }
    }

    private void DrawSnowman(Graphics g, float ox, float oy)
    {
        Surface s = snowman.Surface;
        float baseY = s.Rect.Top - s.HeightAt(snowman.X);
        float x = snowman.X - ox;
        float y = baseY - oy;
        float sc = snowman.Scale;

        using (SolidBrush white = new SolidBrush(Color.FromArgb(255, 252, 253, 255)))
        using (Pen outline = new Pen(Color.FromArgb(120, 168, 196, 222), 1f))
        using (SolidBrush coal = new SolidBrush(Color.FromArgb(255, 38, 46, 58)))
        using (SolidBrush carrot = new SolidBrush(Color.FromArgb(255, 238, 132, 44)))
        using (Pen stick = new Pen(Color.FromArgb(255, 104, 74, 52), 1.4f))
        {
            g.FillEllipse(white, x - 11 * sc, y - 21 * sc, 22 * sc, 21 * sc);
            g.DrawEllipse(outline, x - 11 * sc, y - 21 * sc, 22 * sc, 21 * sc);
            g.FillEllipse(white, x - 8 * sc, y - 34 * sc, 16 * sc, 16 * sc);
            g.DrawEllipse(outline, x - 8 * sc, y - 34 * sc, 16 * sc, 16 * sc);
            g.FillEllipse(white, x - 6 * sc, y - 45 * sc, 12 * sc, 12 * sc);
            g.DrawEllipse(outline, x - 6 * sc, y - 45 * sc, 12 * sc, 12 * sc);

            g.DrawLine(stick, x - 7 * sc, y - 29 * sc, x - 17 * sc, y - 37 * sc);
            g.DrawLine(stick, x + 7 * sc, y - 29 * sc, x + 17 * sc, y - 38 * sc);

            g.FillEllipse(coal, x - 3.4f * sc, y - 42 * sc, 1.7f * sc, 1.9f * sc);
            g.FillEllipse(coal, x + 1.7f * sc, y - 42 * sc, 1.7f * sc, 1.9f * sc);
            g.FillEllipse(coal, x - 1.4f * sc, y - 29 * sc, 1.8f * sc, 1.8f * sc);
            g.FillEllipse(coal, x - 1.4f * sc, y - 24 * sc, 1.8f * sc, 1.8f * sc);

            PointF[] nose = new PointF[] {
                new PointF(x + 5 * sc, y - 39.5f * sc),
                new PointF(x + 13 * sc, y - 38 * sc),
                new PointF(x + 5 * sc, y - 37.5f * sc) };
            g.FillPolygon(carrot, nose);

            g.DrawArc(stick, x - 3 * sc, y - 39 * sc, 6 * sc, 4 * sc, 15, 150);

            g.FillRectangle(coal, x - 7.5f * sc, y - 48 * sc, 15 * sc, 2.4f * sc);
            g.FillRectangle(coal, x - 4.8f * sc, y - 56 * sc, 9.6f * sc, 8.5f * sc);
        }
    }

    // ---- test hooks -------------------------------------------------

    public float DebugVolume(IntPtr hwnd)
    {
        lock (Sync)
        {
            Surface s;
            return surfaces.TryGetValue(hwnd.ToInt64(), out s) ? s.Volume() : -1f;
        }
    }

    public bool DebugHasSurface(IntPtr hwnd)
    {
        lock (Sync) { return surfaces.ContainsKey(hwnd.ToInt64()); }
    }

    public Surface DebugFindTaskbar()
    {
        lock (Sync)
        {
            foreach (var s in surfaces.Values) if (s.IsTaskbar) return s;
            return null;
        }
    }

    public float DebugVolume(Surface s)
    {
        if (s == null) return -1f;
        lock (Sync) { return s.Volume(); }
    }

    public float DebugVolumeInRange(Surface s, float x1, float x2)
    {
        if (s == null) return -1f;
        lock (Sync) { return s.VolumeInRange(x1, x2); }
    }

    public void DebugAddSnow(Surface s, float amount)
    {
        if (s == null) return;
        lock (Sync)
        {
            if (s.H == null) return;
            float max = MaxDrift();
            for (int i = 0; i < s.H.Length; i++)
                s.H[i] = Math.Min(max, s.H[i] + amount);
        }
    }

    public void DebugAddSnow(IntPtr hwnd, float amount)
    {
        lock (Sync)
        {
            Surface s;
            if (surfaces.TryGetValue(hwnd.ToInt64(), out s)) DebugAddSnow(s, amount);
        }
    }

    public int DebugSurfaceCount()
    {
        lock (Sync) { return surfaces.Count; }
    }

    public string DebugSnowmanInfo()
    {
        lock (Sync)
        {
            var sb = new System.Text.StringBuilder();
            sb.Append("active=").Append(snowman != null)
              .Append(" nextIn=").Append(nextSnowmanAt - NowMs)
              .Append(" spawns=").Append(snowmanSpawns)
              .Append(" removals=").Append(snowmanRemovals)
              .Append(" last=").Append(snowmanEvent)
              .Append(" taskbars:");
            foreach (var s in surfaces.Values)
            {
                if (!s.IsTaskbar) continue;
                float maxX = -1, maxH = 0;
                for (float x = s.Rect.Left; x <= s.Rect.Right; x += 9f)
                {
                    float h = s.HeightAt(x);
                    if (h > maxH) { maxH = h; maxX = x; }
                }
                float scanMax = 0;
                for (float x = s.Rect.Left + s.Rect.Width * 0.18f;
                     x < s.Rect.Left + s.Rect.Width * 0.86f; x += 9f)
                    if (s.HeightAt(x) > scanMax) scanMax = s.HeightAt(x);
                sb.Append(" [vol=").Append(s.Volume().ToString("0"))
                  .Append(" maxH=").Append(maxH.ToString("0.0")).Append(" at " + maxX + ")")
                  .Append(" scanMax=").Append(scanMax.ToString("0.0")).Append(" rect=" + s.Rect + "]");
            }
            return sb.ToString();
        }
    }

    public bool DebugSnowmanActive
    {
        get { lock (Sync) { return snowman != null; } }
    }

    public Point DebugSnowmanBase
    {
        get
        {
            lock (Sync)
            {
                if (snowman == null) return Point.Empty;
                return new Point((int)snowman.X,
                    (int)(snowman.Surface.Rect.Top - snowman.Surface.HeightAt(snowman.X)));
            }
        }
    }

    public string DebugHeights(IntPtr hwnd)
    {
        lock (Sync)
        {
            Surface s;
            if (!surfaces.TryGetValue(hwnd.ToInt64(), out s) || s.H == null) return "none";
            var sb = new System.Text.StringBuilder();
            float max = 0;
            for (int i = 0; i < s.H.Length; i++) if (s.H[i] > max) max = s.H[i];
            sb.Append("max=").Append(max.ToString("0.0")).Append(" n=").Append(s.H.Length).Append(" [");
            for (int i = 0; i < s.H.Length; i += Math.Max(1, s.H.Length / 24))
                sb.Append(s.H[i].ToString("0.0")).Append(' ');
            sb.Append(']');
            return sb.ToString();
        }
    }

    public Rectangle DebugRect(IntPtr hwnd)
    {
        lock (Sync)
        {
            Surface s;
            return surfaces.TryGetValue(hwnd.ToInt64(), out s) ? s.Rect : Rectangle.Empty;
        }
    }

    public List<Rectangle> DebugSurfaceRects()
    {
        lock (Sync)
        {
            var list = new List<Rectangle>();
            foreach (var s in surfaces.Values)
                if (!s.IsTaskbar) list.Add(s.Rect);
            return list;
        }
    }

    public List<IntPtr> DebugSurfaceWindows()
    {
        lock (Sync)
        {
            var list = new List<IntPtr>();
            foreach (var s in surfaces.Values)
                if (!s.IsTaskbar) list.Add(s.Hwnd);
            return list;
        }
    }
}