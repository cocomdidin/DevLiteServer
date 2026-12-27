using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.RegularExpressions;

namespace DevLiteServer.Core.Downloader;

public record PackageDownloadProgress(
    double Percent,
    long BytesReceived,
    long TotalBytes,
    string StatusText,
    bool IsCompleted = false,
    bool HasError = false,
    string? ErrorMessage = null
);

public static class PackageDownloader
{
    public static async Task<bool> DownloadAndInstallAsync(
        PackageItem pkg,
        string appRoot,
        IProgress<PackageDownloadProgress>? progress = null,
        CancellationToken ct = default)
    {
        string tempDir = Path.Combine(appRoot, "build", "temp_downloads");
        if (!Directory.Exists(tempDir)) Directory.CreateDirectory(tempDir);

        string tempZip = Path.Combine(tempDir, $"{pkg.Id}_{Guid.NewGuid():N}.zip");
        string tempExtract = Path.Combine(tempDir, $"extract_{pkg.Id}_{Guid.NewGuid():N}");
        string targetDir = pkg.GetInstallDirectory(appRoot);

        long totalBytes = pkg.ApproximateSizeBytes;
        long bytesReceived = 0;

        try
        {
            progress?.Report(new PackageDownloadProgress(0, 0, pkg.ApproximateSizeBytes, "Connecting to official server..."));

            (bytesReceived, totalBytes) = await DownloadFileAsync(pkg, tempZip, progress, ct);

            // Extraction phase
            if (pkg.DownloadUrl.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
            {
                progress?.Report(new PackageDownloadProgress(100, bytesReceived, totalBytes, "Installing executable..."));
                if (!Directory.Exists(targetDir)) Directory.CreateDirectory(targetDir);

                string exeName = string.Equals(pkg.ServiceKey, "cloudflared", StringComparison.OrdinalIgnoreCase)
                    ? "cloudflared.exe"
                    : Path.GetFileName(pkg.DownloadUrl);

                string targetExe = Path.Combine(targetDir, exeName);
                if (File.Exists(targetExe)) File.Delete(targetExe);
                File.Move(tempZip, targetExe);
            }
            else
            {
                await VerifySha256Async(tempZip, pkg.LatestSha256, bytesReceived, totalBytes, progress, ct);
                string sourceExtractDir = await ExtractAndFlattenAsync(pkg, tempZip, tempExtract, bytesReceived, totalBytes, progress, ct);

                if (!Directory.Exists(targetDir)) Directory.CreateDirectory(targetDir);

                // Move files into targetDir
                await Task.Run(() => CopyDirectoryContents(sourceExtractDir, targetDir), ct);

                // Cleanup temp extract folder
                try { Directory.Delete(tempExtract, true); } catch { }
            }

            // Post-install PHP php.ini configuration
            if (pkg.Category.Equals("PHP", StringComparison.OrdinalIgnoreCase))
            {
                progress?.Report(new PackageDownloadProgress(100, totalBytes, totalBytes, "Configuring php.ini and extensions..."));
                ConfigurePhpIni(targetDir);

                string? caBundlePath = await SslCertificateManager.EnsureCaBundleAsync(appRoot, ct: ct);
                if (!string.IsNullOrEmpty(caBundlePath))
                {
                    EnsureCaBundleConfigured(Path.Combine(targetDir, "php.ini"), caBundlePath);
                }
            }

            // Verification
            if (!pkg.IsInstalled(appRoot))
            {
                throw new InvalidOperationException($"Package files extracted, but executable was not found in: {targetDir}");
            }

            progress?.Report(new PackageDownloadProgress(100, totalBytes, totalBytes, $"{pkg.Name} installed successfully.", IsCompleted: true));
            return true;
        }
        catch (OperationCanceledException)
        {
            progress?.Report(new PackageDownloadProgress(0, 0, 0, "Download cancelled.", HasError: true, ErrorMessage: "Cancelled by user."));
            CleanupSafely(tempZip, tempExtract);
            return false;
        }
        catch (Exception ex)
        {
            progress?.Report(new PackageDownloadProgress(0, 0, 0, "Installation failed.", HasError: true, ErrorMessage: ex.Message));
            CleanupSafely(tempZip, tempExtract);
            return false;
        }
    }

    public static async Task<bool> UpdatePackageAsync(
        PackageItem pkg,
        string appRoot,
        IProgress<PackageDownloadProgress>? progress = null,
        CancellationToken ct = default)
    {
        string tempDir = Path.Combine(appRoot, "build", "temp_downloads");
        if (!Directory.Exists(tempDir)) Directory.CreateDirectory(tempDir);

        string tempZip = Path.Combine(tempDir, $"{pkg.Id}_patch_{Guid.NewGuid():N}.zip");
        string tempExtract = Path.Combine(tempDir, $"extract_patch_{pkg.Id}_{Guid.NewGuid():N}");
        string backupDir = Path.Combine(tempDir, $"backup_{pkg.Id}_{Guid.NewGuid():N}");
        string targetDir = pkg.GetInstallDirectory(appRoot);

        try
        {
            progress?.Report(new PackageDownloadProgress(0, 0, pkg.ApproximateSizeBytes, $"Downloading {pkg.Name} patch..."));

            var (bytesReceived, totalBytes) = await DownloadFileAsync(pkg, tempZip, progress, ct);
            await VerifySha256Async(tempZip, pkg.LatestSha256, bytesReceived, totalBytes, progress, ct);
            string sourceExtractDir = await ExtractAndFlattenAsync(pkg, tempZip, tempExtract, bytesReceived, totalBytes, progress, ct);

            bool isPhp = pkg.Category.Equals("PHP", StringComparison.OrdinalIgnoreCase);
            string? backupIni = null;
            string? backupExtDir = null;

            if (isPhp && Directory.Exists(targetDir))
            {
                Directory.CreateDirectory(backupDir);
                string existingIni = Path.Combine(targetDir, "php.ini");
                if (File.Exists(existingIni))
                {
                    backupIni = Path.Combine(backupDir, "php.ini");
                    File.Copy(existingIni, backupIni, overwrite: true);
                }

                string existingExt = Path.Combine(targetDir, "ext");
                if (Directory.Exists(existingExt))
                {
                    backupExtDir = Path.Combine(backupDir, "ext");
                    Directory.CreateDirectory(backupExtDir);
                    foreach (var dll in Directory.GetFiles(existingExt, "*.dll"))
                    {
                        File.Copy(dll, Path.Combine(backupExtDir, Path.GetFileName(dll)), overwrite: true);
                    }
                }
            }

            progress?.Report(new PackageDownloadProgress(100, totalBytes, totalBytes, $"Applying {pkg.Name} patch..."));

            if (Directory.Exists(targetDir))
            {
                try
                {
                    await Task.Run(() =>
                    {
                        foreach (var file in Directory.GetFiles(targetDir))
                        {
                            File.Delete(file);
                        }
                        foreach (var dir in Directory.GetDirectories(targetDir))
                        {
                            Directory.Delete(dir, true);
                        }
                    }, ct);
                }
                catch (Exception ex)
                {
                    throw new InvalidOperationException($"Cannot replace files in {targetDir} because some files are in use: {ex.Message}", ex);
                }
            }
            else
            {
                Directory.CreateDirectory(targetDir);
            }

            await Task.Run(() => CopyDirectoryContents(sourceExtractDir, targetDir), ct);

            if (isPhp)
            {
                string iniTarget = Path.Combine(targetDir, "php.ini");
                if (!string.IsNullOrEmpty(backupIni) && File.Exists(backupIni))
                {
                    File.Copy(backupIni, iniTarget, overwrite: true);
                }
                else
                {
                    ConfigurePhpIni(targetDir);
                }

                if (!string.IsNullOrEmpty(backupExtDir) && Directory.Exists(backupExtDir))
                {
                    string targetExtDir = Path.Combine(targetDir, "ext");
                    if (!Directory.Exists(targetExtDir)) Directory.CreateDirectory(targetExtDir);

                    foreach (var dll in Directory.GetFiles(backupExtDir, "*.dll"))
                    {
                        string destDll = Path.Combine(targetExtDir, Path.GetFileName(dll));
                        if (!File.Exists(destDll))
                        {
                            File.Copy(dll, destDll, overwrite: false);
                        }
                    }
                }

                EnsureOpCacheEnabled(iniTarget);
                string? caBundlePath = await SslCertificateManager.EnsureCaBundleAsync(appRoot, ct: ct);
                if (!string.IsNullOrEmpty(caBundlePath))
                {
                    EnsureCaBundleConfigured(iniTarget, caBundlePath);
                }
            }

            CleanupSafely(tempZip, tempExtract);
            try { if (Directory.Exists(backupDir)) Directory.Delete(backupDir, true); } catch { }

            if (!pkg.IsInstalled(appRoot))
            {
                throw new InvalidOperationException($"Patch applied, but executable was not found in: {targetDir}");
            }

            string newVer = pkg.GetInstalledVersion(appRoot) ?? pkg.LatestVersion ?? "";
            progress?.Report(new PackageDownloadProgress(100, totalBytes, totalBytes, $"{pkg.Name} updated to {newVer}.", IsCompleted: true));
            return true;
        }
        catch (OperationCanceledException)
        {
            progress?.Report(new PackageDownloadProgress(0, 0, 0, "Update cancelled.", HasError: true, ErrorMessage: "Cancelled by user."));
            CleanupSafely(tempZip, tempExtract);
            try { if (Directory.Exists(backupDir)) Directory.Delete(backupDir, true); } catch { }
            return false;
        }
        catch (Exception ex)
        {
            progress?.Report(new PackageDownloadProgress(0, 0, 0, "Update failed.", HasError: true, ErrorMessage: ex.Message));
            CleanupSafely(tempZip, tempExtract);
            try { if (Directory.Exists(backupDir)) Directory.Delete(backupDir, true); } catch { }
            return false;
        }
    }

    private static async Task<(long bytesReceived, long totalBytes)> DownloadFileAsync(
        PackageItem pkg,
        string tempZip,
        IProgress<PackageDownloadProgress>? progress,
        CancellationToken ct)
    {
        long totalBytes = pkg.ApproximateSizeBytes;
        long bytesReceived = 0;

        using var http = new HttpClient { Timeout = TimeSpan.FromMinutes(10) };
        http.DefaultRequestHeaders.Add("User-Agent", "Mozilla/5.0 (Windows NT 10.0; Win64; x64) DevLiteServer/1.0");

        using var response = await http.GetAsync(pkg.DownloadUrl, HttpCompletionOption.ResponseHeadersRead, ct);
        response.EnsureSuccessStatusCode();

        totalBytes = response.Content.Headers.ContentLength ?? pkg.ApproximateSizeBytes;

        await using var remoteStream = await response.Content.ReadAsStreamAsync(ct);
        await using var fileStream = new FileStream(tempZip, FileMode.Create, FileAccess.Write, FileShare.None, 81920, true);

        byte[] buffer = new byte[81920];
        int read;
        var lastReport = DateTime.UtcNow;

        while ((read = await remoteStream.ReadAsync(buffer, ct)) > 0)
        {
            await fileStream.WriteAsync(buffer.AsMemory(0, read), ct);
            bytesReceived += read;

            if ((DateTime.UtcNow - lastReport).TotalMilliseconds >= 120 || bytesReceived == totalBytes)
            {
                lastReport = DateTime.UtcNow;
                double percent = totalBytes > 0 ? (double)bytesReceived / totalBytes * 100.0 : 0.0;
                double mbRecv = bytesReceived / (1024.0 * 1024.0);
                double mbTotal = totalBytes / (1024.0 * 1024.0);

                progress?.Report(new PackageDownloadProgress(
                    percent,
                    bytesReceived,
                    totalBytes,
                    $"Downloading {pkg.Name}... {mbRecv:F1} / {mbTotal:F1} MB ({percent:F0}%)"));
            }
        }

        return (bytesReceived, totalBytes);
    }

    private static async Task VerifySha256Async(
        string filePath,
        string? expectedSha256,
        long bytesReceived,
        long totalBytes,
        IProgress<PackageDownloadProgress>? progress,
        CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(expectedSha256)) return;

        progress?.Report(new PackageDownloadProgress(100, bytesReceived, totalBytes, "Verifying SHA256 checksum..."));
        await using var stream = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, true);
        byte[] hash = await SHA256.HashDataAsync(stream, ct);
        string actual = Convert.ToHexString(hash).ToLowerInvariant();
        string expected = expectedSha256.Trim().ToLowerInvariant();

