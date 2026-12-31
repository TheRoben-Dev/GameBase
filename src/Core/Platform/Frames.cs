using System.Globalization;

namespace App.Core.Platform;

/// <param name="Fps">Frames per second over the last moments.</param>
/// <param name="LowFps">The rate of the slowest hundredth of the last seconds' frames, averaged ("1 % low"): what a stutter feels like.</param>
public sealed record FrameStats(double Fps, double LowFps);

/// <summary>
/// Measures how fast one program presents its frames, from outside: Windows' own event tracing says when a frame
/// was presented. Nothing is loaded into the game and none of its memory is read.
/// </summary>
public interface IFrameMeter
{
    /// <summary>Measures this process from now on; null stops measuring. Never waits.</summary>
    void Watch(int? pid);
    /// <returns>Null while nothing is measured or no frame came lately.</returns>
    FrameStats? Read();
    /// <summary>Why nothing can be measured (no-tool, no-access, failed), or null while all is well.</summary>
    string? Problem { get; }
    /// <summary>What the measuring has seen so far, in words, for someone who wants to know why there is no reading. Null when there is nothing to say.</summary>
    string? Detail => null;
}

/// <summary>The frame times of the last seconds, and what they say.</summary>
public sealed class FrameWindow(TimeProvider time, double seconds = 5, double recentSeconds = 1.5)
{
    private readonly Lock _gate = new();
    private readonly Queue<(long At, double Ms)> _frames = new();

    public void Add(double frameMs)
    {
        // A first frame after a pause, or a line that makes no sense, says nothing about the rate.
        if (!double.IsFinite(frameMs) || frameMs is <= 0 or > 2000) return;
        lock (_gate)
        {
            _frames.Enqueue((time.GetTimestamp(), frameMs));
            Trim();
            // A game at a thousand frames per second must not fill memory.
            while (_frames.Count > 8192) _frames.Dequeue();
        }
    }

    public void Clear()
    {
        lock (_gate) _frames.Clear();
    }

    public FrameStats? Read()
    {
        lock (_gate)
        {
            Trim();
            var now = time.GetTimestamp();
            var recent = _frames.Where(f => time.GetElapsedTime(f.At, now).TotalSeconds <= recentSeconds).Select(f => f.Ms).ToList();
            // A handful of frames is no rate yet, and none lately means the game stands still or is gone.
            if (recent.Count < 5) return null;
            // "1 % low": the average of the slowest hundredth of the frames in the window.
            var all = _frames.Select(f => f.Ms).Order().ToList();
            var slow = all.TakeLast(Math.Max(1, (int)Math.Ceiling(all.Count * 0.01))).Average();
            return new(Math.Round(1000 / recent.Average(), 1), Math.Round(1000 / slow, 1));
        }
    }

    private void Trim()
    {
        var now = time.GetTimestamp();
        while (_frames.Count > 0 && time.GetElapsedTime(_frames.Peek().At, now).TotalSeconds > seconds) _frames.Dequeue();
    }
}

/// <summary>
/// Reads the lines PresentMon writes to its output: a header that names the columns, then one line per frame.
/// The columns are found by name, because they differ between versions and options (msBetweenPresents in the
/// 1.x metrics, MsBetweenPresents or FrameTime in 2.x).
/// </summary>
public sealed class PresentMonCsv
{
    private static readonly string[] FrameColumns = ["MsBetweenPresents", "FrameTime"];
    private int _frame = -1, _pid = -1, _columns;

    public bool HasHeader => _frame >= 0;

    /// <returns>The frame time in milliseconds when the line is a frame of that process; null for the header and everything else.</returns>
    public double? Line(string line, int pid)
    {
        if (string.IsNullOrWhiteSpace(line)) return null;
        var parts = line.Split(',');
        if (!HasHeader)
        {
            var frame = Array.FindIndex(parts, p => FrameColumns.Contains(p.Trim(), StringComparer.OrdinalIgnoreCase));
            if (frame >= 0) (_frame, _pid, _columns) = (frame, Array.FindIndex(parts, p => p.Trim().Equals("ProcessID", StringComparison.OrdinalIgnoreCase)), parts.Length);
            return null;
        }
        // A name with a comma in it would shift the columns. Such a line is left out and not guessed at.
        if (parts.Length != _columns) return null;
        if (_pid >= 0 && (!int.TryParse(parts[_pid], NumberStyles.Integer, CultureInfo.InvariantCulture, out var from) || from != pid)) return null;
        return double.TryParse(parts[_frame], NumberStyles.Float, CultureInfo.InvariantCulture, out var ms) ? ms : null;
    }
}
