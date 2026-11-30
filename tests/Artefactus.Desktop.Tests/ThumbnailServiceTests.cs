using Artefactus.Core;
using Artefactus.Desktop.Tests.Fakes;
using Avalonia;
using Avalonia.Headless.XUnit;
using Avalonia.Media.Imaging;

namespace Artefactus.Desktop.Tests;

public sealed class ThumbnailServiceTests
{
    static readonly byte[] Drawn = [1, 2, 3];
    static readonly byte[] Blank = [0, 0, 0];

    [Fact]
    public async Task Thumbnails_are_made_one_at_a_time_and_new_versions_go_first()
    {
        using var folder = new TempFolder();
        var paths = new ArtefactusPaths(folder.Path);
        var capturer = new FakeCapturer((_, _) => Drawn) { Delay = TimeSpan.FromMilliseconds(30) };
        await using var service = new ThumbnailService(paths, capturer, new FakeImaging(), () => 41001);
        var done = new List<ThumbnailResult>();
        service.Completed += (_, r) =>
        {
            lock (done) done.Add(r);
        };

        service.Request(SampleData.Id(1), 1, "index.html", urgent: false);
        service.Request(SampleData.Id(2), 1, "index.html", urgent: false);
        service.Request(SampleData.Id(3), 1, "index.html", urgent: false);
        service.Request(SampleData.Id(4), 2, "page.html", urgent: true);
        service.Request(SampleData.Id(2), 1, "index.html", urgent: false);
        await service.WhenIdleAsync(TimeSpan.FromSeconds(10));

        Assert.Equal(1, capturer.MaxConcurrent);
        Assert.Equal(4, capturer.Calls.Count);
        // The first request may already be under way; the urgent one comes no later than right after it.
        Assert.Contains(capturer.Calls.Take(2), c => c.Url == new Uri(ContentUrls.For(SampleData.Id(4), 2, "page.html", 41001)));
        Assert.Equal(new Uri(ContentUrls.For(SampleData.Id(3), 1, "index.html", 41001)), capturer.Calls[^1].Url);
        Assert.All(done, r => Assert.True(File.Exists(r.Path)));
        Assert.Equal(paths.Thumbnail(SampleData.Id(4), 2), done.Single(r => r.Id == SampleData.Id(4)).Path);
        Assert.Equal(paths.Thumbnail(SampleData.Id(1), 1), service.Existing(SampleData.Id(1), 1));
        Assert.Empty(Directory.GetFiles(Path.Combine(paths.Thumbs, ".work")));
    }

    [Fact]
    public async Task A_blank_page_is_retried_with_a_bigger_budget_and_then_given_up()
    {
        using var folder = new TempFolder();
        var paths = new ArtefactusPaths(folder.Path);
        var capturer = new FakeCapturer((url, budget) => url.Host.Contains("0002", StringComparison.Ordinal) && budget > 5000 ? Drawn : Blank);
        await using var service = new ThumbnailService(paths, capturer, new FakeImaging(), () => 39301);
        var done = new List<ThumbnailResult>();
        service.Completed += (_, r) =>
        {
            lock (done) done.Add(r);
        };

        service.Request(SampleData.Id(1), 1, "index.html", false);
        service.Request(SampleData.Id(2), 1, "index.html", false);
        await service.WhenIdleAsync(TimeSpan.FromSeconds(10));

        Assert.Equal([ThumbnailService.FirstBudgetMs, ThumbnailService.RetryBudgetMs, ThumbnailService.FirstBudgetMs, ThumbnailService.RetryBudgetMs],
            capturer.Calls.Select(c => c.Budget));
        Assert.Null(done.Single(r => r.Id == SampleData.Id(1)).Path);
        Assert.NotNull(done.Single(r => r.Id == SampleData.Id(2)).Path);

        // A failure is remembered for this session: no second Edge run for the same version.
        service.Request(SampleData.Id(1), 1, "index.html", false);
        await service.WhenIdleAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(4, capturer.Calls.Count);
    }

    [Fact]
    public async Task Without_edge_cards_keep_their_placeholder_and_existing_files_are_reused()
    {
        using var folder = new TempFolder();
        var paths = new ArtefactusPaths(folder.Path);
        Directory.CreateDirectory(paths.Thumbs);
        File.WriteAllBytes(paths.Thumbnail(SampleData.Id(5), 1), Drawn);
        var capturer = new FakeCapturer((_, _) => Drawn) { IsAvailable = false };
        await using var service = new ThumbnailService(paths, capturer, new FakeImaging(), () => 39301);
        var done = new List<ThumbnailResult>();
        service.Completed += (_, r) =>
        {
            lock (done) done.Add(r);
        };

        service.Request(SampleData.Id(5), 1, "index.html", false);
        service.Request(SampleData.Id(6), 1, "index.html", false);
        service.Request(SampleData.Id(7), 0, "index.html", false);
        await service.WhenIdleAsync(TimeSpan.FromSeconds(5));

        Assert.Empty(capturer.Calls);
        Assert.Equal(paths.Thumbnail(SampleData.Id(5), 1), done.Single(r => r.Id == SampleData.Id(5)).Path);
        Assert.Null(done.Single(r => r.Id == SampleData.Id(6)).Path);
        Assert.DoesNotContain(done, r => r.Id == SampleData.Id(7));
    }

