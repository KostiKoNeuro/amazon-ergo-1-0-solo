using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

internal sealed class TrayController
{
    private readonly SnowEngine engine;
    private readonly NotifyIcon icon;
    private readonly ContextMenuStrip menu;
    private readonly Timer statusTimer;

    public bool ExitRequested { get; private set; }

    public List<string> MenuItemTexts
    {
        get
        {
            var list = new List<string>();
            foreach (ToolStripItem item in menu.Items)
                if (!(item is ToolStripSeparator)) list.Add(item.Text);
            return list;
        }
    }

    public TrayController(SnowEngine engine)
    {
        this.engine = engine;

        menu = new ContextMenuStrip();
        ToolStripItem more = menu.Items.Add("More snow");
        more.Click += delegate { engine.MoreSnow(); UpdateStatus(); };
        ToolStripItem less = menu.Items.Add("Less snow");
        less.Click += delegate { engine.LessSnow(); UpdateStatus(); };
        menu.Items.Add(new ToolStripSeparator());
        ToolStripItem exit = menu.Items.Add("Exit");
        exit.Click += delegate { RequestExit(); };

        icon = new NotifyIcon();
        icon.Icon = CreateSnowflakeIcon();
        icon.Text = "SnowDesk";
        icon.ContextMenuStrip = menu;
        icon.Visible = true;
        icon.DoubleClick += delegate { engine.Blizzard(); UpdateStatus(); };
        icon.ShowBalloonTip(5000, "SnowDesk",
            "Snow piles up on your windows. Grab one and shake it!\nDouble-click me for a blizzard.",
            ToolTipIcon.Info);

        statusTimer = new Timer();
        statusTimer.Interval = 2000;
        statusTimer.Tick += delegate { UpdateStatus(); };
        statusTimer.Start();
    }

    private void UpdateStatus()
    {
        try { icon.Text = engine.StatusText; } catch { }
    }

    public void RequestExit()
    {
        if (ExitRequested) return;
        ExitRequested = true;
        try { statusTimer.Stop(); } catch { }
        try { icon.Visible = false; } catch { }
        try { icon.Dispose(); } catch { }
        try { menu.Dispose(); } catch { }
        Application.Exit();
    }

    private static Icon CreateSnowflakeIcon()
    {
        Bitmap bmp = new Bitmap(32, 32, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
        using (Graphics g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Color.Transparent);
            float c = 16f;
            using (Pen halo = new Pen(Color.FromArgb(70, 140, 200, 245), 5f))
            using (Pen pen = new Pen(Color.FromArgb(255, 214, 238, 255), 2.4f))
            {
                pen.StartCap = LineCap.Round;
                pen.EndCap = LineCap.Round;
                for (int i = 0; i < 6; i++)
                {
                    double a = Math.PI * i / 3.0;
                    float dx = (float)Math.Cos(a);
                    float dy = (float)Math.Sin(a);
                    PointF p1 = new PointF(c + dx * 3f, c + dy * 3f);
                    PointF p2 = new PointF(c + dx * 13f, c + dy * 13f);
                    g.DrawLine(halo, p1, p2);
                    g.DrawLine(pen, p1, p2);

                    double a1 = a + 0.55;
                    double a2 = a - 0.55;
                    PointF b = new PointF(c + dx * 9f, c + dy * 9f);
                    PointF b1 = new PointF(b.X + (float)Math.Cos(a1) * 4.5f, b.Y + (float)Math.Sin(a1) * 4.5f);
                    PointF b2 = new PointF(b.X + (float)Math.Cos(a2) * 4.5f, b.Y + (float)Math.Sin(a2) * 4.5f);
                    g.DrawLine(pen, b, b1);
                    g.DrawLine(pen, b, b2);
                }
            }
            using (SolidBrush center = new SolidBrush(Color.FromArgb(255, 235, 248, 255)))
                g.FillEllipse(center, c - 2.4f, c - 2.4f, 4.8f, 4.8f);
        }
        IntPtr hicon = bmp.GetHicon();
        Icon icon = Icon.FromHandle(hicon);
        return (Icon)icon.Clone();
    }
}