using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media.Imaging;
using Avalonia.Threading;

namespace Artefactus.Desktop;

/// <summary>
/// Rounds the corners of the native window a control hosts. The web view is a stack of native windows (two Avalonia host
/// windows, then the browser's own) that Avalonia cannot clip, so:
/// <list type="number">
/// <item>every window of the stack gets a rounded window region, which cuts the corners with whole pixels (what the
/// application draws under the page is cut round as well, in WebArtifactViewer, so the corners show the wall);</item>
/// <item>four tiny layered windows, owned by the application window and so always just above it, lie over the corners
/// and touch only the pixels on the arc that the region leaves as page: each gets the wall blended in by how much of it
/// lies outside the true arc. Every other pixel of them is clear, so the wall itself always shows as drawn.</item>
/// </list>
/// A timer checks the regions a few times a second, because the host resizes its windows (and may reset their regions)
/// after every change of layout. ARTEFACTUS_CORNER_DEBUG=1 paints the corner windows red, to see where they lie.
/// </summary>
internal sealed class RoundedNativeCorners : IDisposable
{
    readonly Control _control;
    readonly double _radius;
    readonly DispatcherTimer _timer;
    readonly CornerMasks _masks = new();

    /// <summary>
    /// The panel whose shadow falls on the page (the header above it). The application draws that shadow under the page,
    /// where it cannot be seen; a layered window lays the same shadow over the top of the page instead.
    /// </summary>
    internal static Border? ShadowCaster { get; set; }
    bool _square;

    /// <summary>The page fills the screen: its windows are whole rectangles again and nothing is laid over its corners.</summary>
    public bool Square
    {
        get => _square;
        set
        {
            if (_square == value) return;
            _square = value;
            _maskedRect = default;
            Apply();
        }
    }

    nint _host;
    PixelRect _maskedRect;
    PixelPoint _maskedOrigin;
    double _maskedScaling;
    bool _maskQueued;
    bool _reported;

    RoundedNativeCorners(Control control, double radius)
    {
        _control = control;
        _radius = radius;
        _timer = new DispatcherTimer(TimeSpan.FromMilliseconds(200), DispatcherPriority.Background, (_, _) => Apply());
        _timer.Start();
        control.LayoutUpdated += (_, _) => Dispatcher.UIThread.Post(Apply, DispatcherPriority.Background);
        control.AttachedToVisualTree += (_, _) =>
        {
            if (TopLevel.GetTopLevel(control) is Window window) window.PositionChanged += (_, _) => Apply();
        };
        control.DetachedFromVisualTree += (_, _) => _masks.Hide();
    }

    /// <summary>Keeps the native window under <paramref name="control"/> rounded by <paramref name="radius"/> (in points).</summary>
    public static RoundedNativeCorners? Attach(Control control, double radius) =>
        OperatingSystem.IsWindows() ? new RoundedNativeCorners(control, radius) : null;

