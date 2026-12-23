using System.Numerics;
using Microsoft.Graphics.Canvas;
using Microsoft.Graphics.Canvas.Effects;
using Microsoft.UI.Composition;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Media;

namespace Cadence.Controls;

/// <summary>
/// Shows a blurred copy of the source in <c>surface</c> and hides the original. Unlike an in-app AcrylicBrush,
/// which can't see Mica or Acrylic (Windows draws those under the app) and turns them grey, this blurs only the
/// app's content, so the window backdrop stays visible.
/// <para>
/// <c>layer</c> holds the surface and the scrim tint above it. It replaces the original in one frame, without a
/// fade: on an HDR display Windows draws a partly transparent layer, and the copy, with lighter translucent fills
/// than the original, so any cross-fade flashed the cards lighter at its start and end (on Mica and Acrylic).
/// The layer and the copy stay in place, hidden, so the first frame of the blur is never empty.
/// </para>
/// </summary>
public sealed class ElementBlur
{
    private const float Amount = 24;

    // WinUI's own acrylic noise (in the Windows App SDK framework). A blur turns the cards into soft gradients
    // that band visibly in 8-bit colour on smooth backgrounds (Mica Alt); a faint noise breaks the steps up.
    private static readonly Uri NoiseUri = new("ms-appx:///Microsoft.UI.Xaml/Assets/NoiseAsset_256x256_PNG.png");

    private readonly FrameworkElement _source;
    private readonly Visual _layer;
    private readonly Visual _original;
    private readonly CompositionVisualSurface _surface;

    public ElementBlur(FrameworkElement source, FrameworkElement layer, FrameworkElement surface)
    {
        _source = source;
        _layer = ElementCompositionPreview.GetElementVisual(layer);
        var compositor = _layer.Compositor;
        _layer.Opacity = 0;

        _original = ElementCompositionPreview.GetElementVisual(source);

        _surface = compositor.CreateVisualSurface();
        _surface.SourceVisual = _original; // the compositor only draws the copy while the layer is shown
        var blur = new GaussianBlurEffect
        {
            BlurAmount = Amount,
            BorderMode = EffectBorderMode.Hard,
            Optimization = EffectOptimization.Quality, // Balanced/Speed blur a scaled-down copy: blocky on smooth backgrounds (Mica Alt)
            Source = new CompositionEffectSourceParameter("source"),
        };
        var noise = new OpacityEffect
        {
            Opacity = 0.02f, // as in AcrylicBrush; the texture itself is opaque
            Source = new BorderEffect
            {
                ExtendX = CanvasEdgeBehavior.Wrap,
                ExtendY = CanvasEdgeBehavior.Wrap,
                Source = new CompositionEffectSourceParameter("noise"),
            },
        };
        var effect = new CompositeEffect { Mode = CanvasComposite.SourceOver, Sources = { blur, noise } };
        var brush = compositor.CreateEffectFactory(effect).CreateBrush();
        brush.SetSourceParameter("source", compositor.CreateSurfaceBrush(_surface));
        var noiseBrush = compositor.CreateSurfaceBrush(LoadedImageSurface.StartLoadFromUri(NoiseUri));
        noiseBrush.Stretch = CompositionStretch.None;
        brush.SetSourceParameter("noise", noiseBrush);
        var sprite = compositor.CreateSpriteVisual();
        sprite.Brush = brush;
        sprite.RelativeSizeAdjustment = Vector2.One;
        ElementCompositionPreview.SetElementChildVisual(surface, sprite);
        source.SizeChanged += (_, _) => Resize();
    }

    public void Show() => Set(true);

    public void Hide() => Set(false);

    private void Set(bool blurred)
    {
        if (blurred) Resize();
        _layer.Opacity = blurred ? 1 : 0;
        _original.Opacity = blurred ? 0 : 1;
    }

    private void Resize() => _surface.SourceSize = new Vector2((float)_source.ActualWidth, (float)_source.ActualHeight);
}
