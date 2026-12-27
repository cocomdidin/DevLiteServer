using System.Text.Json;

namespace DevLiteServer.Core.Downloader;

public static class PackageCatalog
{
    private static readonly TimeSpan CacheTtl = TimeSpan.FromHours(6);
    private static DateTime _lastPhpRefreshUtc = DateTime.MinValue;
    private static DateTime _lastNodeRefreshUtc = DateTime.MinValue;

    private static readonly List<PackageItem> DefaultPhpPackages =
    [
        new PackageItem
        {
            Id = "php-8.6",
            Name = "PHP 8.6",
            Category = "PHP",
            Tag = "Current Release (NTS x64)",
            DownloadUrl = "https://windows.php.net/downloads/releases/php-8.6.1-nts-Win32-vs18-x64.zip",
            FolderName = "php-8.6",
            ApproximateSizeBytes = 39_600_000,
            LatestVersion = "8.6.1"
        },
        new PackageItem
        {
            Id = "php-8.5",
            Name = "PHP 8.5",
            Category = "PHP",
            Tag = "Active Support (NTS x64)",
            DownloadUrl = "https://windows.php.net/downloads/releases/php-8.5.14-nts-Win32-vs17-x64.zip",
            FolderName = "php-8.5",
            ApproximateSizeBytes = 36_400_000,
            LatestVersion = "8.5.14"
        },
        new PackageItem
        {
            Id = "php-8.4",
            Name = "PHP 8.4",
            Category = "PHP",
            Tag = "Active Support (NTS x64)",
            DownloadUrl = "https://windows.php.net/downloads/releases/php-8.4.4-nts-Win32-vs17-x64.zip",
            FolderName = "php-8.4",
            ApproximateSizeBytes = 32_500_000,
            LatestVersion = "8.4.4"
        },
        new PackageItem
        {
            Id = "php-8.3",
            Name = "PHP 8.3",
            Category = "PHP",
            Tag = "Active Support (NTS x64)",
            DownloadUrl = "https://windows.php.net/downloads/releases/php-8.3.17-nts-Win32-vs16-x64.zip",
            FolderName = "php-8.3",
            ApproximateSizeBytes = 31_800_000,
            LatestVersion = "8.3.17"
        },
        new PackageItem
        {
            Id = "php-8.2",
            Name = "PHP 8.2",
            Category = "PHP",
            Tag = "Security Fixes (NTS x64)",
            DownloadUrl = "https://windows.php.net/downloads/releases/php-8.2.28-nts-Win32-vs16-x64.zip",
            FolderName = "php-8.2",
            ApproximateSizeBytes = 31_200_000,
            LatestVersion = "8.2.28"
        },
        new PackageItem
        {
            Id = "php-8.1",
            Name = "PHP 8.1",
            Category = "PHP",
            Tag = "Security Fixes (NTS x64)",
            DownloadUrl = "https://windows.php.net/downloads/releases/archives/php-8.1.31-nts-Win32-vs16-x64.zip",
            FolderName = "php-8.1",
            ApproximateSizeBytes = 30_500_000,
            LatestVersion = "8.1.31"
        },
        new PackageItem
        {
            Id = "php-7.4",
            Name = "PHP 7.4",
            Category = "PHP",
            Tag = "Legacy EOL (NTS x64)",
            DownloadUrl = "https://windows.php.net/downloads/releases/archives/php-7.4.33-nts-Win32-vc15-x64.zip",
            FolderName = "php-7.4",
            ApproximateSizeBytes = 25_800_000,
            LatestVersion = "7.4.33"
        }
    ];

    private static readonly List<PackageItem> DefaultNodePackages =
    [
        new PackageItem
        {
            Id = "node-v24",
            Name = "Node.js v24",
            Category = "Node",
            Tag = "Current Release (v24.x x64)",
            DownloadUrl = "https://nodejs.org/dist/v24.2.0/node-v24.2.0-win-x64.zip",
            FolderName = "node-v24",
            ApproximateSizeBytes = 36_000_000,
            LatestVersion = "24.2.0"
        },
        new PackageItem
        {
            Id = "node-v22",
            Name = "Node.js v22 (LTS)",
            Category = "Node",
            Tag = "Active LTS (Jod x64)",
            DownloadUrl = "https://nodejs.org/dist/v22.14.0/node-v22.14.0-win-x64.zip",
            FolderName = "node-v22",
            ApproximateSizeBytes = 35_200_000,
            LatestVersion = "22.14.0"
        },
        new PackageItem
        {
            Id = "node-v20",
            Name = "Node.js v20 (LTS)",
            Category = "Node",
            Tag = "Maintenance LTS (Iron x64)",
            DownloadUrl = "https://nodejs.org/dist/v20.18.3/node-v20.18.3-win-x64.zip",
            FolderName = "node-v20",
            ApproximateSizeBytes = 32_800_000,
            LatestVersion = "20.18.3"
        },
        new PackageItem
        {
            Id = "node-v18",
            Name = "Node.js v18",
            Category = "Node",
            Tag = "Maintenance (v18.x x64)",
            DownloadUrl = "https://nodejs.org/dist/v18.20.7/node-v18.20.7-win-x64.zip",
            FolderName = "node-v18",
            ApproximateSizeBytes = 28_400_000,
            LatestVersion = "18.20.7"
        }
    ];

