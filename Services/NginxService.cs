using System.Diagnostics;
using DevLiteServer.Core;

namespace DevLiteServer.Services;

public class NginxService : BaseService
{
    private readonly AppConfig _config;
    public PhpService? DependentPhpService { get; set; }

    public override string Name => "Nginx";
    public override int Port => _config.HttpPort;
    public override bool IsInstalled => File.Exists(GetNginxExe());

    public override void UpdatePort(int newPort)
    {
        _config.HttpPort = newPort;
    }

    public NginxService(string appRoot, JobObject job, AppConfig config, PhpService? phpService = null)
        : base(appRoot, job)
    {
        _config = config;
        DependentPhpService = phpService;
        CheckInstallation();
    }

    public string GetNginxDirectory()
    {
        string nginxDir = Path.Combine(AppRoot, "bin", "nginx");
        if (!Directory.Exists(nginxDir)) return nginxDir;

        foreach (var dir in Directory.GetDirectories(nginxDir))
        {
            if (File.Exists(Path.Combine(dir, "nginx.exe")))
            {
                return dir;
            }
        }

        if (File.Exists(Path.Combine(nginxDir, "nginx.exe")))
        {
            return nginxDir;
        }

        var dirs = Directory.GetDirectories(nginxDir);
        return dirs.Length > 0 ? dirs[0] : nginxDir;
    }

    public string GetNginxExe() => Path.Combine(GetNginxDirectory(), "nginx.exe");