    [Fact]
    public async Task Thumbnails_taken_in_an_older_look_are_taken_again_over_the_old_files()
    {
        using var folder = new TempFolder();
        var paths = new ArtefactusPaths(folder.Path);
        Directory.CreateDirectory(paths.Thumbs);
        var old = paths.Thumbnail(SampleData.Id(5), 1);
        File.WriteAllBytes(old, Drawn);
        File.SetLastWriteTimeUtc(old, DateTime.UtcNow.AddDays(-1));

        // The first start of the new look: the old file is not offered and is taken again, in place.
        var capturer = new FakeCapturer((_, _) => Drawn);
        await using (var service = new ThumbnailService(paths, capturer, new FakeImaging(), () => 39301))
        {
            Assert.Null(service.Existing(SampleData.Id(5), 1));
            service.Request(SampleData.Id(5), 1, "index.html", false);
            await service.WhenIdleAsync(TimeSpan.FromSeconds(5));
            Assert.Single(capturer.Calls);
            Assert.True(File.GetLastWriteTimeUtc(old) > DateTime.UtcNow.AddMinutes(-1));
            Assert.Equal(old, service.Existing(SampleData.Id(5), 1));
        }

        // The next start keeps it: the look began before it was taken.
        var again = new FakeCapturer((_, _) => Drawn);
        await using var next = new ThumbnailService(paths, again, new FakeImaging(), () => 39301);
        Assert.Equal(old, next.Existing(SampleData.Id(5), 1));
        Assert.StartsWith(ThumbnailService.Look + " ", File.ReadAllText(Path.Combine(paths.Thumbs, "look.txt")));
    }

    [Fact]
    public void Edge_runs_headless_muted_with_its_own_profile_and_a_time_budget()
    {
        var capturer = new EdgeThumbnailCapturer(@"X:\edge\msedge.exe", @"X:\data\edge-profile");
        var args = capturer.Arguments(new Uri("http://01jdaaaaaaaaaaaaaaaaaa0001-v2.localhost:39301/index.html"), @"X:\shot.png", 4000);

        Assert.Contains("--headless=new", args);
        Assert.Contains("--mute-audio", args);
        Assert.Contains("--disable-gpu", args);
        Assert.Contains("--hide-scrollbars", args);
        Assert.Contains("--no-first-run", args);
        Assert.Contains("--disable-extensions", args);
        Assert.Contains(@"--user-data-dir=X:\data\edge-profile", args);
        Assert.Contains("--window-size=1280,800", args);
        Assert.Contains("--virtual-time-budget=4000", args);
        Assert.Contains(@"--screenshot=X:\shot.png", args);
        Assert.Equal("http://01jdaaaaaaaaaaaaaaaaaa0001-v2.localhost:39301/index.html", args[^1]);
        Assert.False(capturer.IsAvailable);
    }

    [AvaloniaFact]
    public void The_imaging_spots_blank_screenshots_and_scales_to_480_by_300()
    {
        using var folder = new TempFolder();
        var blank = Path.Combine(folder.Path, "blank.png");
        var drawn = Path.Combine(folder.Path, "drawn.png");
        var tall = Path.Combine(folder.Path, "tall.png");
        SavePicture(blank, 1280, 800, drawSomething: false);
        SavePicture(drawn, 1280, 800, drawSomething: true);
        SavePicture(tall, 1280, 1000, drawSomething: true);
        var imaging = new AvaloniaThumbnailImaging();

        Assert.True(imaging.IsMostlyBlank(blank));
        Assert.False(imaging.IsMostlyBlank(drawn));

        var scaled = Path.Combine(folder.Path, "scaled.png");
        imaging.Scale(drawn, scaled, 480, 300);
        using (var bitmap = new Bitmap(scaled)) Assert.Equal(new PixelSize(480, 300), bitmap.PixelSize);
        var cropped = Path.Combine(folder.Path, "cropped.png");
        imaging.Scale(tall, cropped, 480, 300);
        using (var bitmap = new Bitmap(cropped)) Assert.Equal(new PixelSize(480, 300), bitmap.PixelSize);
    }

    static void SavePicture(string path, int width, int height, bool drawSomething)
    {
        using var target = new RenderTargetBitmap(new PixelSize(width, height), new Vector(96, 96));
        using (var context = target.CreateDrawingContext())
        {
            context.FillRectangle(Avalonia.Media.Brushes.White, new Rect(0, 0, width, height));
            if (drawSomething)
            {
                context.FillRectangle(Avalonia.Media.Brushes.SteelBlue, new Rect(0, 0, width, 120));
                context.FillRectangle(Avalonia.Media.Brushes.DarkOrange, new Rect(80, 200, 500, 300));
            }
        }

        target.Save(path);
    }
}