        if (!string.Equals(actual, expected, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException($"Checksum verification failed (expected {expected[..12]}..., got {actual[..12]}...).");
        }
    }

    private static async Task<string> ExtractAndFlattenAsync(
        PackageItem pkg,
        string tempZip,
        string tempExtract,
        long bytesReceived,
        long totalBytes,
        IProgress<PackageDownloadProgress>? progress,
        CancellationToken ct)
    {
        progress?.Report(new PackageDownloadProgress(100, bytesReceived, totalBytes, "Extracting package contents..."));

        if (Directory.Exists(tempExtract)) Directory.Delete(tempExtract, true);
        Directory.CreateDirectory(tempExtract);

        await Task.Run(() => ZipFile.ExtractToDirectory(tempZip, tempExtract, overwriteFiles: true), ct);

        if (File.Exists(tempZip)) File.Delete(tempZip);

        string[] subDirs = Directory.GetDirectories(tempExtract);
        string sourceExtractDir = tempExtract;
        if (Directory.GetFiles(tempExtract).Length == 0 && subDirs.Length == 1)
        {
            sourceExtractDir = subDirs[0];
        }
        else if (pkg.Category.Equals("Node", StringComparison.OrdinalIgnoreCase) && subDirs.Length == 1 &&
            File.Exists(Path.Combine(subDirs[0], "node.exe")))
        {
            sourceExtractDir = subDirs[0];
        }

        return sourceExtractDir;
    }

