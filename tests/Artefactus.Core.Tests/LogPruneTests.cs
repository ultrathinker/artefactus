namespace Artefactus.Core.Tests;

public class LogPruneTests
{
    [Fact]
    public void Old_logs_go_and_the_logs_stay_under_their_size()
    {
        var folder = Path.Combine(Path.GetTempPath(), "artefactus-log-tests", Guid.NewGuid().ToString("N")[..12]);
        Directory.CreateDirectory(folder);
        try
        {
            Log.Initialize(folder);
            var now = DateTime.UtcNow;
            string Make(string name, int days, long bytes)
            {
                var path = Path.Combine(folder, name);
                using (var stream = File.Create(path)) stream.SetLength(bytes);
                File.SetLastWriteTimeUtc(path, now - TimeSpan.FromDays(days));
                return path;
            }

            var old = Make("app-old.log", 9, 10);
            var big1 = Make("debug-1.log", 3, 30L * 1024 * 1024);
            var big2 = Make("debug-2.log", 2, 30L * 1024 * 1024);
            var fresh = Make("app-new.log", 0, 1000);
            var other = Make("notes.txt", 30, 10);

            Log.Prune();

            Assert.False(File.Exists(old), "older than a week");
            Assert.False(File.Exists(big1), "the oldest goes while the logs are over 50 MB");
            Assert.True(File.Exists(big2));
            Assert.True(File.Exists(fresh));
            Assert.True(File.Exists(other), "only log files are touched");
        }
        finally
        {
            Directory.Delete(folder, true);
        }
    }
}
