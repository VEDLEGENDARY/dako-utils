using System;
using System.Collections.Generic;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using Dako.Motion;

namespace Dako;

internal sealed class RecordingClickFeedback : IDisposable
{
    private readonly IDisposable? subscription;
    private readonly HashSet<Window> active = [];
    private int queued;
    private bool disposed;

    internal RecordingClickFeedback(InputHookService? input, Dispatcher dispatcher, bool includeInVideo)
    {
        subscription = input?.Subscribe(null, mouse =>
        {
            if (mouse.Message != 0x201 || (mouse.Flags & 1) != 0 || disposed ||
                Interlocked.Exchange(ref queued, 1) != 0) return false;
            var point = System.Windows.Forms.Cursor.Position;
            dispatcher.InvokeAsync(() =>
            {
                Interlocked.Exchange(ref queued, 0);
                if (!disposed) Show(point, includeInVideo);
            }, DispatcherPriority.Input);
            return false;
        }, mouseMoves: false);
    }

    private void Show(System.Drawing.Point point, bool includeInVideo)
    {
        if (Theme.Environment.Motion != MotionLevel.Full || Theme.Environment.ContrastActive || active.Count >= 4) return;
        const int size = 46;
        var window = OverlayHost.Create(ShellStrings.Text("CaptureRecordAction"), false, size, size, layered: true);
        window.WindowStartupLocation = WindowStartupLocation.Manual;
        var ring = new Border { BorderThickness = new Thickness(2), CornerRadius = new CornerRadius(size / 2d),
            RenderTransformOrigin = new Point(.5, .5) };
        ring.SetResourceReference(Border.BorderBrushProperty, "Recording.Signal");
        var scale = new ScaleTransform(1, 1);
        ring.RenderTransform = scale;
        window.Content = ring;
        if (!includeInVideo) OverlayHost.ExcludeFromCapture(window);
        OverlayHost.SetClickThrough(window, true);
        var bounds = new System.Drawing.Rectangle(point.X - size / 2, point.Y - size / 2, size, size);
        WindowStateHelper.PlacePhysical(window, bounds);
        window.Closed += (_, _) => active.Remove(window);
        active.Add(window);
        window.Show();
        WindowStateHelper.PlacePhysical(window, bounds);
        var fade = Tokens.Fade(1, 0, Tokens.PanelFade);
        fade.Completed += (_, _) => { if (active.Contains(window)) window.Close(); };
        MotionEffects.Apply(ring, UIElement.OpacityProperty, fade);
        var swell = SpringAnimation.Bake(Tokens.Tap, .22, 1);
        MotionEffects.Apply(scale, ScaleTransform.ScaleXProperty, swell);
        MotionEffects.Apply(scale, ScaleTransform.ScaleYProperty, swell);
    }

    public void Dispose()
    {
        disposed = true;
        subscription?.Dispose();
        foreach (var window in new List<Window>(active)) window.Close();
    }
}