    void Apply()
    {
        if (!_control.IsEffectivelyVisible || TopLevel.GetTopLevel(_control) is not { } top ||
            top is Window { IsVisible: false } or Window { WindowState: WindowState.Minimized } ||
            top.TryGetPlatformHandle()?.Handle is not { } window || window == 0 ||
            _control.TranslatePoint(default, top) is not { } origin)
        {
            _masks.Hide();
            return;
        }

        var scaling = top.RenderScaling;
        var target = new PixelRect(
            (int)Math.Round(origin.X * scaling), (int)Math.Round(origin.Y * scaling),
            (int)Math.Round(_control.Bounds.Width * scaling), (int)Math.Round(_control.Bounds.Height * scaling));
        if (target.Width < 8 || target.Height < 8)
        {
            _masks.Hide();
            return;
        }

        if (_host == 0 || !IsWindow(_host) || GetParent(_host) != window || !Matches(window, _host, target))
            _host = FindChild(window, target);
        if (_host == 0)
        {
            if (!_reported) AppLog.Info("The native window of the page was not found; its corners stay square.");
            _reported = true;
            _masks.Hide();
            return;
        }

        if (_square)
        {
            var squared = SquareWindow(_host);
            foreach (var child in Descendants(_host)) squared |= SquareWindow(child);
            if (squared) AppLog.Debug("Page regions removed: the page fills the screen.");
            _masks.Hide();
            return;
        }

        var radius = Math.Max(2, (int)Math.Round(_radius * scaling));
        var regionRadius = RegionRadius(radius);
        var changed = RoundWindow(_host, regionRadius);
        foreach (var child in Descendants(_host)) changed |= RoundWindow(child, regionRadius);
        if (!_reported)
        {
            AppLog.Info("The corners of the page are rounded.");
            _reported = true;
        }

        if (changed) AppLog.Debug("Page regions set: " + target + ", radius " + radius + " (region " + regionRadius + ")");

        var client = new NativePoint();
        ClientToScreen(window, ref client);
        var screenOrigin = new PixelPoint(client.X, client.Y);
        if (changed || target != _maskedRect || Math.Abs(scaling - _maskedScaling) > 0.001 || !_masks.Shown) QueueMasks();
        else if (screenOrigin != _maskedOrigin)
        {
            _masks.Move(screenOrigin, target, radius);
            _maskedOrigin = screenOrigin;
        }
    }

    /// <summary>The shadow of <see cref="ShadowCaster"/> in device pixels of the window, if it casts one.</summary>
    static CastShadow? ShadowOf(TopLevel top, double scaling)
    {
        if (ShadowCaster is not { IsEffectivelyVisible: true } caster || caster.BoxShadow.Count == 0 ||
            caster.TranslatePoint(default, top) is not { } origin) return null;
        var shadow = caster.BoxShadow[0];
        if (shadow.IsInset || shadow.Color.A == 0) return null;
        var bounds = new Rect(origin, caster.Bounds.Size);
        var rect = new Rect(
            (bounds.X + shadow.OffsetX - shadow.Spread) * scaling, (bounds.Y + shadow.OffsetY - shadow.Spread) * scaling,
            (bounds.Width + 2 * shadow.Spread) * scaling, (bounds.Height + 2 * shadow.Spread) * scaling);
        // Skia turns a blur radius b into a normal curve of deviation 0.57735 b + 0.5 (SkBlurMask::ConvertRadiusToSigma).
        return new CastShadow(rect, Math.Max(0.5, 0.57735 * shadow.Blur * scaling + 0.5), shadow.Color);
    }

    /// <summary>The corner windows copy what the window draws around the page: they are painted after that is drawn.</summary>
    void QueueMasks()
    {
        if (_maskQueued) return;
        _maskQueued = true;
        DispatcherTimer.RunOnce(() =>
        {
            _maskQueued = false;
            MakeMasks();
        }, TimeSpan.FromMilliseconds(60), DispatcherPriority.Background);
    }

    void MakeMasks()
    {
        if (!_control.IsEffectivelyVisible || TopLevel.GetTopLevel(_control) is not { } top ||
            top.TryGetPlatformHandle()?.Handle is not { } window || window == 0 ||
            _control.TranslatePoint(default, top) is not { } origin) return;
        var scaling = top.RenderScaling;
        var target = new PixelRect(
            (int)Math.Round(origin.X * scaling), (int)Math.Round(origin.Y * scaling),
            (int)Math.Round(_control.Bounds.Width * scaling), (int)Math.Round(_control.Bounds.Height * scaling));
        var radius = Math.Max(2, (int)Math.Round(_radius * scaling));
        try
        {
            // What the application draws, at its own size in points: the wall and the shadows around the corners.
            var size = new PixelSize(Math.Max(1, (int)Math.Ceiling(top.Bounds.Width)), Math.Max(1, (int)Math.Ceiling(top.Bounds.Height)));
            using var backdrop = new RenderTargetBitmap(size, new Vector(96, 96));
            backdrop.Render(top);
            var client = new NativePoint();
            ClientToScreen(window, ref client);
            var screenOrigin = new PixelPoint(client.X, client.Y);
            var shadow = ShadowOf(top, scaling);
            _masks.Show(window, screenOrigin, target, radius, RegionRadius(radius), new Backdrop(backdrop, scaling), shadow);
            AppLog.Debug("Corner windows painted at " + screenOrigin + " for " + target + (shadow is { } s ? ", header shadow " + s : ""));
            _maskedRect = target;
            _maskedOrigin = screenOrigin;
            _maskedScaling = scaling;
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            AppLog.Warn("The smooth corners of the page could not be drawn: " + e.Message);
        }
    }

