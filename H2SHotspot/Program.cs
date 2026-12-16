using System;
using System.Threading;
using System.Windows.Forms;

namespace H2SHotspot
{
    internal static class Program
    {
        private const string MutexName = "Local\\H2SHotspot.SingleInstance";
        private const string ShowEventName = "Local\\H2SHotspot.Show";

        [STAThread]
        private static int Main(string[] args)
        {
            if (args.Length > 0)
            {
                switch (args[0].ToLowerInvariant())
                {
                    case "--hash":
                        return HashTool.Run(args);
                    case "--diag":
                        return Diagnostics.Run(args.Length > 1 ? args[1] : null);
                }
            }

            using (var mutex = new Mutex(true, MutexName, out bool createdNew))
            {
                if (!createdNew)
                {
                    // Second launch: ask the running instance to show its window instead.
                    try
                    {
                        using (var existing = EventWaitHandle.OpenExisting(ShowEventName))
                            existing.Set();
                    }
                    catch (WaitHandleCannotBeOpenedException)
                    {
                    }
                    return 0;
                }

                using (var showEvent = new EventWaitHandle(false, EventResetMode.AutoReset, ShowEventName))
                {
                    Application.EnableVisualStyles();
                    Application.SetCompatibleTextRenderingDefault(false);
                    Application.Run(new MainForm(showEvent));
                }
                GC.KeepAlive(mutex);
            }
            return 0;
        }
    }
}
