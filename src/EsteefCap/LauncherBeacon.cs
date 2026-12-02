using System;
using System.Net;
using System.Text;
using System.Threading.Tasks;

namespace EsteefCap;

/// <summary>
/// Lets the Boof Launcher web page see that EsteefCap is running on this PC, so it can put the
/// EsteefCap tile at the top. A web page can't list running programs, so EsteefCap answers
/// GET http://127.0.0.1:47933/status with {"app":"EsteefCap","version":"x.y.z"} and nothing else.
/// Loopback only (other computers can't reach it), read only (no request makes EsteefCap do
/// anything), and if the port is busy EsteefCap simply runs without it.
/// </summary>
sealed class LauncherBeacon : IDisposable
{
    public const int Port = 47933;
    readonly HttpListener _http = new();
    readonly string _body;

    LauncherBeacon(string version)
    {
        _body = "{\"app\":\"EsteefCap\",\"version\":\"" + version + "\"}";
        _http.Prefixes.Add($"http://127.0.0.1:{Port}/");
    }

    public static LauncherBeacon? Start(string version)
    {
        var b = new LauncherBeacon(version);
        try
        {
            b._http.Start();
        }
        catch (Exception ex)
        {
            Log.Write($"launcher beacon: port {Port} not available ({ex.Message})");
            return null;
        }
        _ = Task.Run(b.Loop);
        return b;
    }

    async Task Loop()
    {
        while (_http.IsListening)
        {
            HttpListenerContext ctx;
            try { ctx = await _http.GetContextAsync(); }
            catch { return; }               // stopped
            try { Answer(ctx); } catch { }
        }
    }

    void Answer(HttpListenerContext ctx)
    {
        var res = ctx.Response;
        // any web page may ask whether EsteefCap is running (that is all it learns);
        // the Private-Network header answers Chrome's local-network preflight
        res.Headers["Access-Control-Allow-Origin"] = "*";
        res.Headers["Access-Control-Allow-Methods"] = "GET";
        res.Headers["Access-Control-Allow-Private-Network"] = "true";
        res.Headers["Cache-Control"] = "no-store";
        var path = ctx.Request.Url?.AbsolutePath ?? "/";
        if (ctx.Request.HttpMethod == "OPTIONS")
        {
            res.StatusCode = 204;
        }
        else if (ctx.Request.HttpMethod == "GET" && path == "/status")
        {
            var bytes = Encoding.UTF8.GetBytes(_body);
            res.ContentType = "application/json";
            res.ContentLength64 = bytes.Length;
            res.OutputStream.Write(bytes, 0, bytes.Length);
        }
        else
        {
            res.StatusCode = 404;
        }
        res.Close();
    }

    public void Dispose()
    {
        try { _http.Stop(); _http.Close(); } catch { }
    }
}