    /// <summary>
    /// The region is cut a little outside the true arc (GDI rounds its corners unevenly, by up to a pixel on the left and
    /// top), so every pixel the arc touches is page in all four corners; the corner windows paint the wall over the thin
    /// band between the region and the arc, blending it in along the arc.
    /// </summary>
    internal static int RegionRadius(int radius) => Math.Max(1, radius - 3);

    /// <summary>Gives <paramref name="window"/> a rounded region of its own size, unless it already has that region.</summary>
    /// <summary>Takes the region off a window, so it is a whole rectangle again; true when it had one.</summary>
    static bool SquareWindow(nint window)
    {
        var current = CreateRectRgn(0, 0, 0, 0);
        var had = GetWindowRgn(window, current) != 0;
        DeleteObject(current);
        if (had) SetWindowRgn(window, 0, true);
        return had;
    }

    static bool RoundWindow(nint window, int radius)
    {
        if (!GetWindowRect(window, out var bounds)) return false;
        int width = bounds.Right - bounds.Left, height = bounds.Bottom - bounds.Top;
        if (width < 4 || height < 4) return false;
        var wanted = CreateRoundRectRgn(0, 0, width + 1, height + 1, radius * 2, radius * 2);
        if (wanted == 0) return false;
        var current = CreateRectRgn(0, 0, 0, 0);
        var same = GetWindowRgn(window, current) != 0 && EqualRgn(current, wanted);
        DeleteObject(current);
        if (same)
        {
            DeleteObject(wanted);
            return false;
        }

        // On success the system owns the region; on failure it is ours to free.
        if (SetWindowRgn(window, wanted, true) == 0)
        {
            DeleteObject(wanted);
            return false;
        }

        return true;
    }

    static bool Matches(nint window, nint child, PixelRect target)
    {
        if (!IsWindowVisible(child) || !GetWindowRect(child, out var bounds)) return false;
        var topLeft = new NativePoint { X = bounds.Left, Y = bounds.Top };
        if (!ScreenToClient(window, ref topLeft)) return false;
        return Math.Abs(topLeft.X - target.X) <= 2 && Math.Abs(topLeft.Y - target.Y) <= 2 &&
               Math.Abs(bounds.Right - bounds.Left - target.Width) <= 2 && Math.Abs(bounds.Bottom - bounds.Top - target.Height) <= 2;
    }

    /// <summary>The direct child window of <paramref name="window"/> whose place in its client area matches the target.</summary>
    static nint FindChild(nint window, PixelRect target)
    {
        for (var child = GetWindow(window, GwChild); child != 0; child = GetWindow(child, GwHwndNext))
            if (Matches(window, child, target)) return child;
        return 0;
    }

    static List<nint> Descendants(nint window)
    {
        var found = new List<nint>();
        EnumChildWindows(window, (child, _) =>
        {
            found.Add(child);
            return true;
        }, 0);
        return found;
    }

    public void Dispose()
    {
        _timer.Stop();
        _masks.Dispose();
    }

