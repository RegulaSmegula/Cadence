using System.Diagnostics;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Text;
using Cadence.Core.Logging;
using Cadence.Core.Model;
using Windows.Graphics.Imaging;
using Windows.Storage.Streams;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.Graphics.Gdi;
using Windows.Win32.UI.Shell;

namespace Cadence.Services;

/// <summary>Finds a launcher's title and icon: a site's favicon, or the icon Windows shows for a path. Icons are PNGs of at most 128 px.</summary>
internal static class LauncherIcons
{
    private const uint MaxSide = 128;
    private const int MaxPageBytes = 1024 * 1024, MaxIconBytes = 4 * 1024 * 1024;
    /// <summary>Big enough for a 24 px icon at 200% scaling; keep looking for a larger one below this.</summary>
    private const uint GoodSide = 48;

    private static readonly Lazy<HttpClient> Http = new(() =>
    {
        var http = new HttpClient { Timeout = Timeout.InfiniteTimeSpan }; // ReadAsync has its own, which also covers the body
        // Some sites refuse a client that doesn't look like a browser.
        http.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0 (Windows NT 10.0; Win64; x64)");
        http.DefaultRequestHeaders.Accept.ParseAdd("text/html,image/png,image/*;q=0.9,*/*;q=0.8");
        return http;
    });

    /// <summary>The icon is null if there is none, or it can't be reached.</summary>
    public static async Task<(string Title, byte[]? Icon)> FindAsync(LauncherKind kind, string target, CancellationToken cancel)
    {
        if (kind == LauncherKind.Path) return await Task.Run(() => FromShellAsync(target), cancel);
        return Uri.TryCreate(target, UriKind.Absolute, out var uri) && LauncherList.IsWeb(uri)
            ? await Task.Run(() => FromWebAsync(uri, cancel), cancel)
            : (LauncherList.DefaultTitle(kind, target), null);
    }

    // ---------------------------------------------------------------- web

    private static async Task<(string, byte[]?)> FromWebAsync(Uri target, CancellationToken cancel)
    {
        var html = "";
        var page = target;
        if (await ReadAsync(target, MaxPageBytes, cancel) is var (bytes, address))
        {
            html = Encoding.UTF8.GetString(bytes);
            page = address;
        }

        var candidates = WebPage.Icons(html, page);
        candidates.Add(new Uri(page, "/favicon.ico"));
        // Sent on to another site, usually to sign in or for cookie consent: that site's icon is the wrong one.
        var moved = !SameSite(page.Host, target.Host);
        if (moved) candidates.Insert(0, new Uri(target, "/favicon.ico"));

        byte[]? best = null;
        uint bestSide = 0;
        foreach (var candidate in candidates.Distinct().Take(6))
        {
            if (await ReadAsync(candidate, MaxIconBytes, cancel) is not var (image, _)) continue;
            try
            {
                using var stream = new MemoryStream(image).AsRandomAccessStream();
                var (png, side) = await FitAsync(stream);
                if (side <= bestSide) continue;
                (best, bestSide) = (png, side);
                if (side >= GoodSide || (moved && candidate == candidates[0])) break;
            }
            catch (Exception e) when (IsUnreadable(e)) { } // an HTML error page, an SVG: try the next one
        }
        return (WebPage.Name(html, target), best);
    }

    private static bool SameSite(string a, string b) => Bare(a) == Bare(b);
    private static string Bare(string host) => host.StartsWith("www.", StringComparison.OrdinalIgnoreCase) ? host[4..] : host;

