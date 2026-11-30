namespace DevLiteServer.Core;

public class AppConfig
{
    // Auto-start configuration (launches all enabled services on app start)
    public bool AutoStartServices { get; set; } = false;

    public bool CheckUpdatesOnStart { get; set; } = true;
    public bool MinimizeToTray { get; set; } = true;
    public bool StartWithWindows { get; set; } = false;
    public bool RegisterUserPath { get; set; } = true;
    public bool EnableLocalDns { get; set; } = true;

    // Preferred text editor command or executable path ("vscode", "cursor", "antigravity", "phpstorm", "custom")
    public string PreferredEditor { get; set; } = "vscode";
    public string CustomEditorPath { get; set; } = "";

    // Window dimensions (0 = use default size)
    public int WindowWidth { get; set; } = 0;
    public int WindowHeight { get; set; } = 0;

    // Enabled services
    public bool EnableNginx { get; set; } = true;
    public bool EnablePhp { get; set; } = true;
    public bool EnableMysql { get; set; } = true;
    public bool EnablePostgresql { get; set; } = false;
    public bool EnableRedis { get; set; } = false;
    public bool EnableMailpit { get; set; } = true;
    public bool EnableRustFs { get; set; } = false;

    // Active versions
    public string ActivePhp { get; set; } = "php-8.4";
    public string ActiveNode { get; set; } = "node-v24";

    // PHP FastCGI Worker Pool (concurrency)
    // 0 = Auto (detected from CPU cores, clamped to 2..16)
    public int PhpWorkerCount { get; set; } = 0;

    /// <summary>
    /// Gets the effective PHP FastCGI worker count. If set to 0 (Auto),
    /// scales dynamically to half of CPU cores (min 2, max 6) to keep local memory light.
    /// </summary>
    public int EffectivePhpWorkerCount
    {
        get
        {
            if (PhpWorkerCount <= 0)
            {
                return Math.Clamp(Environment.ProcessorCount / 2, 2, 6);
            }
            return Math.Clamp(PhpWorkerCount, 2, 16);
        }
    }

    // Database client preferences ("ask", "heidisql", "phpmyadmin", "adminer", "tinyrdm", "cli")
    public string DefaultMySqlClient { get; set; } = "ask";
    public string DefaultPgClient { get; set; } = "ask";
    public string DefaultRedisClient { get; set; } = "ask";

    // Ports
    public int HttpPort { get; set; } = 80;
    public int HttpsPort { get; set; } = 443;
    public int PhpFastCgiPort { get; set; } = 9000;
    public int MysqlPort { get; set; } = 3306;
    public int PostgreSqlPort { get; set; } = 5432;
    public int RedisPort { get; set; } = 6379;
    public int MailpitSmtpPort { get; set; } = 1025;
    public int MailpitWebPort { get; set; } = 8025;
    public int RustFsApiPort { get; set; } = 9100;
    public int RustFsConsolePort { get; set; } = 9101;
    public string RustFsAccessKey { get; set; } = "rustfsadmin";
    public string RustFsSecretKey { get; set; } = "rustfsadmin";

    public bool IsServiceEnabled(string serviceName)
    {
        return serviceName.ToLowerInvariant() switch
        {
            "nginx" => EnableNginx,
            "php" or "php-cgi" => EnablePhp,
            "mysql" or "mysqld" => EnableMysql,
            "mailpit" => EnableMailpit,
            "rustfs" => EnableRustFs,
            "postgresql" or "postgres" => EnablePostgresql,
            "redis" => EnableRedis,
            _ => true
        };
    }

    public void SetServiceEnabled(string serviceName, bool enabled)
    {
        switch (serviceName.ToLowerInvariant())
        {
            case "nginx": EnableNginx = enabled; break;
            case "php" or "php-cgi": EnablePhp = enabled; break;
            case "mysql" or "mysqld": EnableMysql = enabled; break;
            case "mailpit": EnableMailpit = enabled; break;
            case "rustfs": EnableRustFs = enabled; break;
            case "postgresql" or "postgres": EnablePostgresql = enabled; break;
            case "redis": EnableRedis = enabled; break;
        }
    }

