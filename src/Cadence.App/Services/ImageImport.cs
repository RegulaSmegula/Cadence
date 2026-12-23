using System.Runtime.InteropServices;
using Microsoft.Windows.Storage.Pickers;
using Cadence.Core.Logging;
using Cadence.Core.Model;
using Cadence.Core.Storage;
using Cadence.ViewModels;
using Windows.Foundation;
using Windows.Graphics.Imaging;
using Windows.Storage.Streams;

namespace Cadence.Services;

/// <summary>Imports images into the data folder: of projects, and in descriptions and documents.</summary>
internal static class ImageImport
{
    private const double MaxSide = 1920;
    /// <summary>In a text: a whole 1440p screen stays sharp, and a long screenshot of a page stays readable.</summary>
    private const double MaxInlineWidth = 2560, MaxInlineHeight = 8192;
    /// <summary>In a text, an image stays a PNG (sharp letters), unless it was a JPEG or is bigger than this: then it's most likely a photo.</summary>
    private const int MaxInlinePng = 1536 * 1024;

    /// <summary>Asks for an image file and imports it as a project image: the asset's name.</summary>
    public static async Task<string?> PickAsync() =>
        App.Data.Store is { } store ? await PickAsync(path => ImportAsync(store, path)) : null;

    /// <summary>Asks for an image file for a text: the Markdown that shows it.</summary>
    public static async Task<string?> PickInlineAsync() =>
        App.Data.Store is { } store ? await PickAsync(path => ImportInlineAsync(store, path)) : null;

    /// <summary>Imports a pasted or dropped file for a text: the Markdown that shows it. Null if it isn't an image (a notice says so).</summary>
    public static async Task<string?> ImportInlineAsync(string path) =>
        App.Data.Store is { } store ? await TryAsync(() => ImportInlineAsync(store, path), Path.GetFileName(path)) : null;

    /// <summary>The same for an image without a file, such as a screenshot.</summary>
    public static async Task<string?> ImportInlineAsync(IRandomAccessStream image) =>
        App.Data.Store is { } store ? await TryAsync(async () => Markdown.Image(await ImportAsync(store, image, inline: true), "image"), "it") : null;

    private static async Task<string> ImportInlineAsync(DataStore store, string path)
    {
        using var input = File.OpenRead(path).AsRandomAccessStream();
        return Markdown.Image(await ImportAsync(store, input, inline: true), Path.GetFileNameWithoutExtension(path));
    }

    /// <summary>Asks for an image file and imports it. Null when cancelled or unreadable (a notice says why).</summary>
    public static async Task<T?> PickAsync<T>(Func<string, Task<T>> import) where T : class
    {
        var picker = new FileOpenPicker(App.Window.AppWindow.Id) { SuggestedStartLocation = PickerLocationId.PicturesLibrary };
        foreach (var type in (string[])[".jpg", ".jpeg", ".png", ".webp", ".bmp", ".gif", ".tif", ".tiff", ".heic", ".avif", ".ico"]) picker.FileTypeFilter.Add(type);
        if (await picker.PickSingleFileAsync() is not { } file) return null;
        return await TryAsync(() => import(file.Path), Path.GetFileName(file.Path));
    }

    /// <summary>Runs an import off the UI thread. Null, with a notice, when Windows can't read the image.</summary>
    private static async Task<T?> TryAsync<T>(Func<Task<T>> import, string name) where T : class
    {
        try { return await Task.Run(import); }
        // WIC reports unknown or damaged images as COM errors.
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or COMException or ArgumentException or NotSupportedException)
        {
            Log.Error("image import failed", e);
            App.Window.ViewModel.Show(new Notice
            {
                Key = "image",
                Title = "That image can't be used",
                Message = $"Windows couldn't read {name}. Try a JPG or PNG.",
                Severity = Microsoft.UI.Xaml.Controls.InfoBarSeverity.Error,
            });
            return null;
        }
    }

    private static async Task<string> ImportAsync(DataStore store, string path)
    {
        using var input = File.OpenRead(path).AsRandomAccessStream();
        return await ImportAsync(store, input, inline: false);
    }

    /// <summary>Scales down what is too large, re-encodes (JPEG q90, or PNG if it has transparency or may have small letters in it) and stores it by hash.</summary>
    private static async Task<string> ImportAsync(DataStore store, IRandomAccessStream input, bool inline)
    {
        var decoder = await BitmapDecoder.CreateAsync(input);
        var scale = Math.Min(1, inline
            ? Math.Min(MaxInlineWidth / decoder.OrientedPixelWidth, MaxInlineHeight / decoder.OrientedPixelHeight)
            : MaxSide / Math.Max(decoder.PixelWidth, decoder.PixelHeight));
        var width = (uint)Math.Max(1, Math.Round(decoder.PixelWidth * scale));
        var height = (uint)Math.Max(1, Math.Round(decoder.PixelHeight * scale));
        var transform = new BitmapTransform { ScaledWidth = width, ScaledHeight = height, InterpolationMode = BitmapInterpolationMode.Fant };
        var data = await decoder.GetPixelDataAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Straight, transform,
            ExifOrientationMode.RespectExifOrientation, ColorManagementMode.ColorManageToSRgb);
        var pixels = data.DetachPixelData();
        // The pixels come rotated by the EXIF orientation; the scaled size is that of the stored image.
        if (decoder.OrientedPixelWidth != decoder.PixelWidth) (width, height) = (height, width);

        var transparent = false;
        for (var i = 3; i < pixels.Length && !transparent; i += 4) transparent = pixels[i] != 255;

        var sharp = inline && decoder.DecoderInformation.CodecId != BitmapDecoder.JpegDecoderId;
        var png = transparent || sharp ? await EncodeAsync(pixels, width, height, png: true, transparent) : null;
        return png is not null && (transparent || png.Length <= MaxInlinePng)
            ? store.AddAsset(png, ".png")
            : store.AddAsset(await EncodeAsync(pixels, width, height, png: false, transparent), ".jpg");
    }

    private static async Task<byte[]> EncodeAsync(byte[] pixels, uint width, uint height, bool png, bool transparent)
    {
        using var output = new InMemoryRandomAccessStream();
        var options = new BitmapPropertySet();
        if (!png) options.Add("ImageQuality", new BitmapTypedValue(0.9f, PropertyType.Single));
        var encoder = await BitmapEncoder.CreateAsync(png ? BitmapEncoder.PngEncoderId : BitmapEncoder.JpegEncoderId, output, options);
        encoder.SetPixelData(BitmapPixelFormat.Bgra8, transparent ? BitmapAlphaMode.Straight : BitmapAlphaMode.Ignore, width, height, 96, 96, pixels);
        await encoder.FlushAsync();

        output.Seek(0);
        using var bytes = new MemoryStream();
        await output.AsStreamForRead().CopyToAsync(bytes);
        return bytes.ToArray();
    }
}