    public override async Task<bool> StartAsync()
    {
        if (IsWindowsShuttingDown) return false;
        LastError = null;

        // Auto-start upstream PHP FastCGI if assigned, not running, and PHP service is enabled
        if (DependentPhpService != null && DependentPhpService.Status != ServiceStatus.Running && _config.IsServiceEnabled("php"))
        {
            if (DependentPhpService.IsInstalled)
            {
                bool phpStarted = await DependentPhpService.StartAsync();
                if (!phpStarted)
                {
                    LastError = $"Upstream PHP failed to start: {DependentPhpService.LastError}";
                    AppLogger.Error(Name, LastError);
                    Status = ServiceStatus.Error;
                    return false;
                }
            }
        }
        else if (DependentPhpService != null && DependentPhpService.Status == ServiceStatus.Running)
        {
            await DependentPhpService.EnsureWorkersForConfiguredSitesAsync();
        }

        if (IsWindowsShuttingDown) return false;

        string nginxExe = GetNginxExe();
        if (!File.Exists(nginxExe))
        {
            LastError = $"Nginx executable not found: {nginxExe}";
            AppLogger.Error(Name, LastError);
            Status = ServiceStatus.Error;
            return false;
        }

        // Port check & interactive conflict resolution
        if (!await CheckAndResolvePortAsync(Port, p => _config.HttpPort = p))
        {
            return false;
        }

        if (IsWindowsShuttingDown) return false;
        Status = ServiceStatus.Starting;

        try
        {
            // Ensure logs directory exists
            string logsDir = Path.Combine(GetNginxDirectory(), "logs");
            if (!Directory.Exists(logsDir))
            {
                Directory.CreateDirectory(logsDir);
            }

            GenerateConfig();

            string prefix = GetNginxDirectory().Replace('\\', '/').TrimEnd('/') + "/";
            var psi = new ProcessStartInfo
            {
                FileName = nginxExe,
                Arguments = $"-p \"{prefix}\" -c \"conf/nginx.conf\"",
                WorkingDirectory = GetNginxDirectory(),
                RedirectStandardOutput = false,
                RedirectStandardError = false
            };

            CurrentProcess = LaunchProcess(psi);
            await Task.Delay(600);

            if (IsWindowsShuttingDown) return false;

            if (CurrentProcess == null || CurrentProcess.HasExited)
            {
                string errorLog = Path.Combine(logsDir, "error.log");
                if (File.Exists(errorLog))
                {
                    var lines = await File.ReadAllLinesAsync(errorLog);
                    if (lines.Length > 0)
                    {
                        LastError = lines[^1]; // Last error line
                    }
                }
                LastError ??= "Nginx process exited unexpectedly on startup.";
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
            AppLogger.Error(Name, "Failed to start Nginx service.", ex);
            Status = ServiceStatus.Error;
            return false;
        }
    }

    private void GenerateConfig()
    {
        string confDir = Path.Combine(GetNginxDirectory(), "conf");
        if (!Directory.Exists(confDir)) Directory.CreateDirectory(confDir);

        string templatePath = Path.Combine(AppRoot, "templates", "nginx.conf.tpl");
        string outputPath = Path.Combine(confDir, "nginx.conf");

        if (File.Exists(templatePath))
        {
            var vars = TemplateEngine.CreateStandardVariables(
                AppRoot,
                httpPort: _config.HttpPort,
                phpPort: _config.PhpFastCgiPort,
                mysqlPort: _config.MysqlPort
            );
            TemplateEngine.ProcessTemplate(templatePath, outputPath, vars);
        }

        // Generate dynamic upstreams.conf and vhosts.conf for *.test domains
        VirtualHostManager.GenerateUpstreamsConfig(AppRoot, _config, confDir);
        VirtualHostManager.GenerateVhostsConfig(AppRoot, _config, confDir);
    }

    public async Task<bool> ReloadAsync()
    {
        if (IsWindowsShuttingDown || Status != ServiceStatus.Running) return false;
        try
        {
            GenerateConfig();
            string nginxExe = GetNginxExe();
            if (!IsWindowsShuttingDown && File.Exists(nginxExe))
            {
                string prefix = GetNginxDirectory().Replace('\\', '/').TrimEnd('/') + "/";
                var reloadPsi = new ProcessStartInfo
                {
                    FileName = nginxExe,
                    Arguments = $"-s reload -p \"{prefix}\"",
                    WorkingDirectory = GetNginxDirectory(),
                    CreateNoWindow = true,
                    UseShellExecute = false
                };
                using var reloadProc = Process.Start(reloadPsi);
                if (reloadProc != null)
                {
                    using var cts = new CancellationTokenSource(2000);
                    try
                    {
                        await reloadProc.WaitForExitAsync(cts.Token);
                    }
                    catch (OperationCanceledException)
                    {
                        try { reloadProc.Kill(true); } catch { }
                    }
                    return true;
                }
            }
            return false;
        }
        catch (Exception ex)
        {
            AppLogger.Error(Name, "Failed to reload Nginx configuration.", ex);
            return false;
        }
    }

    public override async Task<bool> StopAsync()
    {
        Status = ServiceStatus.Stopping;

        try
        {
            string nginxExe = GetNginxExe();
            if (!IsWindowsShuttingDown && File.Exists(nginxExe))
            {
                string prefix = GetNginxDirectory().Replace('\\', '/').TrimEnd('/') + "/";
                var stopPsi = new ProcessStartInfo
                {
                    FileName = nginxExe,
                    Arguments = $"-s stop -p \"{prefix}\"",
                    WorkingDirectory = GetNginxDirectory(),
                    CreateNoWindow = true,
                    UseShellExecute = false
                };
                using var stopProc = Process.Start(stopPsi);
                if (stopProc != null)
                {
                    using var cts = new CancellationTokenSource(2000);
                    try
                    {
                        await stopProc.WaitForExitAsync(cts.Token);
                    }
                    catch (OperationCanceledException)
                    {
                        try { stopProc.Kill(true); } catch { }
                    }
                }
            }

            await KillProcessBoundedAsync(CurrentProcess, 1000);
            KillLingeringProcessesInDirectory("nginx", GetNginxDirectory(), IsWindowsShuttingDown ? 0 : 500);
        }
        catch (Exception ex)
        {
            LastError = ex.Message;
            AppLogger.Error(Name, "Error while stopping Nginx service.", ex);
        }
        finally
        {
            CurrentProcess = null;
            Status = ServiceStatus.Stopped;
        }

        return true;
    }
}