    /// <summary>A rendering of the application window, read at device pixels of the window.</summary>
    internal sealed class Backdrop
    {
        readonly byte[] _pixels;
        readonly int _width;
        readonly int _height;
        readonly double _scaling;

        public unsafe Backdrop(Bitmap bitmap, double scaling)
        {
            _width = bitmap.PixelSize.Width;
            _height = bitmap.PixelSize.Height;
            _scaling = scaling;
            _pixels = new byte[_width * _height * 4];
            fixed (byte* buffer = _pixels)
                bitmap.CopyPixels(new PixelRect(0, 0, _width, _height), (nint)buffer, _pixels.Length, _width * 4);
        }

        /// <summary>The BGR colour at device pixel x, y of the window's client area (bilinear between points).</summary>
        public (double B, double G, double R) At(double x, double y)
        {
            var px = Math.Clamp((x + 0.5) / _scaling - 0.5, 0, _width - 1);
            var py = Math.Clamp((y + 0.5) / _scaling - 0.5, 0, _height - 1);
            int x0 = (int)px, y0 = (int)py, x1 = Math.Min(x0 + 1, _width - 1), y1 = Math.Min(y0 + 1, _height - 1);
            double fx = px - x0, fy = py - y0;
            (double, double, double) Read(int cx, int cy)
            {
                var i = (cy * _width + cx) * 4;
                return (_pixels[i], _pixels[i + 1], _pixels[i + 2]);
            }

            var a = Read(x0, y0);
            var b = Read(x1, y0);
            var c = Read(x0, y1);
            var d = Read(x1, y1);
            double Mix(double p, double q, double r, double s) => (p * (1 - fx) + q * fx) * (1 - fy) + (r * (1 - fx) + s * fx) * fy;
            return (Mix(a.Item1, b.Item1, c.Item1, d.Item1), Mix(a.Item2, b.Item2, c.Item2, d.Item2), Mix(a.Item3, b.Item3, c.Item3, d.Item3));
        }
    }

    /// <summary>
    /// The share of pixel x, y covered by the rounded shape in a corner box of <paramref name="radius"/> pixels whose rounded
    /// corner is at the top left: 1 inside the arc, 0 outside, a share on the edge (sampled 4 by 4 within the pixel).
    /// </summary>
    internal static double Coverage(int x, int y, int radius)
    {
        var inside = 0;
        for (var sy = 0; sy < 4; sy++)
            for (var sx = 0; sx < 4; sx++)
            {
                var dx = radius - (x + (sx + 0.5) / 4);
                var dy = radius - (y + (sy + 0.5) / 4);
                if (dx <= 0 || dy <= 0 || dx * dx + dy * dy <= (double)radius * radius) inside++;
            }

        return inside / 16.0;
    }

    /// <summary>
    /// The point 2.5 pixels outside the arc in the direction of pixel x, y of a corner box whose rounded corner is at the top
    /// left (the pixel itself when it is not in the rounded part).
    /// </summary>
    internal static (double X, double Y) OutsideArc(int x, int y, int radius)
    {
        double dx = x + 0.5 - radius, dy = y + 0.5 - radius;
        if (dx >= 0 || dy >= 0) return (x, y);
        var length = Math.Sqrt(dx * dx + dy * dy);
        if (length < 0.001) return (x, y);
        var reach = radius + 2.5;
        return (radius + dx / length * reach - 0.5, radius + dy / length * reach - 0.5);
    }

    /// <summary>The share of a normal curve below <paramref name="z"/>.</summary>
    internal static double Phi(double z) => 0.5 * Erfc(-z / Math.Sqrt(2));

    static double Erfc(double x)
    {
        // Numerical Recipes erfc, accurate to about 1e-7.
        var z = Math.Abs(x);
        var t = 1 / (1 + 0.5 * z);
        var r = t * Math.Exp(-z * z - 1.26551223 + t * (1.00002368 + t * (0.37409196 + t * (0.09678418 + t * (-0.18628806 +
            t * (0.27886807 + t * (-1.13520398 + t * (1.48851587 + t * (-0.82215223 + t * 0.17087277)))))))));
        return x >= 0 ? r : 2 - r;
    }

