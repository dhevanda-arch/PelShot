using System.Diagnostics;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;

namespace PelShot;

public enum WebsiteViewportPreset
{
    Desktop,
    Laptop,
    Mobile
}

public sealed class WebsiteCaptureOptions
{
    public string Url { get; init; } = string.Empty;
    public bool FullPage { get; init; } = true;
    public WebsiteViewportPreset Preset { get; init; } = WebsiteViewportPreset.Desktop;
    public int SettleDelayMs { get; init; } = 850;
}

public sealed class WebsiteCaptureResult : IDisposable
{
    public bool IsSuccess { get; init; }
    public Bitmap? Image { get; init; }
    public string FinalUrl { get; init; } = string.Empty;
    public string? ErrorMessage { get; init; }

    public void Dispose()
    {
        Image?.Dispose();
    }
}

public static class WebsiteCapturer
{
    private const int MaxFullPageHeightPx = 16000;
    private static readonly HttpClient LocalHttp = new() { Timeout = TimeSpan.FromSeconds(5) };

    public static (int Width, int Height, bool IsMobile) GetViewportDimensions(WebsiteViewportPreset preset) => preset switch
    {
        WebsiteViewportPreset.Laptop => (1280, 800, false),
        WebsiteViewportPreset.Mobile => (390, 844, true),
        _ => (1440, 900, false)
    };

    public static string? NormalizeUrl(string rawInput)
    {
        string trimmed = rawInput.Trim();
        if (string.IsNullOrEmpty(trimmed)) return null;

        if (!trimmed.StartsWith("http://", StringComparison.OrdinalIgnoreCase) &&
            !trimmed.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
        {
            trimmed = "https://" + trimmed;
        }

        if (Uri.TryCreate(trimmed, UriKind.Absolute, out var uri) &&
            (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps) &&
            !string.IsNullOrWhiteSpace(uri.Host))
        {
            return uri.AbsoluteUri;
        }

        return null;
    }

    public static string? FindChromiumBrowserPath()
    {
        string programFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        string programFilesX86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
        string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);

        string[] candidates = new string[]
        {
            Path.Combine(programFilesX86, "Microsoft", "Edge", "Application", "msedge.exe"),
            Path.Combine(programFiles, "Microsoft", "Edge", "Application", "msedge.exe"),
            Path.Combine(localAppData, "Microsoft", "Edge", "Application", "msedge.exe"),
            Path.Combine(programFiles, "Google", "Chrome", "Application", "chrome.exe"),
            Path.Combine(programFilesX86, "Google", "Chrome", "Application", "chrome.exe"),
            Path.Combine(localAppData, "Google", "Chrome", "Application", "chrome.exe"),
            Path.Combine(programFiles, "BraveSoftware", "Brave-Browser", "Application", "brave.exe")
        };

        foreach (string path in candidates)
        {
            if (!string.IsNullOrEmpty(path) && File.Exists(path))
            {
                return path;
            }
        }
        return null;
    }