    /// <summary>A page or icon, cut off at <paramref name="limit"/> bytes, and the address it came from in the end. Null if it fails or takes over 5 s.</summary>
    private static async Task<(byte[] Bytes, Uri Address)?> ReadAsync(Uri uri, int limit, CancellationToken cancel)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        timeout.CancelAfter(TimeSpan.FromSeconds(5));
        try
        {
            using var response = await Http.Value.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
            if (!response.IsSuccessStatusCode) return null;
            await using var body = await response.Content.ReadAsStreamAsync(timeout.Token);
            var bytes = new MemoryStream();
            var buffer = new byte[16384];
            int read;
            while (bytes.Length < limit && (read = await body.ReadAsync(buffer, timeout.Token)) > 0) bytes.Write(buffer, 0, read);
            return (bytes.ToArray(), response.RequestMessage?.RequestUri ?? uri);
        }
        catch (Exception e) when (e is HttpRequestException or IOException or OperationCanceledException or NotSupportedException)
        {
            cancel.ThrowIfCancellationRequested();
            Log.Info($"launcher: {uri.Host} didn't answer ({e.GetType().Name})");
            return null;
        }
    }

    // ---------------------------------------------------------------- shell

    private static async Task<(string, byte[]?)> FromShellAsync(string target)
    {
        var path = LauncherStart.Expand(target);
        var title = LauncherList.DefaultTitle(LauncherKind.Path, path);
        try
        {
            if (Path.GetExtension(path).Equals(".exe", StringComparison.OrdinalIgnoreCase) && File.Exists(path)
                && FileVersionInfo.GetVersionInfo(path).FileDescription?.Trim() is { Length: > 0 } description) title = description;
            return ShellIcon(path) is var (pixels, width, height)
                ? (title, await EncodeAsync(pixels, BitmapAlphaMode.Premultiplied, width, height)) : (title, null);
        }
        catch (Exception e) when (IsUnreadable(e))
        {
            Log.Info($"launcher: no shell icon ({e.GetType().Name})");
            return (title, null);
        }
    }

    /// <summary>The icon as Explorer shows it: top-down BGRA, premultiplied. Null if the path doesn't exist.</summary>
    private static unsafe (byte[] Pixels, uint Width, uint Height)? ShellIcon(string path)
    {
        IShellItemImageFactory* factory;
        var iid = IShellItemImageFactory.IID_Guid;
        fixed (char* p = path)
            if (PInvoke.SHCreateItemFromParsingName(p, null, &iid, (void**)&factory) is { Failed: true } error)
            {
                Log.Info($"launcher: no shell item (0x{error.Value:X8})");
                return null;
            }
        HBITMAP bitmap = default;
        try
        {
            factory->GetImage(new SIZE((int)MaxSide, (int)MaxSide), SIIGBF.SIIGBF_ICONONLY, &bitmap);
            BITMAP size;
            if (PInvoke.GetObject((HGDIOBJ)bitmap.Value, sizeof(BITMAP), &size) == 0) return null;
            var (width, height) = (size.bmWidth, Math.Abs(size.bmHeight));
            var info = new BITMAPINFO();
            info.bmiHeader.biSize = (uint)sizeof(BITMAPINFOHEADER);
            info.bmiHeader.biWidth = width;
            info.bmiHeader.biHeight = -height; // top-down
            info.bmiHeader.biPlanes = 1;
            info.bmiHeader.biBitCount = 32;
            var pixels = new byte[width * height * 4];
            var screen = PInvoke.GetDC(default);
            int lines;
            fixed (byte* p = pixels) lines = PInvoke.GetDIBits(screen, bitmap, 0, (uint)height, p, &info, DIB_USAGE.DIB_RGB_COLORS);
            _ = PInvoke.ReleaseDC(default, screen);
            return lines == 0 ? null : (pixels, (uint)width, (uint)height);
        }
        finally
        {
            if (!bitmap.IsNull) PInvoke.DeleteObject((HGDIOBJ)bitmap.Value);
            factory->Release();
        }
    }

    // ---------------------------------------------------------------- images

    /// <summary>An image file chosen by the user, as an icon.</summary>
    public static async Task<byte[]> FromFileAsync(string path)
    {
        using var input = File.OpenRead(path).AsRandomAccessStream();
        return (await FitAsync(input)).Png;
    }

    /// <summary>Scales an image down to 128 px (never up) and gives its size. An .ico holds several; the largest is taken.</summary>
    private static async Task<(byte[] Png, uint Side)> FitAsync(IRandomAccessStream image)
    {
        var decoder = await BitmapDecoder.CreateAsync(image);
        IBitmapFrame frame = decoder;
        if (decoder.DecoderInformation.CodecId == BitmapDecoder.IcoDecoderId)
            for (uint i = 0; i < decoder.FrameCount; i++)
                if (await decoder.GetFrameAsync(i) is var next && next.PixelWidth > frame.PixelWidth) frame = next;

        var scale = Math.Min(1, (double)MaxSide / Math.Max(frame.PixelWidth, frame.PixelHeight));
        var width = (uint)Math.Max(1, Math.Round(frame.PixelWidth * scale));
        var height = (uint)Math.Max(1, Math.Round(frame.PixelHeight * scale));
        var transform = new BitmapTransform { ScaledWidth = width, ScaledHeight = height, InterpolationMode = BitmapInterpolationMode.Fant };
        var data = await frame.GetPixelDataAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Straight, transform,
            ExifOrientationMode.RespectExifOrientation, ColorManagementMode.ColorManageToSRgb);
        // The pixels come rotated by the EXIF orientation; the scaled size is that of the stored image.
        if (frame.OrientedPixelWidth != frame.PixelWidth) (width, height) = (height, width);
        return (await EncodeAsync(data.DetachPixelData(), BitmapAlphaMode.Straight, width, height), Math.Max(width, height));
    }

    private static async Task<byte[]> EncodeAsync(byte[] pixels, BitmapAlphaMode alpha, uint width, uint height)
    {
        using var output = new InMemoryRandomAccessStream();
        var encoder = await BitmapEncoder.CreateAsync(BitmapEncoder.PngEncoderId, output);
        encoder.SetPixelData(BitmapPixelFormat.Bgra8, alpha, width, height, 96, 96, pixels);
        await encoder.FlushAsync();
        output.Seek(0);
        using var bytes = new MemoryStream();
        await output.AsStreamForRead().CopyToAsync(bytes);
        return bytes.ToArray();
    }

    /// <summary>WIC and the shell report what they can't read as COM errors.</summary>
    private static bool IsUnreadable(Exception e) =>
        e is COMException or IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or InvalidCastException;
}