    /// <summary>A shadow in device pixels of the window: the rectangle it is cast as, its spread and its colour.</summary>
    internal readonly record struct CastShadow(Rect Rect, double Sigma, Avalonia.Media.Color Color);

    /// <summary>The four tiny layered windows over the corners of the page, owned by the application window.</summary>
    sealed class CornerMasks : IDisposable
    {
        const string ClassName = "ArtefactusCornerMask";
        static readonly bool Debug = Environment.GetEnvironmentVariable("ARTEFACTUS_CORNER_DEBUG") == "1";
        static readonly WndProc Procedure = DefWindowProc;
        static ushort _class;
        readonly nint[] _windows = new nint[5];
        PixelRect _band;
        nint _owner;

        public bool Shown { get; private set; }

        static PixelPoint Place(int corner, PixelPoint origin, PixelRect page, int radius) => new(
            origin.X + (corner is 1 or 3 ? page.Right - radius : page.X),
            origin.Y + (corner is 2 or 3 ? page.Bottom - radius : page.Y));

        public void Show(nint owner, PixelPoint origin, PixelRect page, int radius, int regionRadius, Backdrop backdrop,
            CastShadow? shadow)
        {
            if (!EnsureClass()) return;
            if (owner != _owner) Dispose();
            _owner = owner;
            ShowBand(owner, origin, page, radius, shadow);
            // The same region the page windows have, to know which pixels of a corner the page covers.
            var region = CreateRoundRectRgn(0, 0, page.Width + 1, page.Height + 1, regionRadius * 2, regionRadius * 2);
            try
            {
                ShowIn(owner, origin, page, radius, region, backdrop);
            }
            finally
            {
                if (region != 0) DeleteObject(region);
            }
        }

        void ShowIn(nint owner, PixelPoint origin, PixelRect page, int radius, nint region, Backdrop backdrop)
        {
            _owner = owner;
            for (var corner = 0; corner < 4; corner++)
            {
                var place = Place(corner, origin, page, radius);
                if (_windows[corner] == 0 || !IsWindow(_windows[corner]))
                {
                    // An owned pop-up: always just above its owner, hidden with it, never active, clicks fall through.
                    _windows[corner] = CreateWindowEx(WsExLayered | WsExTransparent | WsExNoActivate | WsExToolWindow, ClassName, null,
                        WsPopup, place.X, place.Y, radius, radius, owner, 0, GetModuleHandle(null), 0);
                    if (_windows[corner] == 0) return;
                }

                var right = corner is 1 or 3;
                var bottom = corner is 2 or 3;
                var left = place.X - origin.X;
                var top = place.Y - origin.Y;
                Paint(_windows[corner], place, left, top, radius, right, bottom, region, left - page.X, top - page.Y, backdrop);
                ShowWindow(_windows[corner], SwShowNoActivate);
            }

            Shown = true;
        }

        public void Move(PixelPoint origin, PixelRect page, int radius)
        {
            if (!Shown) return;
            if (_windows[4] != 0 && IsWindow(_windows[4]))
                SetWindowPos(_windows[4], 0, origin.X + _band.X, origin.Y + _band.Y, 0, 0, SwpNoSize | SwpNoZOrder | SwpNoActivate);
            for (var corner = 0; corner < 4; corner++)
            {
                if (_windows[corner] == 0 || !IsWindow(_windows[corner])) continue;
                var place = Place(corner, origin, page, radius);
                SetWindowPos(_windows[corner], 0, place.X, place.Y, 0, 0, SwpNoSize | SwpNoZOrder | SwpNoActivate);
            }
        }