    public static async Task<WebsiteCaptureResult> CaptureAsync(
        WebsiteCaptureOptions options,
        IProgress<string>? statusProgress,
        CancellationToken ct = default)
    {
        string? normalizedUrl = NormalizeUrl(options.Url);
        if (normalizedUrl == null)
        {
            return new WebsiteCaptureResult
            {
                IsSuccess = false,
                ErrorMessage = "Please enter a valid website URL (e.g. https://example.com)."
            };
        }

        string? browserPath = FindChromiumBrowserPath();
        if (browserPath == null)
        {
            return new WebsiteCaptureResult
            {
                IsSuccess = false,
                ErrorMessage = "Microsoft Edge or Google Chrome was not found on this PC."
            };
        }

        int debugPort = GetFreeTcpPort();
        string tempProfile = Path.Combine(Path.GetTempPath(), $"PelShot_WebCap_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempProfile);

        Process? browserProc = null;
        ClientWebSocket? ws = null;

        try
        {
            statusProgress?.Report("Starting headless browser...");
            var (vpWidth, vpHeight, isMobile) = GetViewportDimensions(options.Preset);

            string args =
                $"--headless=new --disable-gpu --hide-scrollbars --no-first-run " +
                $"--no-default-browser-check --disable-extensions --disable-background-networking " +
                $"--mute-audio --remote-debugging-port={debugPort} --remote-allow-origins=* " +
                $"--window-size={vpWidth},{vpHeight} --user-data-dir=\"{tempProfile}\" about:blank";

            var psi = new ProcessStartInfo
            {
                FileName = browserPath,
                Arguments = args,
                CreateNoWindow = true,
                UseShellExecute = false
            };

            browserProc = Process.Start(psi);
            if (browserProc == null)
            {
                return new WebsiteCaptureResult
                {
                    IsSuccess = false,
                    ErrorMessage = "Failed to start headless browser process."
                };
            }

            string? wsUrl = await WaitForDevToolsWebSocketUrlAsync(debugPort, ct).ConfigureAwait(false);
            if (string.IsNullOrEmpty(wsUrl))
            {
                return new WebsiteCaptureResult
                {
                    IsSuccess = false,
                    ErrorMessage = "Timed out connecting to browser DevTools."
                };
            }

            ws = new ClientWebSocket();
            await ws.ConnectAsync(new Uri(wsUrl), ct).ConfigureAwait(false);

            int cmdId = 1;
            await SendAndWaitAsync(ws, cmdId++, "Page.enable", null, ct).ConfigureAwait(false);

            await SendAndWaitAsync(ws, cmdId++, "Emulation.setDeviceMetricsOverride", new
            {
                width = vpWidth,
                height = vpHeight,
                deviceScaleFactor = 1,
                mobile = isMobile
            }, ct).ConfigureAwait(false);

            statusProgress?.Report($"Loading {new Uri(normalizedUrl).Host}...");
            await SendAndWaitAsync(ws, cmdId++, "Page.navigate", new { url = normalizedUrl }, ct).ConfigureAwait(false);

            // Wait for Page.loadEventFired (with graceful timeout for pages with endless trackers)
            await WaitForEventAsync(ws, "Page.loadEventFired", 15000, ct).ConfigureAwait(false);

            if (options.SettleDelayMs > 0)
            {
                statusProgress?.Report("Waiting for fonts and images...");
                await Task.Delay(options.SettleDelayMs, ct).ConfigureAwait(false);
            }

            string? base64Png;
            if (options.FullPage)
            {
                statusProgress?.Report("Measuring full page height...");
                using var metricsDoc = await SendAndWaitAsync(ws, cmdId++, "Page.getLayoutMetrics", null, ct).ConfigureAwait(false);
                int captureHeight = ExtractContentHeight(metricsDoc.RootElement, vpHeight);

                statusProgress?.Report($"Rendering full page ({vpWidth} × {captureHeight} px)...");
                using var shotDoc = await SendAndWaitAsync(ws, cmdId++, "Page.captureScreenshot", new
                {
                    format = "png",
                    fromSurface = true,
                    captureBeyondViewport = true,
                    clip = new
                    {
                        x = 0,
                        y = 0,
                        width = vpWidth,
                        height = captureHeight,
                        scale = 1
                    }
                }, ct).ConfigureAwait(false);

                base64Png = ExtractScreenshotBase64(shotDoc.RootElement);
            }
            else
            {
                statusProgress?.Report($"Rendering viewport ({vpWidth} × {vpHeight} px)...");
                using var shotDoc = await SendAndWaitAsync(ws, cmdId++, "Page.captureScreenshot", new
                {
                    format = "png",
                    fromSurface = true
                }, ct).ConfigureAwait(false);

                base64Png = ExtractScreenshotBase64(shotDoc.RootElement);
            }

            if (string.IsNullOrEmpty(base64Png))
            {
                return new WebsiteCaptureResult
                {
                    IsSuccess = false,
                    ErrorMessage = "Browser returned an empty screenshot."
                };
            }

            byte[] pngBytes = Convert.FromBase64String(base64Png);
            Bitmap detachedBitmap;
            using (var ms = new MemoryStream(pngBytes))
            using (var tempBmp = new Bitmap(ms))
            {
                detachedBitmap = new Bitmap(tempBmp);
            }

            return new WebsiteCaptureResult
            {
                IsSuccess = true,
                Image = detachedBitmap,
                FinalUrl = normalizedUrl
            };
        }
        catch (OperationCanceledException)
        {
            return new WebsiteCaptureResult
            {
                IsSuccess = false,
                ErrorMessage = "Capture cancelled."
            };
        }
        catch (Exception ex)
        {
            return new WebsiteCaptureResult
            {
                IsSuccess = false,
                ErrorMessage = $"Website capture failed: {ex.Message}"
            };
        }
        finally
        {
            if (ws != null)
            {
                try { ws.Dispose(); } catch { }
            }

            if (browserProc != null)
            {
                try
                {
                    if (!browserProc.HasExited)
                    {
                        browserProc.Kill(entireProcessTree: true);
                        browserProc.WaitForExit(1500);
                    }
                }
                catch { }
                finally
                {
                    browserProc.Dispose();
                }
            }

            try
            {
                if (Directory.Exists(tempProfile))
                {
                    Directory.Delete(tempProfile, recursive: true);
                }
            }
            catch { }
        }
    }

    private static int GetFreeTcpPort()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        int port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        return port;
    }

