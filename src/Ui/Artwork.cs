using System.Collections.Concurrent;
using App.Ui.Logic;
using Godot;

namespace App.Ui;

/// <summary>
/// Makes and keeps the game images. Painting, and later decoding and resizing of real artwork, runs on worker
/// threads. The main thread only uploads finished images to the graphics card, one per frame, so a cold cache
/// costs no frames. Memory is bounded: the least recently used images go first, and what is on screen never goes.
/// </summary>
public sealed class Artwork(long budgetBytes, int workers)
{
    private sealed record Job(string Key, string GameId, int Width, int Height, bool Mipmaps);

    private readonly LruBudget<string> _budget = new(budgetBytes);
    private readonly Dictionary<string, ImageTexture> _textures = [];
    private readonly Dictionary<string, Job> _wanted = [];
    private readonly HashSet<string> _running = [];
    private readonly ConcurrentQueue<(Job Job, Image Image)> _finished = new();

    public long UsedBytes => _budget.Used;
    public int Pending => _wanted.Count + _running.Count;
    public int Uploads { get; private set; }

    public static string CoverKey(string gameId) => "cover:" + gameId;
    public static string HeroKey(string gameId) => "hero:" + gameId;

    /// <summary>
    /// The size at which a full-screen image is painted. Never more than 1920 wide: the painted images are soft by
    /// nature, and a quarter of the pixels of a 4K screen is a quarter of the memory and of the wait.
    /// </summary>
    public static (int Width, int Height) HeroSize(Vector2 view, float pixelsPerUnit)
    {
        var width = Mathf.Clamp(Mathf.CeilToInt(view.X * pixelsPerUnit), 320, 1920);
        return (width, Mathf.Max(180, Mathf.RoundToInt(width * view.Y / Mathf.Max(view.X, 1))));
    }

    /// <summary>The image if it is ready. Asking counts as using it.</summary>
    public ImageTexture? Get(string key)
    {
        if (!_textures.TryGetValue(key, out var texture)) return null;
        _budget.Touch(key);
        return texture;
    }

    /// <summary>Asks for an image. Nothing happens if it is there or on its way.</summary>
    public void Want(string key, string gameId, int width, int height, bool mipmaps)
    {
        if (_textures.ContainsKey(key) || _running.Contains(key)) return;
        _wanted[key] = new(key, gameId, Math.Max(8, width), Math.Max(8, height), mipmaps);
    }

    /// <param name="priority">Lower is sooner. Null means that nobody needs the image any more, and it is dropped.</param>
    /// <param name="inUse">Images that are on screen. They are never evicted.</param>
    public void Pump(Func<string, int?> priority, Func<string, bool> inUse)
    {
        // One upload per frame keeps the cost of a frame flat, however many images finish at once.
        if (_finished.TryDequeue(out var done))
        {
            _running.Remove(done.Job.Key);
            if (priority(done.Job.Key) is not null)
            {
                var texture = ImageTexture.CreateFromImage(done.Image);
                Uploads++;
                Forget(done.Job.Key);
                _textures[done.Job.Key] = texture;
                // Four bytes a pixel, and a third more for the smaller copies that keep a shrunken image smooth.
                var bytes = (long)done.Job.Width * done.Job.Height * 4 * (done.Job.Mipmaps ? 4 : 3) / 3;
                foreach (var evicted in _budget.Add(done.Job.Key, bytes, inUse)) Forget(evicted);
            }
            done.Image.Dispose();
        }

        while (_running.Count < workers && _wanted.Count > 0)
        {
            Job? next = null;
            var best = int.MaxValue;
            foreach (var job in _wanted.Values.ToList())
            {
                if (priority(job.Key) is not { } p) _wanted.Remove(job.Key);
                else if (p < best) (next, best) = (job, p);
            }
            if (next is null) break;
            _wanted.Remove(next.Key);
            _running.Add(next.Key);
            var started = next;
            Task.Run(() =>
            {
                var pixels = CoverPainter.Paint(CoverDesign.For(started.GameId), started.Width, started.Height);
                var image = Image.CreateFromData(started.Width, started.Height, false, Image.Format.Rgba8, pixels);
                if (started.Mipmaps) image.GenerateMipmaps();
                _finished.Enqueue((started, image));
            });
        }
    }

    /// <summary>Gives memory back, for example while a game runs. Images for which keep answers true stay.</summary>
    public void Release(Func<string, bool> keep)
    {
        foreach (var key in _budget.RemoveWhere(k => !keep(k))) Forget(key, counted: false);
        _wanted.Clear();
    }

    private void Forget(string key, bool counted = true)
    {
        if (counted) _budget.Remove(key);
        if (_textures.Remove(key, out var texture)) texture.Dispose();
    }
}