        static unsafe void Paint(nint window, PixelPoint place, int left, int top, int radius, bool right, bool bottom, nint region,
            int pageX, int pageY, Backdrop backdrop)
        {
            var info = new BitmapInfo { Size = Marshal.SizeOf<BitmapInfo>(), Width = radius, Height = -radius, Planes = 1, BitCount = 32 };
            var screen = GetDC(0);
            var memory = CreateCompatibleDC(screen);
            var dib = CreateDIBSection(screen, ref info, 0, out var bits, 0, 0);
            try
            {
                if (dib == 0 || bits == 0) return;
                var old = SelectObject(memory, dib);
                var pixels = (byte*)bits;
                for (var y = 0; y < radius; y++)
                    for (var x = 0; x < radius; x++)
                    {
                        // Drawn as if the rounded corner were at the top left, then mirrored into place.
                        var cx = right ? radius - 1 - x : x;
                        var cy = bottom ? radius - 1 - y : y;
                        // Only a pixel the page covers (inside the region) and the true arc does not fully cover gets the
                        // wall blended in; every other pixel stays clear and shows what is really there.
                        var page = region == 0 || PtInRegion(region, pageX + x, pageY + y);
                        var alpha = page ? 1 - Coverage(cx, cy, radius) : 0;
                        // The wall is read just outside the arc: on the arc itself the window draws under the page.
                        var (wx, wy) = OutsideArc(cx, cy, radius);
                        if (right) wx = radius - 1 - wx;
                        if (bottom) wy = radius - 1 - wy;
                        var (b, g, r) = Debug ? (0.0, 0.0, 255.0) : backdrop.At(left + wx, top + wy);
                        if (Debug && alpha > 0) alpha = 1;
                        var i = (y * radius + x) * 4;
                        pixels[i] = (byte)Math.Round(b * alpha);
                        pixels[i + 1] = (byte)Math.Round(g * alpha);
                        pixels[i + 2] = (byte)Math.Round(r * alpha);
                        pixels[i + 3] = (byte)Math.Round(255 * alpha);
                    }

                var size = new NativeSize { Cx = radius, Cy = radius };
                var source = new NativePoint();
                var destination = new NativePoint { X = place.X, Y = place.Y };
                var blend = new BlendFunction { SourceConstantAlpha = 255, AlphaFormat = AcSrcAlpha };
                UpdateLayeredWindow(window, screen, ref destination, ref size, memory, ref source, 0, ref blend, UlwAlpha);
                SelectObject(memory, old);
            }
            finally
            {
                if (dib != 0) DeleteObject(dib);
                DeleteDC(memory);
                ReleaseDC(0, screen);
            }
        }