    public bool ShouldAutoStart(string serviceName)
    {
        return AutoStartServices && IsServiceEnabled(serviceName);
    }

    public void ResetToDefaults()
    {
        var d = new AppConfig();
        AutoStartServices = d.AutoStartServices;
        CheckUpdatesOnStart = d.CheckUpdatesOnStart;
        MinimizeToTray = d.MinimizeToTray;
        StartWithWindows = d.StartWithWindows;
        RegisterUserPath = d.RegisterUserPath;
        EnableLocalDns = d.EnableLocalDns;
        PreferredEditor = d.PreferredEditor;
        CustomEditorPath = d.CustomEditorPath;
        EnableNginx = d.EnableNginx;
        EnablePhp = d.EnablePhp;
        EnableMysql = d.EnableMysql;
        EnablePostgresql = d.EnablePostgresql;
        EnableRedis = d.EnableRedis;
        EnableMailpit = d.EnableMailpit;
        EnableRustFs = d.EnableRustFs;
        ActivePhp = d.ActivePhp;
        ActiveNode = d.ActiveNode;
        PhpWorkerCount = d.PhpWorkerCount;
        DefaultMySqlClient = d.DefaultMySqlClient;
        DefaultPgClient = d.DefaultPgClient;
        DefaultRedisClient = d.DefaultRedisClient;
        HttpPort = d.HttpPort;
        HttpsPort = d.HttpsPort;
        PhpFastCgiPort = d.PhpFastCgiPort;
        MysqlPort = d.MysqlPort;
        PostgreSqlPort = d.PostgreSqlPort;
        RedisPort = d.RedisPort;
        MailpitSmtpPort = d.MailpitSmtpPort;
        MailpitWebPort = d.MailpitWebPort;
        RustFsApiPort = d.RustFsApiPort;
        RustFsConsolePort = d.RustFsConsolePort;
        RustFsAccessKey = d.RustFsAccessKey;
        RustFsSecretKey = d.RustFsSecretKey;
    }
}

