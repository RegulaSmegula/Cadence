using System.Numerics;
using Microsoft.UI.Composition;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;

namespace Cadence.Controls;

/// <summary>A soft shadow behind a title on an image.</summary>
internal static class TextShadow
{
    /// <summary>Draws the shadow in <paramref name="host"/>, an empty element behind the text with the same position and size.</summary>
    public static void Attach(TextBlock text, FrameworkElement host)
    {
        var compositor = ElementCompositionPreview.GetElementVisual(host).Compositor;
        var shadow = compositor.CreateDropShadow();
        shadow.BlurRadius = 10;
        shadow.Opacity = 0.7f;
        shadow.Offset = new Vector3(0, 1, 0);
        var sprite = compositor.CreateSpriteVisual();
        sprite.Shadow = shadow;
        ElementCompositionPreview.SetElementChildVisual(host, sprite);
        void Update()
        {
            sprite.Size = new Vector2((float)text.ActualWidth, (float)text.ActualHeight);
            shadow.Mask = text.GetAlphaMask();
        }
        text.SizeChanged += (_, _) => Update();
        text.RegisterPropertyChangedCallback(TextBlock.TextProperty, (_, _) => text.DispatcherQueue.TryEnqueue(Update));
        if (text.ActualWidth > 0) Update();
    }
}