        /// <summary>
        /// The shadow of the header over the top of the page: the band of the page the shadow reaches, painted with the
        /// shadow as the application draws it (a blurred rectangle), clear outside the rounded top corners of the page.
        /// </summary>
        unsafe void ShowBand(nint owner, PixelPoint origin, PixelRect page, int radius, CastShadow? shadow)
        {
            var reach = shadow is { } s ? (int)Math.Ceiling(s.Rect.Bottom + 3 * s.Sigma) - page.Y : 0;
            var height = Math.Min(page.Height, reach);
            if (shadow is not { } cast || height < 1 || page.Width < 1)
            {
                if (_windows[4] != 0 && IsWindow(_windows[4])) ShowWindow(_windows[4], 0);
                return;
            }

            _band = new PixelRect(page.X, page.Y, page.Width, height);
            var place = new PixelPoint(origin.X + page.X, origin.Y + page.Y);
            if (_windows[4] == 0 || !IsWindow(_windows[4]))
            {
                _windows[4] = CreateWindowEx(WsExLayered | WsExTransparent | WsExNoActivate | WsExToolWindow, ClassName, null,
                    WsPopup, place.X, place.Y, page.Width, height, owner, 0, GetModuleHandle(null), 0);
                if (_windows[4] == 0) return;
            }

            var info = new BitmapInfo { Size = Marshal.SizeOf<BitmapInfo>(), Width = page.Width, Height = -height, Planes = 1, BitCount = 32 };
            var screen = GetDC(0);
            var memory = CreateCompatibleDC(screen);
            var dib = CreateDIBSection(screen, ref info, 0, out var bits, 0, 0);
            try
            {
                if (dib == 0 || bits == 0) return;
                var old = SelectObject(memory, dib);
                var pixels = (byte*)bits;
                var strength = cast.Color.A / 255.0;
                var across = new double[page.Width];
                for (var x = 0; x < page.Width; x++)
                {
                    var px = page.X + x + 0.5;
                    across[x] = Phi((cast.Rect.Right - px) / cast.Sigma) - Phi((cast.Rect.Left - px) / cast.Sigma);
                }

                for (var y = 0; y < height; y++)
                {
                    var py = page.Y + y + 0.5;
                    var down = Phi((cast.Rect.Bottom - py) / cast.Sigma) - Phi((cast.Rect.Top - py) / cast.Sigma);
                    for (var x = 0; x < page.Width; x++)
                    {
                        var alpha = strength * down * across[x];
                        // Only on the page: nothing outside its rounded top corners.
                        if (y < radius)
                        {
                            if (x < radius) alpha *= Coverage(x, y, radius);
                            else if (x >= page.Width - radius) alpha *= Coverage(page.Width - 1 - x, y, radius);
                        }

                        var i = (y * page.Width + x) * 4;
                        pixels[i] = (byte)Math.Round(cast.Color.B * alpha);
                        pixels[i + 1] = (byte)Math.Round(cast.Color.G * alpha);
                        pixels[i + 2] = (byte)Math.Round(cast.Color.R * alpha);
                        pixels[i + 3] = (byte)Math.Round(255 * alpha);
                    }
                }

                var size = new NativeSize { Cx = page.Width, Cy = height };
                var source = new NativePoint();
                var destination = new NativePoint { X = place.X, Y = place.Y };
                var blend = new BlendFunction { SourceConstantAlpha = 255, AlphaFormat = AcSrcAlpha };
                UpdateLayeredWindow(_windows[4], screen, ref destination, ref size, memory, ref source, 0, ref blend, UlwAlpha);
                SelectObject(memory, old);
                ShowWindow(_windows[4], SwShowNoActivate);
            }
            finally
            {
                if (dib != 0) DeleteObject(dib);
                DeleteDC(memory);
                ReleaseDC(0, screen);
            }
        }

        public void Hide()
        {
            if (!Shown) return;
            foreach (var window in _windows)
                if (window != 0 && IsWindow(window)) ShowWindow(window, 0);
            Shown = false;
        }

        static bool EnsureClass()
        {
            if (_class != 0) return true;
            var description = new WndClassEx
            {
                Size = (uint)Marshal.SizeOf<WndClassEx>(),
                WndProc = Marshal.GetFunctionPointerForDelegate(Procedure),
                Instance = GetModuleHandle(null),
                ClassName = ClassName,
            };
            _class = RegisterClassEx(ref description);
            return _class != 0;
        }

        public void Dispose()
        {
            for (var i = 0; i < _windows.Length; i++)
            {
                if (_windows[i] != 0 && IsWindow(_windows[i])) DestroyWindow(_windows[i]);
                _windows[i] = 0;
            }

            Shown = false;
        }
    }

    const uint GwHwndNext = 2;
    const uint GwChild = 5;
    const uint WsPopup = 0x80000000;
    const uint WsExLayered = 0x00080000;
    const uint WsExTransparent = 0x00000020;
    const uint WsExNoActivate = 0x08000000;
    const uint WsExToolWindow = 0x00000080;
    const int SwShowNoActivate = 4;
    const uint SwpNoSize = 0x0001;
    const uint SwpNoZOrder = 0x0004;
    const uint SwpNoActivate = 0x0010;
    const uint UlwAlpha = 0x02;
    const byte AcSrcAlpha = 0x01;

