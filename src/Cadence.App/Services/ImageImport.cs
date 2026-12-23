using System.Runtime.InteropServices;
using Microsoft.Windows.Storage.Pickers;
using Cadence.Core.Logging;
using Cadence.Core.Storage;
using Cadence.ViewModels;
using Windows.Foundation;
using Windows.Graphics.Imaging;
using Windows.Storage.Streams;

namespace Cadence.Services;

/// <summary>Imports project images into the data folder.</summary>
internal static class ImageImport
{
    private const double MaxSide = 1920;

    /// <summary>Asks for an image file and imports it as a project image: the asset's name.</summary>
    public static async Task<string?> PickAsync() =>
        App.Data.Store is { } store ? await PickAsync(path => ImportAsync(store, path)) : null;

    /// <summary>Asks for an image file and imports it. Null when cancelled or unreadable (a notice says why).</summary>
    public static async Task<T?> PickAsync<T>(Func<string, Task<T>> import) where T : class
    {
        var picker = new FileOpenPicker(App.Window.AppWindow.Id) { SuggestedStartLocation = PickerLocationId.PicturesLibrary };
        foreach (var type in (string[])[".jpg", ".jpeg", ".png", ".webp", ".bmp", ".gif", ".tif", ".tiff", ".heic", ".avif", ".ico"]) picker.FileTypeFilter.Add(type);
        if (await picker.PickSingleFileAsync() is not { } file) return null;
        try { return await Task.Run(() => import(file.Path)); }
        // WIC reports unknown or damaged images as COM errors.
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or COMException or ArgumentException or NotSupportedException)
        {
            Log.Error("image import failed", e);
            App.Window.ViewModel.Show(new Notice
            {
                Key = "image",
                Title = "That image can't be used",
                Message = $"Windows couldn't read {Path.GetFileName(file.Path)}. Try a JPG or PNG.",
                Severity = Microsoft.UI.Xaml.Controls.InfoBarSeverity.Error,
            });
            return null;
        }
    }

    /// <summary>Scales to at most 1920 px, re-encodes (JPEG q90, or PNG if it has transparency) and stores it by hash.</summary>
    private static async Task<string> ImportAsync(DataStore store, string path)
    {
        using var input = File.OpenRead(path).AsRandomAccessStream();
        var decoder = await BitmapDecoder.CreateAsync(input);
        var scale = Math.Min(1, MaxSide / Math.Max(decoder.PixelWidth, decoder.PixelHeight));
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

        using var output = new InMemoryRandomAccessStream();
        var options = new BitmapPropertySet();
        if (!transparent) options.Add("ImageQuality", new BitmapTypedValue(0.9f, PropertyType.Single));
        var encoder = await BitmapEncoder.CreateAsync(transparent ? BitmapEncoder.PngEncoderId : BitmapEncoder.JpegEncoderId, output, options);
        encoder.SetPixelData(BitmapPixelFormat.Bgra8, transparent ? BitmapAlphaMode.Straight : BitmapAlphaMode.Ignore, width, height, 96, 96, pixels);
        await encoder.FlushAsync();

        output.Seek(0);
        using var bytes = new MemoryStream();
        await output.AsStreamForRead().CopyToAsync(bytes);
        return store.AddAsset(bytes.ToArray(), transparent ? ".png" : ".jpg");
    }
}
