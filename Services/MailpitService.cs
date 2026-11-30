using System.Diagnostics;
using DevLiteServer.Core;

namespace DevLiteServer.Services;

public class MailpitService : BaseService
{
    private readonly AppConfig _config;

    public override string Name => "Mailpit";
    public override int Port => _config.MailpitWebPort;
    public override bool IsInstalled => File.Exists(GetMailpitExe());

    public override void UpdatePort(int newPort)
    {
        _config.MailpitWebPort = newPort;
    }

    public MailpitService(string appRoot, JobObject job, AppConfig config)
        : base(appRoot, job)
    {
        _config = config;
        CheckInstallation();
    }

    public string GetMailpitExe()
    {
        string direct = Path.Combine(AppRoot, "bin", "mailpit", "mailpit.exe");
        if (File.Exists(direct)) return direct;
        string mailpitDir = Path.Combine(AppRoot, "bin", "mailpit");
        if (Directory.Exists(mailpitDir))
        {
            var files = Directory.GetFiles(mailpitDir, "mailpit.exe", SearchOption.AllDirectories);
            if (files.Length > 0) return files[0];
        }
        return direct;
    }

    public string GetDataDirectory() => Path.Combine(AppRoot, "bin", "mailpit", "data");
    public string GetDbFilePath() => Path.Combine(GetDataDirectory(), "mailpit.db");

    public override async Task<bool> StartAsync()
    {
        if (IsWindowsShuttingDown) return false;
        LastError = null;
        string exe = GetMailpitExe();
        if (!File.Exists(exe))
        {
            LastError = $"mailpit.exe not found at: {exe}";
            AppLogger.Error(Name, LastError);
            Status = ServiceStatus.Error;
            return false;
        }

        if (!await CheckAndResolvePortAsync(_config.MailpitWebPort, p => _config.MailpitWebPort = p))
        {
            return false;
        }

        if (!await CheckAndResolvePortAsync(_config.MailpitSmtpPort, p => _config.MailpitSmtpPort = p))
        {
            return false;
        }

        if (IsWindowsShuttingDown) return false;

        string dataDir = GetDataDirectory();
        if (!Directory.Exists(dataDir))
        {
            Directory.CreateDirectory(dataDir);
        }

        Status = ServiceStatus.Starting;

        try
        {
            string dbPath = GetDbFilePath();
            var psi = new ProcessStartInfo
            {
                FileName = exe,
                Arguments = $"--listen 127.0.0.1:{_config.MailpitWebPort} --smtp 127.0.0.1:{_config.MailpitSmtpPort} --db-file \"{dbPath}\"",
                WorkingDirectory = Path.GetDirectoryName(exe) ?? AppRoot,
                RedirectStandardOutput = false,
                RedirectStandardError = false
            };

            CurrentProcess = LaunchProcess(psi);
            await Task.Delay(300);

            if (IsWindowsShuttingDown) return false;

            if (CurrentProcess == null || CurrentProcess.HasExited)
            {
                LastError = "Mailpit process exited unexpectedly on startup.";
                AppLogger.Error(Name, LastError);
                Status = ServiceStatus.Error;
                return false;
            }

            Status = ServiceStatus.Running;
            return true;
        }
        catch (Exception ex)
        {
            LastError = ex.Message;
            AppLogger.Error(Name, "Failed to start Mailpit service.", ex);
            Status = ServiceStatus.Error;
            return false;
        }
    }

    public override async Task<bool> StopAsync()
    {
        Status = ServiceStatus.Stopping;

        try
        {
            await KillProcessBoundedAsync(CurrentProcess, 1000);
        }
        catch (Exception ex)
        {
            AppLogger.Error(Name, "Error while stopping Mailpit service.", ex);
        }
        finally
        {
            CurrentProcess = null;
            Status = ServiceStatus.Stopped;
        }

        return true;
    }
}
