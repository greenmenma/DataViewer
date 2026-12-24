using System.Diagnostics;
using System.Runtime.InteropServices;

namespace DataViewer.Server.Hosting;

/// <summary>
/// VS のデバッグで、画面の自動ビルド（Client:WatchCommand、例：npm run build:watch）をサーバーと一緒に動かす。
/// 画面のコード（TypeScript、CSS）を直すと dist が作り直され、ブラウザーを読み込み直すと反映される。開発環境だけで動く。
/// </summary>
public sealed partial class ClientWatcher(IConfiguration configuration, IHostEnvironment environment, ILogger<ClientWatcher> logger)
    : IHostedService, IDisposable
{
    private Process? _process;

    /// <summary>自動ビルドが終わっているか（起動していなければ true）。</summary>
    public bool HasExited => _process is null || _process.HasExited;

    public Task StartAsync(CancellationToken cancellationToken)
    {
        var command = configuration["Client:WatchCommand"];
        if (!environment.IsDevelopment() || string.IsNullOrWhiteSpace(command))
        {
            return Task.CompletedTask;
        }

        if (OperatingSystem.IsWindows())
        {
            // VS がデバッグを止めるとサーバーは強制終了され、StopAsync が呼ばれない。取り残さないよう、サーバーと一緒に終わらせる
            KillChildrenWithThisProcess.Apply();
        }

        var root = Path.GetFullPath(configuration["Client:Root"] ?? "../DataViewer.Client", environment.ContentRootPath);
        var start = OperatingSystem.IsWindows()
            ? new ProcessStartInfo("cmd.exe", ["/c", command])
            : new ProcessStartInfo("/bin/sh", ["-c", command]);
        start.WorkingDirectory = root;
        start.UseShellExecute = false;
        start.RedirectStandardOutput = true;
        start.RedirectStandardError = true;
        try
        {
            _process = Process.Start(start);
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            // 画面の自動ビルドが動かなくても、F5 のときのビルドで作った画面は配れる
            LogFailed(logger, command, e.Message);
            return Task.CompletedTask;
        }

        if (_process is not null)
        {
            _process.OutputDataReceived += (_, e) => Log(e.Data);
            _process.ErrorDataReceived += (_, e) => Log(e.Data);
            _process.BeginOutputReadLine();
            _process.BeginErrorReadLine();
            LogStarted(logger, command, root);
        }

        return Task.CompletedTask;
    }

    private void Log(string? line)
    {
        if (!string.IsNullOrWhiteSpace(line))
        {
            LogOutput(logger, line);
        }
    }

    public async Task StopAsync(CancellationToken cancellationToken)
    {
        if (_process is { HasExited: false })
        {
            _process.Kill(entireProcessTree: true);
            await _process.WaitForExitAsync(cancellationToken);
        }
    }

    public void Dispose() => _process?.Dispose();

    [LoggerMessage(LogLevel.Information, "画面の自動ビルドを始めました：{Command}（{Root}）")]
    private static partial void LogStarted(ILogger logger, string command, string root);

    [LoggerMessage(LogLevel.Warning, "画面の自動ビルドを始められませんでした：{Command} {Message}")]
    private static partial void LogFailed(ILogger logger, string command, string message);

    [LoggerMessage(LogLevel.Information, "[画面のビルド] {Line}")]
    private static partial void LogOutput(ILogger logger, string line);

    /// <summary>このプロセスをジョブに入れ、このプロセスが終わると、起動した子のプロセスもすべて終わるようにする。</summary>
    private static partial class KillChildrenWithThisProcess
    {
        private const int ExtendedLimitInformation = 9;
        private const uint KillOnJobClose = 0x2000;

        // ジョブはハンドルを閉じたとき（＝このプロセスが終わったとき）に子を終わらせるため、最後まで持ち続ける
        private static nint _job;

        public static void Apply()
        {
            if (_job != 0)
            {
                return;
            }

            var job = CreateJobObject(0, null);
            var info = new ExtendedLimit { Basic = new BasicLimit { LimitFlags = KillOnJobClose } };
            if (job == 0
                || !SetInformationJobObject(job, ExtendedLimitInformation, ref info, (uint)Marshal.SizeOf<ExtendedLimit>())
                || !AssignProcessToJobObject(job, Process.GetCurrentProcess().Handle))
            {
                // できなくても動く。デバッグを止めたときに自動ビルドが残ることがあるだけ
                return;
            }

            _job = job;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct BasicLimit
        {
            public long PerProcessUserTimeLimit;
            public long PerJobUserTimeLimit;
            public uint LimitFlags;
            public nuint MinimumWorkingSetSize;
            public nuint MaximumWorkingSetSize;
            public uint ActiveProcessLimit;
            public nuint Affinity;
            public uint PriorityClass;
            public uint SchedulingClass;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct ExtendedLimit
        {
            public BasicLimit Basic;
            public ulong ReadOperationCount;
            public ulong WriteOperationCount;
            public ulong OtherOperationCount;
            public ulong ReadTransferCount;
            public ulong WriteTransferCount;
            public ulong OtherTransferCount;
            public nuint ProcessMemoryLimit;
            public nuint JobMemoryLimit;
            public nuint PeakProcessMemoryUsed;
            public nuint PeakJobMemoryUsed;
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern nint CreateJobObject(nint attributes, string? name);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool SetInformationJobObject(nint job, int infoClass, ref ExtendedLimit info, uint length);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool AssignProcessToJobObject(nint job, nint process);
    }
}