    public static List<PackageItem> GetPhpPackages() => [.. DefaultPhpPackages];

    public static List<PackageItem> GetNodePackages() => [.. DefaultNodePackages];

    private static readonly Dictionary<string, PackageItem> ServicePackages = new(StringComparer.OrdinalIgnoreCase)
    {
        ["nginx"] = new PackageItem
        {
            Id = "service-nginx",
            Name = "Nginx 1.26",
            Category = "Service",
            ServiceKey = "nginx",
            Tag = "Nginx 1.26 Stable (x64)",
            DownloadUrl = "https://nginx.org/download/nginx-1.26.3.zip",
            FolderName = "nginx",
            ApproximateSizeBytes = 3_000_000
        },
        ["php"] = new PackageItem
        {
            Id = "php-8.4",
            Name = "PHP 8.4",
            Category = "PHP",
            ServiceKey = "php",
            Tag = "Current Release (NTS x64)",
            DownloadUrl = "https://windows.php.net/downloads/releases/php-8.4.4-nts-Win32-vs17-x64.zip",
            FolderName = "php-8.4",
            ApproximateSizeBytes = 32_500_000
        },
        ["postgresql"] = new PackageItem
        {
            Id = "service-postgresql",
            Name = "PostgreSQL 17",
            Category = "Service",
            ServiceKey = "postgresql",
            Tag = "PostgreSQL 17.2 Portable (x64)",
            DownloadUrl = "https://get.enterprisedb.com/postgresql/postgresql-17.2-1-windows-x64-binaries.zip",
            FolderName = "postgresql",
            ApproximateSizeBytes = 105_000_000
        },
        ["redis"] = new PackageItem
        {
            Id = "service-redis",
            Name = "Redis 5.0",
            Category = "Service",
            ServiceKey = "redis",
            Tag = "Redis 5.0.14 Windows Portable (x64)",
            DownloadUrl = "https://github.com/tporadowski/redis/releases/download/v5.0.14.1/Redis-x64-5.0.14.1.zip",
            FolderName = "redis",
            ApproximateSizeBytes = 5_500_000
        },
        ["mailpit"] = new PackageItem
        {
            Id = "service-mailpit",
            Name = "Mailpit",
            Category = "Service",
            ServiceKey = "mailpit",
            Tag = "Mailpit SMTP & Web UI (x64)",
            DownloadUrl = "https://github.com/axllent/mailpit/releases/latest/download/mailpit-windows-amd64.zip",
            FolderName = "mailpit",
            ApproximateSizeBytes = 8_500_000
        },
        ["mysql"] = new PackageItem
        {
            Id = "service-mysql",
            Name = "MySQL 8.4 (LTS)",
            Category = "Service",
            ServiceKey = "mysql",
            Tag = "MySQL Community Server 8.4 LTS (x64)",
            DownloadUrl = "https://cdn.mysql.com/archives/mysql-8.4/mysql-8.4.4-winx64.zip",
            FolderName = "mysql",
            ApproximateSizeBytes = 230_000_000
        },
        ["cloudflared"] = new PackageItem
        {
            Id = "tool-cloudflared",
            Name = "Cloudflare Tunnel",
            Category = "Service",
            ServiceKey = "cloudflared",
            Tag = "Public HTTPS Tunnel Client (x64)",
            DownloadUrl = "https://github.com/cloudflare/cloudflared/releases/latest/download/cloudflared-windows-amd64.exe",
            FolderName = "cloudflared",
            ApproximateSizeBytes = 40_000_000
        },
        ["rustfs"] = new PackageItem
        {
            Id = "service-rustfs",
            Name = "RustFS (S3 Mock)",
            Category = "Service",
            ServiceKey = "rustfs",
            Tag = "Local S3-Compatible Object Storage (x64)",
            DownloadUrl = "https://github.com/rustfs/rustfs/releases/download/1.0.6/rustfs-windows-x86_64-v1.0.6.zip",
            FolderName = "rustfs",
            ApproximateSizeBytes = 118_500_000
        }
    };

    public static PackageItem? GetServicePackage(string serviceKey)
    {
        return ServicePackages.TryGetValue(serviceKey, out var pkg) ? pkg : null;
    }