    private static async Task<string?> WaitForDevToolsWebSocketUrlAsync(int port, CancellationToken ct)
    {
        string listUrl = $"http://127.0.0.1:{port}/json/list";
        var deadline = DateTime.UtcNow.AddSeconds(12);

        while (DateTime.UtcNow < deadline && !ct.IsCancellationRequested)
        {
            try
            {
                string json = await LocalHttp.GetStringAsync(listUrl, ct).ConfigureAwait(false);
                using var doc = JsonDocument.Parse(json);
                if (doc.RootElement.ValueKind == JsonValueKind.Array)
                {
                    foreach (var item in doc.RootElement.EnumerateArray())
                    {
                        string type = item.TryGetProperty("type", out var tEl) ? (tEl.GetString() ?? string.Empty) : string.Empty;
                        if (type == "page" && item.TryGetProperty("webSocketDebuggerUrl", out var wsEl))
                        {
                            string? url = wsEl.GetString();
                            if (!string.IsNullOrEmpty(url)) return url;
                        }
                    }
                }
            }
            catch
            {
                // Browser still booting
            }

            await Task.Delay(150, ct).ConfigureAwait(false);
        }

        return null;
    }

    private static async Task<JsonDocument> SendAndWaitAsync(
        ClientWebSocket ws,
        int id,
        string method,
        object? parameters,
        CancellationToken ct)
    {
        object payload = parameters != null
            ? new { id, method, @params = parameters }
            : new { id, method };

        byte[] bytes = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(payload));
        await ws.SendAsync(new ArraySegment<byte>(bytes), WebSocketMessageType.Text, true, ct).ConfigureAwait(false);

        while (!ct.IsCancellationRequested)
        {
            string message = await ReceiveFullMessageAsync(ws, ct).ConfigureAwait(false);
            var doc = JsonDocument.Parse(message);
            if (doc.RootElement.TryGetProperty("id", out var idEl) && idEl.ValueKind == JsonValueKind.Number && idEl.GetInt32() == id)
            {
                return doc;
            }
            doc.Dispose();
        }

        throw new OperationCanceledException(ct);
    }

    private static async Task WaitForEventAsync(ClientWebSocket ws, string eventMethod, int timeoutMs, CancellationToken ct)
    {
        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeoutCts.CancelAfter(timeoutMs);

        try
        {
            while (!timeoutCts.IsCancellationRequested)
            {
                string message = await ReceiveFullMessageAsync(ws, timeoutCts.Token).ConfigureAwait(false);
                using var doc = JsonDocument.Parse(message);
                if (doc.RootElement.TryGetProperty("method", out var mEl) &&
                    string.Equals(mEl.GetString(), eventMethod, StringComparison.Ordinal))
                {
                    return;
                }
            }
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            // Timed out waiting for loadEventFired; proceed with best-effort capture
        }
    }

    private static async Task<string> ReceiveFullMessageAsync(ClientWebSocket ws, CancellationToken ct)
    {
        byte[] buffer = new byte[65536];
        using var ms = new MemoryStream();

        while (true)
        {
            var result = await ws.ReceiveAsync(new ArraySegment<byte>(buffer), ct).ConfigureAwait(false);
            if (result.MessageType == WebSocketMessageType.Close)
            {
                throw new IOException("Browser closed DevTools connection unexpectedly.");
            }

            ms.Write(buffer, 0, result.Count);
            if (result.EndOfMessage)
            {
                break;
            }
        }

        return Encoding.UTF8.GetString(ms.ToArray());
    }

    private static int ExtractContentHeight(JsonElement root, int fallbackHeight)
    {
        if (root.TryGetProperty("result", out var res))
        {
            if (res.TryGetProperty("cssContentSize", out var cssSize) &&
                cssSize.TryGetProperty("height", out var h1) &&
                h1.TryGetDouble(out double d1) && d1 > 0)
            {
                return Math.Clamp((int)Math.Ceiling(d1), fallbackHeight, MaxFullPageHeightPx);
            }

            if (res.TryGetProperty("contentSize", out var contentSize) &&
                contentSize.TryGetProperty("height", out var h2) &&
                h2.TryGetDouble(out double d2) && d2 > 0)
            {
                return Math.Clamp((int)Math.Ceiling(d2), fallbackHeight, MaxFullPageHeightPx);
            }
        }
        return fallbackHeight;
    }

    private static string? ExtractScreenshotBase64(JsonElement root)
    {
        if (root.TryGetProperty("result", out var res) &&
            res.TryGetProperty("data", out var dataEl))
        {
            return dataEl.GetString();
        }
        return null;
    }
}