public static class ConfigManager
{
    public static AppConfig Load(string iniPath)
    {
        var config = new AppConfig();
        if (!File.Exists(iniPath))
        {
            string defaultTemplate = iniPath + ".default";
            if (File.Exists(defaultTemplate))
            {
                try
                {
                    File.Copy(defaultTemplate, iniPath, false);
                }
                catch { }
            }

            if (!File.Exists(iniPath))
            {
                Save(iniPath, config);
                return config;
            }
        }

        string currentSection = "";
        foreach (var rawLine in File.ReadAllLines(iniPath))
        {
            string line = rawLine.Trim();
            if (string.IsNullOrWhiteSpace(line) || line.StartsWith(';') || line.StartsWith('#'))
                continue;

            if (line.StartsWith('[') && line.EndsWith(']'))
            {
                currentSection = line[1..^1].Trim();
                continue;
            }

            int eqIndex = line.IndexOf('=');
            if (eqIndex <= 0) continue;

            string key = line[..eqIndex].Trim();
            string val = line[(eqIndex + 1)..].Trim();

            switch (currentSection.ToUpperInvariant())
            {
                case "GENERAL":
                    if (key.Equals("AutoStartServices", StringComparison.OrdinalIgnoreCase))
                        config.AutoStartServices = bool.Parse(val);
                    else if (key.Equals("CheckUpdatesOnStart", StringComparison.OrdinalIgnoreCase))
                        config.CheckUpdatesOnStart = bool.Parse(val);
                    else if (key.Equals("MinimizeToTray", StringComparison.OrdinalIgnoreCase))
                        config.MinimizeToTray = bool.Parse(val);
                    else if (key.Equals("StartWithWindows", StringComparison.OrdinalIgnoreCase))
                        config.StartWithWindows = bool.Parse(val);
                    else if (key.Equals("RegisterUserPath", StringComparison.OrdinalIgnoreCase))
                        config.RegisterUserPath = bool.Parse(val);
                    else if (key.Equals("EnableLocalDns", StringComparison.OrdinalIgnoreCase))
                        config.EnableLocalDns = bool.Parse(val);
                    else if (key.Equals("PreferredEditor", StringComparison.OrdinalIgnoreCase))
                        config.PreferredEditor = val;
                    else if (key.Equals("CustomEditorPath", StringComparison.OrdinalIgnoreCase))
                        config.CustomEditorPath = val;
                    else if (key.Equals("WindowWidth", StringComparison.OrdinalIgnoreCase) && int.TryParse(val, out int ww))
                        config.WindowWidth = ww;
                    else if (key.Equals("WindowHeight", StringComparison.OrdinalIgnoreCase) && int.TryParse(val, out int wh))
                        config.WindowHeight = wh;
                    break;

                case "AUTOSTART":
                    if (key.Equals("Enabled", StringComparison.OrdinalIgnoreCase) || key.Equals("AutoStartServices", StringComparison.OrdinalIgnoreCase))
                        config.AutoStartServices = bool.Parse(val);
                    break;

                case "SERVICES":
                    if (key.Equals("Nginx", StringComparison.OrdinalIgnoreCase)) config.EnableNginx = bool.Parse(val);
                    else if (key.Equals("Php", StringComparison.OrdinalIgnoreCase)) config.EnablePhp = bool.Parse(val);
                    else if (key.Equals("Mysql", StringComparison.OrdinalIgnoreCase)) config.EnableMysql = bool.Parse(val);
                    else if (key.Equals("Postgresql", StringComparison.OrdinalIgnoreCase)) config.EnablePostgresql = bool.Parse(val);
                    else if (key.Equals("Redis", StringComparison.OrdinalIgnoreCase)) config.EnableRedis = bool.Parse(val);
                    else if (key.Equals("Mailpit", StringComparison.OrdinalIgnoreCase)) config.EnableMailpit = bool.Parse(val);
                    else if (key.Equals("RustFs", StringComparison.OrdinalIgnoreCase)) config.EnableRustFs = bool.Parse(val);
                    break;

                case "VERSIONS":
                    if (key.Equals("ActivePhp", StringComparison.OrdinalIgnoreCase)) config.ActivePhp = val;
                    else if (key.Equals("ActiveNode", StringComparison.OrdinalIgnoreCase)) config.ActiveNode = val;
                    else if (key.Equals("WorkerCount", StringComparison.OrdinalIgnoreCase))
                    {
                        if (val.Equals("auto", StringComparison.OrdinalIgnoreCase) || val.Equals("0"))
                            config.PhpWorkerCount = 0;
                        else if (int.TryParse(val, out int wcVer))
                            config.PhpWorkerCount = Math.Clamp(wcVer, 0, 16);
                    }
                    break;

                case "PHP":
                    if (key.Equals("WorkerCount", StringComparison.OrdinalIgnoreCase))
                    {
                        if (val.Equals("auto", StringComparison.OrdinalIgnoreCase) || val.Equals("0"))
                            config.PhpWorkerCount = 0;
                        else if (int.TryParse(val, out int wcPhp))
                            config.PhpWorkerCount = Math.Clamp(wcPhp, 0, 16);
                    }
                    break;

                case "TOOLS":
                    if (key.Equals("DefaultMySqlClient", StringComparison.OrdinalIgnoreCase)) config.DefaultMySqlClient = val;
                    else if (key.Equals("DefaultPgClient", StringComparison.OrdinalIgnoreCase)) config.DefaultPgClient = val;
                    else if (key.Equals("DefaultRedisClient", StringComparison.OrdinalIgnoreCase)) config.DefaultRedisClient = val;
                    break;

                case "PORTS":
                    if (key.Equals("HttpPort", StringComparison.OrdinalIgnoreCase)) config.HttpPort = int.Parse(val);
                    else if (key.Equals("HttpsPort", StringComparison.OrdinalIgnoreCase)) config.HttpsPort = int.Parse(val);
                    else if (key.Equals("PhpFastCgiPort", StringComparison.OrdinalIgnoreCase)) config.PhpFastCgiPort = int.Parse(val);
                    else if (key.Equals("MysqlPort", StringComparison.OrdinalIgnoreCase)) config.MysqlPort = int.Parse(val);
                    else if (key.Equals("PostgreSqlPort", StringComparison.OrdinalIgnoreCase)) config.PostgreSqlPort = int.Parse(val);
                    else if (key.Equals("RedisPort", StringComparison.OrdinalIgnoreCase)) config.RedisPort = int.Parse(val);
                    else if (key.Equals("MailpitSmtpPort", StringComparison.OrdinalIgnoreCase)) config.MailpitSmtpPort = int.Parse(val);
                    else if (key.Equals("MailpitWebPort", StringComparison.OrdinalIgnoreCase)) config.MailpitWebPort = int.Parse(val);
                    else if (key.Equals("RustFsApiPort", StringComparison.OrdinalIgnoreCase)) config.RustFsApiPort = int.Parse(val);
                    else if (key.Equals("RustFsConsolePort", StringComparison.OrdinalIgnoreCase)) config.RustFsConsolePort = int.Parse(val);
                    else if (key.Equals("RustFsAccessKey", StringComparison.OrdinalIgnoreCase)) config.RustFsAccessKey = val;
                    else if (key.Equals("RustFsSecretKey", StringComparison.OrdinalIgnoreCase)) config.RustFsSecretKey = val;
                    break;
            }
        }

        return config;
    }

