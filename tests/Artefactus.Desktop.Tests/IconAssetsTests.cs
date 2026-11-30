using Avalonia.Headless.XUnit;

namespace Artefactus.Desktop.Tests;

public sealed class IconAssetsTests
{
    [Theory]
    [InlineData(1.0, 16)]
    [InlineData(1.25, 20)]
    [InlineData(1.5, 24)]
    [InlineData(1.75, 28)]
    [InlineData(2.0, 32)]
    [InlineData(2.25, 40)]
    [InlineData(2.5, 40)]
    [InlineData(3.0, 48)]
    [InlineData(4.0, 64)]
    [InlineData(5.0, 64)]
    public void The_tray_picture_has_the_size_of_sixteen_points_at_the_display_scale(double scaling, int expected) =>
        Assert.Equal(expected, IconAssets.TraySize(scaling));

    [Theory]
    [InlineData(null)]
    [InlineData(0.0)]
    [InlineData(-1.0)]
    [InlineData(double.NaN)]
    public void An_unknown_scale_gets_the_fallback_size(double? scaling) =>
        Assert.Equal(IconAssets.FallbackTraySize, IconAssets.TraySize(scaling));

    [AvaloniaFact]
    public void Every_tray_size_has_its_picture_and_the_badge_keeps_the_size()
    {
        foreach (var size in IconAssets.TraySizes)
        {
            using var plain = IconAssets.LoadTray(size);
            Assert.Equal(size, plain.PixelSize.Width);
            Assert.Equal(size, plain.PixelSize.Height);
            using var badge = IconAssets.WithUnreadBadge(plain);
            Assert.Equal(plain.PixelSize, badge.PixelSize);
        }
    }
}