    public static async Task<bool> UninstallPackageAsync(PackageItem pkg, string appRoot)
    {
        string dir = pkg.GetInstallDirectory(appRoot);
        if (!Directory.Exists(dir)) return true;

        try
        {
            await Task.Run(() => Directory.Delete(dir, true));
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static void CopyDirectoryContents(string sourceDir, string targetDir)
    {
        foreach (string file in Directory.GetFiles(sourceDir, "*", SearchOption.AllDirectories))
        {
            string relativePath = Path.GetRelativePath(sourceDir, file);
            string destFile = Path.Combine(targetDir, relativePath);
            string? destDir = Path.GetDirectoryName(destFile);
            if (!string.IsNullOrEmpty(destDir) && !Directory.Exists(destDir))
            {
                Directory.CreateDirectory(destDir);
            }
            File.Copy(file, destFile, true);
        }
    }

    public static void ConfigurePhpIni(string phpDir)
    {
        string iniTarget = Path.Combine(phpDir, "php.ini");
        string iniDev = Path.Combine(phpDir, "php.ini-development");
        string iniProd = Path.Combine(phpDir, "php.ini-production");
        string? sourceIni = File.Exists(iniDev) ? iniDev : (File.Exists(iniProd) ? iniProd : null);

        string content;
        if (!File.Exists(iniTarget))
        {
            if (sourceIni == null) return;
            content = File.ReadAllText(sourceIni);
        }
        else
        {
            content = File.ReadAllText(iniTarget);
        }

        // Uncomment extension_dir
        content = content.Replace(";extension_dir = \"ext\"", "extension_dir = \"ext\"");
        content = content.Replace(";extension_dir = \"./ext\"", "extension_dir = \"ext\"");

        // Suppress E_DEPRECATED so vendor deprecation notices never break HTTP headers or session_start()
        content = System.Text.RegularExpressions.Regex.Replace(content, @"^error_reporting\s*=.*$", "error_reporting = E_ALL & ~E_DEPRECATED & ~E_STRICT", System.Text.RegularExpressions.RegexOptions.Multiline);

        // Enable required extensions for Laravel & modern web development
        string[] extensions =
        [
            "bcmath", "curl", "fileinfo", "gd", "gd2", "intl", "mbstring", "exif",
            "mysqli", "openssl", "pdo_mysql", "pdo_pgsql", "pgsql",
            "pdo_sqlite", "sqlite3", "soap", "sockets", "sodium", "zip"
        ];

        foreach (var ext in extensions)
        {
            content = content.Replace($";extension={ext}", $"extension={ext}");
            content = content.Replace($";extension=php_{ext}.dll", $"extension=php_{ext}.dll");
        }

        // Enable Microsoft SQL Server drivers ONLY if DLLs exist in ext/
        string extDir = Path.Combine(phpDir, "ext");
        bool hasSqlSrv = File.Exists(Path.Combine(extDir, "php_sqlsrv.dll")) || File.Exists(Path.Combine(extDir, "php_pdo_sqlsrv.dll"));
        if (hasSqlSrv)
        {
            content = content.Replace(";extension=sqlsrv", "extension=sqlsrv");
            content = content.Replace(";extension=pdo_sqlsrv", "extension=pdo_sqlsrv");
            content = content.Replace(";extension=php_sqlsrv.dll", "extension=php_sqlsrv.dll");
            content = content.Replace(";extension=php_pdo_sqlsrv.dll", "extension=php_pdo_sqlsrv.dll");

            if (!Regex.IsMatch(content, @"(?m)^extension\s*=\s*(php_)?pdo_sqlsrv"))
            {
                content += "\r\n; Microsoft SQL Server Driver for PHP (PDO)\r\nextension=pdo_sqlsrv\r\n";
            }

            if (!Regex.IsMatch(content, @"(?m)^extension\s*=\s*(php_)?sqlsrv"))
            {
                content += "; Microsoft SQL Server Driver for PHP\r\nextension=sqlsrv\r\n";
            }
        }

        // Tweak developer limits
        content = content.Replace("upload_max_filesize = 2M", "upload_max_filesize = 128M");
        content = content.Replace("post_max_size = 8M", "post_max_size = 128M");
        content = content.Replace("memory_limit = 128M", "memory_limit = 512M");
        content = content.Replace("max_execution_time = 30", "max_execution_time = 300");

        File.WriteAllText(iniTarget, content);
        EnsureOpCacheEnabled(iniTarget);
    }

    public static void EnsureOpCacheEnabled(string iniPath)
    {
        if (!File.Exists(iniPath)) return;
        try
        {
            string content = File.ReadAllText(iniPath);
            bool modified = false;

            string? phpDir = Path.GetDirectoryName(iniPath);
            bool hasOpcacheDll = !string.IsNullOrEmpty(phpDir) &&
                File.Exists(Path.Combine(phpDir, "ext", "php_opcache.dll"));

            // 1. Uncomment or add zend_extension=opcache (PHP <= 8.4), or comment it out if built-in (PHP 8.5+)
            if (hasOpcacheDll)
            {
                if (content.Contains(";zend_extension=opcache"))
                {
                    content = content.Replace(";zend_extension=opcache", "zend_extension=opcache");
                    modified = true;
                }
                else if (!Regex.IsMatch(content, @"(?m)^zend_extension\s*=\s*opcache"))
                {
                    content += "\r\n[opcache]\r\nzend_extension=opcache\r\nopcache.enable=1\r\nopcache.enable_cli=0\r\nopcache.memory_consumption=96\r\nopcache.interned_strings_buffer=12\r\nopcache.max_accelerated_files=16000\r\nopcache.validate_timestamps=1\r\nopcache.revalidate_freq=1\r\n";
                    modified = true;
                }
            }
            else
            {
                if (Regex.IsMatch(content, @"(?m)^[ \t]*zend_extension\s*=\s*(php_)?opcache(\.dll)?\b"))
                {
                    content = Regex.Replace(content, @"(?m)^[ \t]*(zend_extension\s*=\s*(php_)?opcache(\.dll)?.*)$", ";$1");
                    modified = true;
                }
                if (!Regex.IsMatch(content, @"(?m)^[ \t]*;?[ \t]*opcache\.enable\s*="))
                {
                    content += "\r\n[opcache]\r\nopcache.enable=1\r\nopcache.enable_cli=0\r\nopcache.memory_consumption=96\r\nopcache.interned_strings_buffer=12\r\nopcache.max_accelerated_files=16000\r\nopcache.validate_timestamps=1\r\nopcache.revalidate_freq=1\r\n";
                    modified = true;
                }
            }

            // 2. Ensure opcache.enable=1
            if (content.Contains(";opcache.enable=1"))
            {
                content = content.Replace(";opcache.enable=1", "opcache.enable=1");
                modified = true;
            }
            else if (content.Contains(";opcache.enable=0") || content.Contains("opcache.enable=0"))
            {
                content = content.Replace(";opcache.enable=0", "opcache.enable=1").Replace("opcache.enable=0", "opcache.enable=1");
                modified = true;
            }

            // 3. Ensure validate_timestamps and 1s revalidate_freq for lightweight live dev reload
            if (content.Contains(";opcache.validate_timestamps=1"))
            {
                content = content.Replace(";opcache.validate_timestamps=1", "opcache.validate_timestamps=1");
                modified = true;
            }

            if (Regex.IsMatch(content, @"(?m)^[ \t]*;[ \t]*opcache\.revalidate_freq\s*="))
            {
                content = Regex.Replace(content, @"(?m)^[ \t]*;[ \t]*opcache\.revalidate_freq\s*=.*$", "opcache.revalidate_freq=1");
                modified = true;
            }
            else if (Regex.IsMatch(content, @"(?m)^[ \t]*opcache\.revalidate_freq\s*=\s*0\b"))
            {
                content = Regex.Replace(content, @"(?m)^[ \t]*opcache\.revalidate_freq\s*=\s*0\b.*$", "opcache.revalidate_freq=1");
                modified = true;
            }

            // 4. Enable realpath_cache & hide X-Powered-By header for lower Windows stat() overhead
            content = UpsertScalarDirective(content, "realpath_cache_size", "4096k", "PHP", ref modified);
            content = UpsertScalarDirective(content, "realpath_cache_ttl", "600", "PHP", ref modified);
            content = UpsertScalarDirective(content, "expose_php", "Off", "PHP", ref modified);

            if (modified)
            {
                File.WriteAllText(iniPath, content);
            }
        }
        catch { }
    }

    private static string UpsertScalarDirective(string content, string key, string value, string sectionName, ref bool modified)
    {
        string escapedKey = Regex.Escape(key);
        if (Regex.IsMatch(content, $@"(?m)^[ \t]*{escapedKey}\s*="))
        {
            return content;
        }

        string targetLine = $"{key} = {value}";
        if (Regex.IsMatch(content, $@"(?m)^[ \t]*;[ \t]*{escapedKey}\s*="))
        {
            modified = true;
            return new Regex($@"(?m)^[ \t]*;[ \t]*{escapedKey}\s*=.*$").Replace(content, targetLine, 1);
        }

        modified = true;
        var sectionMatch = Regex.Match(content, $@"(?mi)^\[{Regex.Escape(sectionName)}\]\s*$");
        if (sectionMatch.Success)
        {
            int insertPos = sectionMatch.Index + sectionMatch.Length;
            return content.Insert(insertPos, $"\r\n{targetLine}");
        }

        return content + $"\r\n{targetLine}\r\n";
    }

    /// <summary>
    /// Ensures curl.cainfo and openssl.cafile in php.ini point to the valid cacert.pem bundle
    /// so outbound HTTPS requests (cURL, Guzzle, Laravel Http) succeed without error 60.
    /// </summary>
    public static void EnsureCaBundleConfigured(string iniPath, string caBundlePath)
    {
        if (!File.Exists(iniPath) || !File.Exists(caBundlePath)) return;

        try
        {
            string normalizedPath = caBundlePath.Replace('\\', '/');
            string content = File.ReadAllText(iniPath);
            bool modified = false;

            content = UpsertIniDirective(content, "curl.cainfo", normalizedPath, "curl", ref modified);
            content = UpsertIniDirective(content, "openssl.cafile", normalizedPath, "openssl", ref modified);

            if (modified)
            {
                File.WriteAllText(iniPath, content);
            }
        }
        catch { }
    }

    private static string UpsertIniDirective(string content, string key, string value, string sectionName, ref bool modified)
    {
        string targetLine = $"{key} = \"{value}\"";
        string escapedKey = Regex.Escape(key);

        // Check if active (uncommented) directive already exists
        var activeMatch = Regex.Match(content, $@"(?m)^[ \t]*{escapedKey}\s*=\s*(.*)$");
        if (activeMatch.Success)
        {
            string currentVal = activeMatch.Groups[1].Value.Trim().Trim('"', '\'');
            if (string.Equals(currentVal, value, StringComparison.OrdinalIgnoreCase))
            {
                return content;
            }

            string legacyBaseCa = Path.Combine(Path.GetDirectoryName(value) ?? "", "cacert.pem").Replace('\\', '/');

            // Replace if empty, missing, or pointing to the legacy unmerged cacert.pem
            if (string.IsNullOrEmpty(currentVal) ||
                !File.Exists(currentVal) ||
                (!string.Equals(value, legacyBaseCa, StringComparison.OrdinalIgnoreCase) &&
                 string.Equals(currentVal.Replace('\\', '/'), legacyBaseCa, StringComparison.OrdinalIgnoreCase)))
            {
                modified = true;
                return Regex.Replace(content, $@"(?m)^[ \t]*{escapedKey}\s*=.*$", targetLine);
            }

            return content;
        }

        // Uncomment and set if commented directive exists
        if (Regex.IsMatch(content, $@"(?m)^[ \t]*;[ \t]*{escapedKey}\s*="))
        {
            modified = true;
            var rx = new Regex($@"(?m)^[ \t]*;[ \t]*{escapedKey}\s*=.*$");
            return rx.Replace(content, targetLine, 1);
        }

        // Otherwise append under [sectionName] or at end of file
        modified = true;
        var sectionMatch = Regex.Match(content, $@"(?mi)^\[{Regex.Escape(sectionName)}\]\s*$");
        if (sectionMatch.Success)
        {
            int insertPos = sectionMatch.Index + sectionMatch.Length;
            return content.Insert(insertPos, $"\r\n{targetLine}");
        }

        return content.TrimEnd() + $"\r\n\r\n[{sectionName}]\r\n{targetLine}\r\n";
    }

    private static void CleanupSafely(string tempZip, string tempExtract)
    {
        try { if (File.Exists(tempZip)) File.Delete(tempZip); } catch { }
        try { if (Directory.Exists(tempExtract)) Directory.Delete(tempExtract, true); } catch { }
    }
}
