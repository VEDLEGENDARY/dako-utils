using System.IO;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using Windows.UI;
using Windows.UI.Composition;
using Windows.UI.Composition.Desktop;
using WinRT;

internal static class CompositionSpike
{
    internal static void Run(string kind, string ready)
    {
        var app = new Application();
        var host = new Window
        {
            Width = 580, Height = 310, WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize,
            Title = "Dako Composition spike", WindowStartupLocation = WindowStartupLocation.CenterScreen,
            AllowsTransparency = kind == "layered", Background = kind == "layered" ? Brushes.Transparent : Brushes.Black
        };
        app.Startup += async (_, _) =>
        {
            try
            {
                var options = new QueueOptions(Marshal.SizeOf<QueueOptions>(), 2, 2);
                Marshal.ThrowExceptionForHR(CreateDispatcherQueueController(options, out var queue));
                try
                {
                    using var compositor = new Compositor();
                    IntPtr handle = new WindowInteropHelper(host).EnsureHandle();
                    int enabled = 1;
                    int acrylic = 3;
                    int hostBackdrop = DwmSetWindowAttribute(handle, 17, ref enabled, sizeof(int));
                    int systemBackdrop = DwmSetWindowAttribute(handle, 38, ref acrylic, sizeof(int));
                    using var target = Target(compositor, handle);
                    using var root = compositor.CreateContainerVisual();
                    target.Root = root;
                    using var body = compositor.CreateSpriteVisual();
                    root.Children.InsertAtTop(body);
                    var dpi = VisualTreeHelper.GetDpi(host);
                    float x = (float)dpi.DpiScaleX, y = (float)dpi.DpiScaleY;
                    body.Size = new Vector2(460 * x, 200 * y);
                    body.CenterPoint = new Vector3(230 * x, 100 * y, 0);
                    body.Offset = new Vector3(60 * x, 54 * y, 0);
                    using var clip = compositor.CreateInsetClip();
                    body.Clip = clip;
                    using var backdrop = compositor.CreateHostBackdropBrush();
                    body.Brush = backdrop;
                    using var veil = compositor.CreateSpriteVisual();
                    using var tint = compositor.CreateColorBrush(Windows.UI.Color.FromArgb(161, 30, 49, 78));
                    veil.RelativeSizeAdjustment = Vector2.One;
                    veil.Brush = tint;
                    body.Children.InsertAtTop(veil);
                    using var light = compositor.CreatePointLight();
                    light.Color = Windows.UI.Color.FromArgb(255, 175, 218, 255);
                    light.Intensity = .7f;
                    light.CoordinateSpace = root;
                    light.Targets.Add(veil);
                    host.MouseMove += (_, e) =>
                    {
                        var point = e.GetPosition(host);
                        light.Offset = new Vector3((float)point.X * x, (float)point.Y * y, 90);
                    };

                    using var opacity = compositor.CreateScalarKeyFrameAnimation();
                    opacity.Duration = TimeSpan.FromMilliseconds(180);
                    opacity.Target = "Opacity";
                    opacity.InsertExpressionKeyFrame(1, "this.FinalValue");
                    using var implicitAnimations = compositor.CreateImplicitAnimationCollection();
                    implicitAnimations["Opacity"] = opacity;
                    veil.ImplicitAnimations = implicitAnimations;
                    host.Show();
                    host.Activate();
                    File.WriteAllText(ready, FormattableString.Invariant($"{kind},{Environment.ProcessId},{hostBackdrop},{systemBackdrop}"));
                    await Task.Delay(3000);
                    for (int i = 0; i < 40; i++)
                    {
                        bool expand = i % 2 == 0;
                        using var scale = compositor.CreateSpringVector3Animation();
                        scale.DampingRatio = .77f;
                        scale.Period = TimeSpan.FromMilliseconds(430);
                        scale.FinalValue = expand ? Vector3.One : new Vector3(.29f, .18f, 1);
                        body.StartAnimation("Scale", scale);
                        using var position = compositor.CreateSpringVector3Animation();
                        position.DampingRatio = .84f;
                        position.Period = TimeSpan.FromMilliseconds(360);
                        position.FinalValue = new Vector3(60 * x, (expand ? 54 : 4) * y, 0);
                        body.StartAnimation("Offset", position);
                        veil.Opacity = expand ? .95f : .55f;
                        await Task.Delay(600);
                    }
                    File.WriteAllText(ready + ".done", kind);
                    await Task.Delay(8000);
                }
                finally { if (queue != IntPtr.Zero) Marshal.Release(queue); }
                app.Shutdown();
            }
            catch (Exception error)
            {
                Console.Error.WriteLine(error);
                app.Shutdown(1);
            }
        };
        Environment.ExitCode = app.Run();
    }

    private static DesktopWindowTarget Target(Compositor compositor, IntPtr hwnd)
    {
        var iid = new Guid("29E691FA-4567-4DCA-B319-D0F207EB6807");
        var unknown = ((IWinRTObject)compositor).NativeObject.ThisPtr;
        Marshal.ThrowExceptionForHR(Marshal.QueryInterface(unknown, ref iid, out var interop));
        try
        {
            var table = Marshal.ReadIntPtr(interop);
            var call = Marshal.GetDelegateForFunctionPointer<CreateTarget>(Marshal.ReadIntPtr(table, 3 * IntPtr.Size));
            Marshal.ThrowExceptionForHR(call(interop, hwnd, 1, out var result));
            try { return MarshalInspectable<DesktopWindowTarget>.FromAbi(result); }
            finally { Marshal.Release(result); }
        }
        finally { Marshal.Release(interop); }
    }

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int CreateTarget(IntPtr self, IntPtr window, int topmost, out IntPtr target);

    [StructLayout(LayoutKind.Sequential)]
    private readonly record struct QueueOptions(int Size, int ThreadType, int ApartmentType);

    [DllImport("CoreMessaging.dll")]
    private static extern int CreateDispatcherQueueController(QueueOptions options, out IntPtr controller);

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);
}
