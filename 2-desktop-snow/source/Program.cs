using System;
using System.Threading;
using System.Windows.Forms;

internal static class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        bool selfTest = Array.IndexOf(args, "--selftest") >= 0;

        try { Native.SetProcessDpiAwarenessContext(Native.PER_MONITOR_DPI_AWARE_V2); } catch { }
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);

        bool createdNew;
        using (Mutex mutex = new Mutex(true, "SnowDesk.SingleInstance.6f3a1c82", out createdNew))
        {
            if (!createdNew && !selfTest) return;

            SnowEngine engine = new SnowEngine();
            TrayController tray = new TrayController(engine);
            engine.Start();

            if (selfTest)
            {
                Form host = new Form();
                host.ShowInTaskbar = false;
                host.FormBorderStyle = FormBorderStyle.None;
                host.StartPosition = FormStartPosition.Manual;
                host.Location = new System.Drawing.Point(-32000, -32000);
                host.Size = new System.Drawing.Size(8, 8);
                IntPtr forceHandle = host.Handle;

                SelfTest test = new SelfTest(engine, tray, host);
                Thread testThread = new Thread(delegate() { test.Run(); });
                testThread.IsBackground = true;
                testThread.Name = "SnowDesk self-test";
                testThread.Start();
            }

            Application.Run();
            engine.Stop();
        }
    }
}