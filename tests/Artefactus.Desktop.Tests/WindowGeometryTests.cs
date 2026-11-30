using Artefactus.Core;
using Avalonia;

namespace Artefactus.Desktop.Tests;

public sealed class WindowGeometryTests
{
    static readonly Size Minimum = new(760, 480);

    // A 4K screen at 175 % with the taskbar at the bottom: 3840 x 2075 physical pixels of work area.
    static readonly PixelRect Work4K = new(0, 0, 3840, 2075);

    [Fact]
    public void A_saved_size_larger_than_the_screen_comes_back_smaller_and_centred()
    {
        // What 0.1.2 saved after the window had been maximized: the size of the screen, partly off the left edge.
        var saved = new WindowPlacement(-743, 362, 2193, 1163, false);

        var fitted = WindowGeometry.Fit(saved, Work4K, 1.75, Minimum);

        var maxWidth = 3840 / 1.75 - WindowGeometry.Frame.Width;
        var maxHeight = 2075 / 1.75 - WindowGeometry.Frame.Height;
        Assert.True(fitted.Width < maxWidth, $"width {fitted.Width} should be below {maxWidth}");
        Assert.True(fitted.Height < maxHeight, $"height {fitted.Height} should be below {maxHeight}");
        var outerWidth = (fitted.Width + WindowGeometry.Frame.Width) * 1.75;
        var outerHeight = (fitted.Height + WindowGeometry.Frame.Height) * 1.75;
        Assert.InRange(fitted.Position.X, 0, 3840 - outerWidth);
        Assert.InRange(fitted.Position.Y, 0, 2075 - outerHeight);
        // Centred: the same room on the left and on the right.
        Assert.InRange(fitted.Position.X - (3840 - outerWidth - fitted.Position.X), -4, 4);
        Assert.False(fitted.Maximized);
    }

    [Fact]
    public void A_window_that_fits_keeps_its_size_and_place()
    {
        var saved = new WindowPlacement(300, 200, 1280, 820, false);

        var fitted = WindowGeometry.Fit(saved, Work4K, 1.75, Minimum);

        Assert.Equal(1280, fitted.Width);
        Assert.Equal(820, fitted.Height);
        Assert.Equal(new PixelPoint(300, 200), fitted.Position);
    }

    [Fact]
    public void A_window_sticking_out_of_the_screen_is_moved_in_without_changing_its_size()
    {
        var saved = new WindowPlacement(3000, 1800, 1280, 820, false);

        var fitted = WindowGeometry.Fit(saved, Work4K, 1.75, Minimum);

        Assert.Equal(1280, fitted.Width);
        Assert.Equal(820, fitted.Height);
        var outerWidth = (int)Math.Ceiling((1280 + WindowGeometry.Frame.Width) * 1.75);
        var outerHeight = (int)Math.Ceiling((820 + WindowGeometry.Frame.Height) * 1.75);
        Assert.Equal(new PixelPoint(3840 - outerWidth, 2075 - outerHeight), fitted.Position);
    }

    [Fact]
    public void A_window_left_of_a_second_screen_is_moved_onto_its_own_screen()
    {
        // The work area of a screen to the right of the main one.
        var right = new PixelRect(3840, 0, 1920, 1040);
        var saved = new WindowPlacement(3700, -50, 1000, 700, false);

        var fitted = WindowGeometry.Fit(saved, right, 1.0, Minimum);

        Assert.Equal(new PixelPoint(3840, 0), fitted.Position);
        Assert.Equal(1000, fitted.Width);
    }

    [Fact]
    public void A_maximized_window_keeps_the_flag_and_gets_a_normal_size_that_fits()
    {
        var saved = new WindowPlacement(-11, -11, 2194, 1186, true);

        var fitted = WindowGeometry.Fit(saved, Work4K, 1.75, Minimum);

        Assert.True(fitted.Maximized);
        Assert.True(fitted.Width + WindowGeometry.Frame.Width <= 3840 / 1.75);
        Assert.True(fitted.Height + WindowGeometry.Frame.Height <= 2075 / 1.75);
    }

    [Fact]
    public void On_a_small_screen_the_default_size_shrinks_but_not_below_the_minimum()
    {
        var small = new PixelRect(0, 0, 1366, 728);

        var fitted = WindowGeometry.Fit(new WindowPlacement(0, 0, 1280, 820, false), small, 1.0, Minimum);

        Assert.True(fitted.Height + WindowGeometry.Frame.Height <= 728);
        Assert.True(fitted.Width >= Minimum.Width);
        Assert.True(fitted.Height >= Minimum.Height);
        Assert.InRange(fitted.Position.Y, 0, 728);
    }
}
