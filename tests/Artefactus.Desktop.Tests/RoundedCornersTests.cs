namespace Artefactus.Desktop.Tests;

public class RoundedCornersTests
{
    [Fact]
    public void The_arc_is_smooth_and_the_wall_is_read_outside_it()
    {
        const int radius = 28;
        // Outside the arc nothing is covered, inside everything, and along it a pixel is only partly covered.
        Assert.Equal(0, RoundedNativeCorners.Coverage(0, 0, radius));
        Assert.Equal(1, RoundedNativeCorners.Coverage(radius - 1, radius - 1, radius));
        Assert.Contains(Enumerable.Range(0, radius * radius).Select(i => RoundedNativeCorners.Coverage(i % radius, i / radius, radius)),
            c => c is > 0 and < 1);
        // The region is cut outside the arc, and the wall colour is read beyond the arc, never on it.
        Assert.True(RoundedNativeCorners.RegionRadius(radius) < radius);
        for (var i = 0; i < radius; i++)
        {
            var (x, y) = RoundedNativeCorners.OutsideArc(i, i, radius);
            var distance = Math.Sqrt(Math.Pow(x + 0.5 - radius, 2) + Math.Pow(y + 0.5 - radius, 2));
            if (i + 0.5 < radius) Assert.True(distance > radius + 2, $"pixel {i}: {distance}");
        }
    }
}
