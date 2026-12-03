using DynamicIsland.Services;

namespace DynamicIsland;

public static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        // Hook/CLI mode: forward an agent event to the running island and exit without UI.
        if (args.Length > 0 && args[0] is "hook" or "agent")
            return AgentCli.Run(args);

        // DynamicIsland.exe send <files>: the running island offers them to the paired phone
        if (args.Length > 1 && args[0] == "send")
            return SendPipe.Run(args[1..]);

        if (args.Length > 1 && args[0] == "--snapshot")
        {
            var devApp = new App { SnapshotFolder = args[1] };
            devApp.InitializeComponent();
            return devApp.Run();
        }

        if (args.Length > 1 && args[0] == "--record")
        {
            var recordApp = new App { RecordFolder = args[1] };
            recordApp.InitializeComponent();
            return recordApp.Run();
        }

        // dev tool: approves every step by itself, so only with DI_DEV=1 (never from a link or a shortcut someone made)
        if (args.Length > 2 && args[0] == "--try-computer" && Environment.GetEnvironmentVariable("DI_DEV") == "1")
        {
            var tryApp = new App { ComputerTask = args[1], ComputerFolder = args[2] };
            tryApp.InitializeComponent();
            return tryApp.Run();
        }

        if (args.Length > 1 && args[0] == "--perf")
        {
            var perfApp = new App { PerfFolder = args[1] };
            perfApp.InitializeComponent();
            return perfApp.Run();
        }

        if (args.Length > 0 && args[0] == "--uninstall")
        {
            Installer.Uninstall();
            return 0;
        }

        if (args.Length > 0 && args[0] == "--install")
        {
            var exe = Installer.Install();
            App.RefreshCopilotHooks(exe);
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(exe, "--replace") { UseShellExecute = true });
            return 0;
        }

        // Started from a downloaded release by the running island, which then quits: wait for it, install over it.
        if (args.Length > 0 && args[0] == "--update")
        {
            using (var old = new Mutex(false, @"Local\DynamicIsland.SingleInstance"))
            {
                try { if (old.WaitOne(TimeSpan.FromSeconds(20))) old.ReleaseMutex(); }
                catch (AbandonedMutexException) { }
            }
            var exe = Installer.Install();
            App.RefreshCopilotHooks(exe);
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(exe, "--replace") { UseShellExecute = true });
            return 0;
        }

        // A crash .NET can't catch (stack overflow) leaves no trace in the log: the island runs with a crash dump switched
        // on, written next to the settings, so the cause can be read later. The variable has to exist before the runtime
        // starts, hence one relaunch (a few hundred ms, only at start).
        if (Environment.GetEnvironmentVariable("DOTNET_DbgEnableMiniDump") != "1" && Environment.ProcessPath is { } self
            && Environment.GetEnvironmentVariable("DI_NO_CRASH_DUMP") != "1")
        {
            try
            {
                var folder = CrashDumps.Folder;
                Directory.CreateDirectory(folder);
                var start = new System.Diagnostics.ProcessStartInfo(self) { UseShellExecute = false };
                foreach (var arg in args) start.ArgumentList.Add(arg);
                start.Environment["DOTNET_DbgEnableMiniDump"] = "1";
                start.Environment["DOTNET_DbgMiniDumpType"] = "1";
                start.Environment["DOTNET_DbgMiniDumpName"] = Path.Combine(folder, "ilha-%p.dmp");
                System.Diagnostics.Process.Start(start)?.Dispose();
                return 0;
            }
            catch { } // can't relaunch: run without the dump
        }

        using var mutex = new Mutex(true, @"Local\DynamicIsland.SingleInstance", out var isFirst);
        if (!isFirst)
        {
            // Relaunched by the installer: wait for the old copy to exit.
            if (!args.Contains("--replace")) return 0;
            try { if (!mutex.WaitOne(TimeSpan.FromSeconds(15))) return 0; }
            catch (AbandonedMutexException) { }
        }

        var app = new App();
        app.InitializeComponent();
        return app.Run();
    }
}