    /// <summary>
    /// Attempts to query official windows.php.net releases.json to refresh
    /// latest patch versions dynamically if internet connectivity is available.
    /// </summary>
    public static async Task RefreshPhpReleasesAsync(bool force = false)
    {
        if (!force && (DateTime.UtcNow - _lastPhpRefreshUtc) < CacheTtl)
        {
            return;
        }

        try
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(8) };
            http.DefaultRequestHeaders.Add("User-Agent", "DevLiteServer/1.0");

            string json = await http.GetStringAsync("https://windows.php.net/downloads/releases/releases.json");
            using var doc = JsonDocument.Parse(json);

            foreach (var property in doc.RootElement.EnumerateObject())
            {
                string majorMinor = property.Name; // e.g. "8.4", "8.3"
                var match = DefaultPhpPackages.FirstOrDefault(p => p.Id == $"php-{majorMinor}");
                if (match == null) continue;

                if (property.Value.TryGetProperty("version", out var verProp))
                {
                    string? ver = verProp.GetString();
                    if (!string.IsNullOrWhiteSpace(ver))
                    {
                        match.LatestVersion = ver.Trim();
                    }
                }

                // Look for nts x64 build
                foreach (var buildProp in property.Value.EnumerateObject())
                {
                    string buildName = buildProp.Name.ToLowerInvariant();
                    if (buildName.Contains("nts") && buildName.Contains("x64") && buildProp.Value.TryGetProperty("zip", out var zipObj))
                    {
                        if (zipObj.TryGetProperty("path", out var pathProp))
                        {
                            string zipFile = pathProp.GetString() ?? "";
                            if (!string.IsNullOrEmpty(zipFile))
                            {
                                match.DownloadUrl = $"https://windows.php.net/downloads/releases/{zipFile}";
                            }
                        }
                        if (zipObj.TryGetProperty("sha256", out var shaProp))
                        {
                            string? sha = shaProp.GetString();
                            if (!string.IsNullOrWhiteSpace(sha))
                            {
                                match.LatestSha256 = sha.Trim();
                            }
                        }
                    }
                }
            }

            _lastPhpRefreshUtc = DateTime.UtcNow;
        }
        catch
        {
            // Silently retain built-in verified default URLs
        }
    }

    /// <summary>
    /// Queries official nodejs.org/dist/index.json to refresh latest patch versions
    /// and security release flags for each Node.js major line.
    /// </summary>
    public static async Task RefreshNodeReleasesAsync(bool force = false)
    {
        if (!force && (DateTime.UtcNow - _lastNodeRefreshUtc) < CacheTtl)
        {
            return;
        }

        try
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };
            http.DefaultRequestHeaders.Add("User-Agent", "DevLiteServer/1.0");

            string json = await http.GetStringAsync("https://nodejs.org/dist/index.json");
            using var doc = JsonDocument.Parse(json);

            foreach (var pkg in DefaultNodePackages)
            {
                pkg.SecurityVersions.Clear();
            }

            var seenLatestMajor = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (var entry in doc.RootElement.EnumerateArray())
            {
                if (!entry.TryGetProperty("version", out var verProp)) continue;
                string rawVer = verProp.GetString() ?? "";
                if (string.IsNullOrWhiteSpace(rawVer) || rawVer.Contains('-')) continue; // skip pre-releases

                if (!entry.TryGetProperty("files", out var filesProp) || filesProp.ValueKind != JsonValueKind.Array)
                    continue;

                bool hasWinX64Zip = false;
                foreach (var f in filesProp.EnumerateArray())
                {
                    if (string.Equals(f.GetString(), "win-x64-zip", StringComparison.OrdinalIgnoreCase))
                    {
                        hasWinX64Zip = true;
                        break;
                    }
                }
                if (!hasWinX64Zip) continue;

                string cleanVer = rawVer.TrimStart('v', 'V');
                int dotIdx = cleanVer.IndexOf('.');
                if (dotIdx <= 0) continue;
                string major = cleanVer[..dotIdx];

                var match = DefaultNodePackages.FirstOrDefault(p => p.Id.Equals($"node-v{major}", StringComparison.OrdinalIgnoreCase));
                if (match == null) continue;

                if (seenLatestMajor.Add(major))
                {
                    match.LatestVersion = cleanVer;
                    match.DownloadUrl = $"https://nodejs.org/dist/{rawVer}/node-{rawVer}-win-x64.zip";
                }

                if (entry.TryGetProperty("security", out var secProp) && secProp.ValueKind == JsonValueKind.True)
                {
                    match.SecurityVersions.Add(cleanVer);
                }
            }

            _lastNodeRefreshUtc = DateTime.UtcNow;
        }
        catch
        {
            // Silently retain built-in verified default URLs
        }
    }

    public static Task RefreshAllRuntimeReleasesAsync(bool force = false)
        => Task.WhenAll(RefreshPhpReleasesAsync(force), RefreshNodeReleasesAsync(force));
}
