using System;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net.Http;
using System.Text.Json;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace EsteefCap;

public sealed record UpdateInfo(Version Version, string Tag, string ZipUrl, string PageUrl, long Bytes);

/// <summary>
/// Updates from GitHub Releases (test builds included). Install = download the portable zip, quit, copy the new files
/// over this folder, start again. Settings live in %APPDATA%, so they are kept.
/// </summary>
public static class Updater
{
    const string Api = "https://api.github.com/repos/Esteef-Ai/EsteefCap/releases?per_page=20";
    public static Version Current => typeof(Updater).Assembly.GetName().Version ?? new Version(0, 0);
    /// <summary>Tests can pretend to be an older version.</summary>
    public static Version? FakeCurrent { get; set; }

    static HttpClient Http()
    {
        var h = new HttpClient { Timeout = TimeSpan.FromMinutes(10) };
        h.DefaultRequestHeaders.UserAgent.ParseAdd("EsteefCap-updater");
        h.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
        return h;
    }

    public static async Task<UpdateInfo?> CheckAsync()
    {
        using var http = Http();
        using var doc = JsonDocument.Parse(await http.GetStringAsync(Api));
        UpdateInfo? best = null;
        foreach (var rel in doc.RootElement.EnumerateArray())
        {
            if (rel.GetProperty("draft").GetBoolean()) continue;
            string tag = rel.GetProperty("tag_name").GetString() ?? "";
            if (!Version.TryParse(tag.TrimStart('v', 'V'), out var v)) continue;
            var asset = rel.GetProperty("assets").EnumerateArray()
                .FirstOrDefault(a => (a.GetProperty("name").GetString() ?? "").EndsWith("-portable.zip", StringComparison.OrdinalIgnoreCase));
            if (asset.ValueKind != JsonValueKind.Object) continue;
            if (best == null || v > best.Version)
                best = new UpdateInfo(v, tag, asset.GetProperty("browser_download_url").GetString() ?? "", rel.GetProperty("html_url").GetString() ?? "",
                                      asset.GetProperty("size").GetInt64());
        }
        var cur = FakeCurrent ?? Current;
        var curShort = new Version(cur.Major, cur.Minor, Math.Max(cur.Build, 0));
        return best != null && best.Version > curShort ? best : null;
    }

    /// <summary>Downloads and unpacks the update, then returns the folder that holds the new EsteefCap.exe.</summary>
    public static async Task<string> DownloadAsync(UpdateInfo u, IProgress<double>? progress = null)
    {
        string work = Path.Combine(Path.GetTempPath(), "EsteefCap-update", u.Tag);
        if (Directory.Exists(work)) Directory.Delete(work, true);
        Directory.CreateDirectory(work);
        string zip = Path.Combine(work, "update.zip");
        using (var http = Http())
        using (var resp = await http.GetAsync(u.ZipUrl, HttpCompletionOption.ResponseHeadersRead))
        {
            resp.EnsureSuccessStatusCode();
            long total = resp.Content.Headers.ContentLength ?? u.Bytes;
            await using var src = await resp.Content.ReadAsStreamAsync();
            await using var dst = File.Create(zip);
            var buf = new byte[1 << 20]; long done = 0; int n;
            while ((n = await src.ReadAsync(buf)) > 0) { await dst.WriteAsync(buf.AsMemory(0, n)); done += n; progress?.Report(total > 0 ? (double)done / total : 0); }
        }
        string unpacked = Path.Combine(work, "files");
        ZipFile.ExtractToDirectory(zip, unpacked);
        string root = Directory.GetDirectories(unpacked).FirstOrDefault(d => File.Exists(Path.Combine(d, "EsteefCap.exe")))
                      ?? (File.Exists(Path.Combine(unpacked, "EsteefCap.exe")) ? unpacked : throw new Exception("the download has no EsteefCap.exe in it"));
        if (!File.Exists(Path.Combine(root, "ffmpeg", "ffmpeg.exe"))) throw new Exception("the download has no ffmpeg folder");
        return root;
    }

    /// <summary>Starts a small script that waits for this process to exit, copies the new files over the app folder and starts it again.</summary>
    public static void InstallAndRestart(string newFiles, string? appFolder = null, bool restart = true)
    {
        appFolder ??= AppContext.BaseDirectory.TrimEnd('\\');
        string cmd = Path.Combine(Path.GetDirectoryName(newFiles)!, "install.cmd");
        File.WriteAllText(cmd, string.Join("\r\n", new[]
        {
            "@echo off",
            $":wait",
            $"tasklist /FI \"PID eq {Environment.ProcessId}\" | find \"{Environment.ProcessId}\" >nul && (timeout /t 1 /nobreak >nul & goto wait)",
            $"robocopy \"{newFiles}\" \"{appFolder}\" /E /R:5 /W:1 /NFL /NDL /NJH /NJS >nul",
            $"if %ERRORLEVEL% GEQ 8 (echo copy failed %ERRORLEVEL% > \"{appFolder}\\update-failed.txt\")",
            restart ? $"start \"\" \"{Path.Combine(appFolder, "EsteefCap.exe")}\"" : "rem no restart",
        }) + "\r\n");
        Log.Write($"update: installing from {newFiles} into {appFolder}");
        Process.Start(new ProcessStartInfo("cmd.exe", $"/c \"{cmd}\"") { UseShellExecute = false, CreateNoWindow = true, WindowStyle = ProcessWindowStyle.Hidden });
    }
}

/// <summary>"Start with Windows": a value under HKCU\...\Run (this user only, no admin rights needed).</summary>
public static class WindowsStartup
{
    const string Key = @"Software\Microsoft\Windows\CurrentVersion\Run";
    public static string ValueName { get; set; } = "EsteefCap";

    public static bool IsOn()
    {
        using var k = Registry.CurrentUser.OpenSubKey(Key);
        return k?.GetValue(ValueName) is string;
    }

    public static void Set(bool on, string? exe = null)
    {
        using var k = Registry.CurrentUser.CreateSubKey(Key);
        exe ??= Environment.ProcessPath ?? Path.Combine(AppContext.BaseDirectory, "EsteefCap.exe");
        if (on) k.SetValue(ValueName, $"\"{exe}\" --startup");
        else if (k.GetValue(ValueName) != null) k.DeleteValue(ValueName);
    }
}