    delegate nint WndProc(nint window, uint message, nint wParam, nint lParam);

    delegate bool EnumProc(nint window, nint parameter);

    [StructLayout(LayoutKind.Sequential)]
    struct NativeRect
    {
        public int Left, Top, Right, Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct NativePoint
    {
        public int X, Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct NativeSize
    {
        public int Cx, Cy;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct BlendFunction
    {
        public byte BlendOp, BlendFlags, SourceConstantAlpha, AlphaFormat;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct BitmapInfo
    {
        public int Size, Width, Height;
        public short Planes, BitCount;
        public int Compression, SizeImage, XPelsPerMeter, YPelsPerMeter, ClrUsed, ClrImportant;
        public int Colors;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct WndClassEx
    {
        public uint Size, Style;
        public nint WndProc;
        public int ClsExtra, WndExtra;
        public nint Instance, Icon, Cursor, Background;
        public string? MenuName;
        public string ClassName;
        public nint IconSmall;
    }

    [DllImport("user32.dll")]
    static extern nint GetWindow(nint window, uint command);

    [DllImport("user32.dll")]
    static extern nint GetParent(nint window);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    static extern bool IsWindow(nint window);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    static extern bool IsWindowVisible(nint window);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    static extern bool EnumChildWindows(nint window, EnumProc callback, nint parameter);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    static extern bool GetWindowRect(nint window, out NativeRect rect);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    static extern bool ScreenToClient(nint window, ref NativePoint point);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    static extern bool ClientToScreen(nint window, ref NativePoint point);

    [DllImport("user32.dll")]
    static extern int SetWindowRgn(nint window, nint region, [MarshalAs(UnmanagedType.Bool)] bool redraw);

    [DllImport("user32.dll")]
    static extern int GetWindowRgn(nint window, nint region);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern ushort RegisterClassEx(ref WndClassEx description);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern nint CreateWindowEx(uint exStyle, string className, string? title, uint style, int x, int y, int width,
        int height, nint parent, nint menu, nint instance, nint parameter);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    static extern bool DestroyWindow(nint window);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    static extern bool ShowWindow(nint window, int command);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    static extern bool SetWindowPos(nint window, nint after, int x, int y, int width, int height, uint flags);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern nint DefWindowProc(nint window, uint message, nint wParam, nint lParam);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    static extern bool UpdateLayeredWindow(nint window, nint screenDc, ref NativePoint position, ref NativeSize size, nint sourceDc,
        ref NativePoint sourcePoint, uint key, ref BlendFunction blend, uint flags);

    [DllImport("user32.dll")]
    static extern nint GetDC(nint window);

    [DllImport("user32.dll")]
    static extern int ReleaseDC(nint window, nint dc);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    static extern nint GetModuleHandle(string? name);

    [DllImport("gdi32.dll")]
    static extern nint CreateRoundRectRgn(int left, int top, int right, int bottom, int width, int height);

    [DllImport("gdi32.dll")]
    static extern nint CreateRectRgn(int left, int top, int right, int bottom);

    [DllImport("gdi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    static extern bool PtInRegion(nint region, int x, int y);

    [DllImport("gdi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    static extern bool EqualRgn(nint first, nint second);

    [DllImport("gdi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    static extern bool DeleteObject(nint handle);

    [DllImport("gdi32.dll")]
    static extern nint CreateCompatibleDC(nint dc);

    [DllImport("gdi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    static extern bool DeleteDC(nint dc);

    [DllImport("gdi32.dll")]
    static extern nint SelectObject(nint dc, nint item);

    [DllImport("gdi32.dll")]
    static extern nint CreateDIBSection(nint dc, ref BitmapInfo info, uint usage, out nint bits, nint section, uint offset);
}
