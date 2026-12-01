using System;
using System.Buffers;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Drawing = System.Drawing;
using static Dako.ShellStrings;

namespace Dako;

internal sealed class ScreenRegionWatch(Window view, Drawing.Rectangle pixels) : IDisposable
{
    private readonly CancellationTokenSource lifetime = new();
    private byte[]? last;
    private IDisposable? sampling;

    internal FrameworkElement CreateView()
    {
        OverlayHost.ExcludeFromCapture(view);
        var panel = new DockPanel { Margin = (Thickness)view.FindResource("Spacing.16") };
        var status = UtilityUi.Text(Text("RegionWatchActive"));
        System.Windows.Automation.AutomationProperties.SetLiveSetting(status, System.Windows.Automation.AutomationLiveSetting.Polite);
        DockPanel.SetDock(status, Dock.Top);
        panel.Children.Add(status);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal };
        DockPanel.SetDock(buttons, Dock.Bottom);
        panel.Children.Add(buttons);
        var result = new TextBox { IsReadOnly = true, TextWrapping = TextWrapping.Wrap,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        System.Windows.Automation.AutomationProperties.SetName(result, Text("RegionWatchText"));
        panel.Children.Add(result);
        buttons.Children.Add(UtilityUi.Button(Text("Copy"), () => { if (result.Text.Length > 0) Clipboard.SetText(result.Text); }));
        buttons.Children.Add(UtilityUi.Button(Text("RegionWatchStop"), view.Close));
        view.Loaded += (_, _) =>
        {
            _ = Read();
            sampling = UiScheduler.Current.EveryAsync(view.Dispatcher, TimeSpan.FromSeconds(3), Read);
        };
        return panel;

        async Task Read()
        {
            if (lifetime.IsCancellationRequested || reading)
                return;
            reading = true;
            var token = lifetime.Token;
            try
            {
                var value = await Task.Run<(byte[] Hash, string Text)?>(async () =>
                {
                    var capture = ScreenCapture.Grab(pixels);
                    var hash = Hash(capture);
                    if (last is not null && hash.AsSpan().SequenceEqual(last))
                        return null;
                    token.ThrowIfCancellationRequested();
                    var content = await ScreenCapture.ReadText(capture).ConfigureAwait(false);
                    return (hash, content);
                }, token);
                if (!token.IsCancellationRequested && value is { } changed)
                {
                    last = changed.Hash;
                    result.Text = changed.Text;
                    status.Text = changed.Text.Length == 0 ? Text("RegionWatchNoText") :
                        string.Format(Text("RegionWatchUpdated"), DateTime.Now.ToString("T"));
                }
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { }
            catch (Exception error)
            {
                SettingsStore.Log(error);
                if (!token.IsCancellationRequested)
                {
                    status.Text = error.Message;
                    sampling?.Dispose();
                    sampling = null;
                }
            }
            finally { reading = false; }
        }
    }

    private bool reading;

    private static byte[] Hash(BitmapSource source)
    {
        var stride = checked(source.PixelWidth * 4);
        var bytes = ArrayPool<byte>.Shared.Rent(checked(stride * source.PixelHeight));
        try
        {
            var converted = new FormatConvertedBitmap(source, PixelFormats.Bgra32, null, 0);
            converted.CopyPixels(bytes, stride, 0);
            return SHA256.HashData(bytes.AsSpan(0, stride * source.PixelHeight));
        }
        finally { ArrayPool<byte>.Shared.Return(bytes, clearArray: true); }
    }

    public void Dispose()
    {
        sampling?.Dispose();
        lifetime.Cancel();
        lifetime.Dispose();
    }
}