    public static void Save(string iniPath, AppConfig config)
    {
        var lines = new List<string>
        {
            "[General]",
            $"AppName=Dev Lite Server",
            $"StartWithWindows={config.StartWithWindows.ToString().ToLower()}",
            $"MinimizeToTray={config.MinimizeToTray.ToString().ToLower()}",
            $"AutoStartServices={config.AutoStartServices.ToString().ToLower()}",
            $"EnableLocalDns={config.EnableLocalDns.ToString().ToLower()}",
            $"CheckUpdatesOnStart={config.CheckUpdatesOnStart.ToString().ToLower()}",
            $"RegisterUserPath={config.RegisterUserPath.ToString().ToLower()}",
            $"PreferredEditor={config.PreferredEditor}",
            $"CustomEditorPath={config.CustomEditorPath}",
            $"WindowWidth={config.WindowWidth}",
            $"WindowHeight={config.WindowHeight}",
            "",
            "[Services]",
            $"Nginx={config.EnableNginx.ToString().ToLower()}",
            $"Php={config.EnablePhp.ToString().ToLower()}",
            $"Mysql={config.EnableMysql.ToString().ToLower()}",
            $"Postgresql={config.EnablePostgresql.ToString().ToLower()}",
            $"Redis={config.EnableRedis.ToString().ToLower()}",
            $"Mailpit={config.EnableMailpit.ToString().ToLower()}",
            $"RustFs={config.EnableRustFs.ToString().ToLower()}",
            "",
            "[Versions]",
            $"ActivePhp={config.ActivePhp}",
            $"ActiveNode={config.ActiveNode}",
            "",
            "[Php]",
            $"WorkerCount={config.PhpWorkerCount}",
            "",
            "[Tools]",
            $"DefaultMySqlClient={config.DefaultMySqlClient}",
            $"DefaultPgClient={config.DefaultPgClient}",
            $"DefaultRedisClient={config.DefaultRedisClient}",
            "",
            "[Ports]",
            $"HttpPort={config.HttpPort}",
            $"HttpsPort={config.HttpsPort}",
            $"PhpFastCgiPort={config.PhpFastCgiPort}",
            $"MysqlPort={config.MysqlPort}",
            $"PostgreSqlPort={config.PostgreSqlPort}",
            $"RedisPort={config.RedisPort}",
            $"MailpitSmtpPort={config.MailpitSmtpPort}",
            $"MailpitWebPort={config.MailpitWebPort}",
            $"RustFsApiPort={config.RustFsApiPort}",
            $"RustFsConsolePort={config.RustFsConsolePort}",
            $"RustFsAccessKey={config.RustFsAccessKey}",
            $"RustFsSecretKey={config.RustFsSecretKey}"
        };

        File.WriteAllLines(iniPath, lines);
    }
}
