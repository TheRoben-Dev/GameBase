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
    private readonly ConcurrentQueue<(Job Job, Image Image, Palette? Palette)> _finished = new();
    // Real pictures, where the Host knows of one. Everything else is painted.
    private readonly Dictionary<string, string> _files = [];
    private readonly Dictionary<string, Palette> _palettes = [];
    private readonly Dictionary<string, Job> _made = [];
    private readonly HashSet<string> _redo = [];
    // A replaced image may still be on screen in this frame. It is let go a few frames later.
    private readonly Queue<(ImageTexture Texture, int Frames)> _retired = new();

    public long UsedBytes => _budget.Used;
    public int Pending => _wanted.Count + _running.Count;
    public int Uploads { get; private set; }

    // Asked for every card in every frame: each name is put together once and kept, so that asking costs nothing.
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, string> CoverKeys = new(), HeroKeys = new();
    public static string CoverKey(string gameId) => CoverKeys.GetOrAdd(gameId, static id => "cover:" + id);
    public static string HeroKey(string gameId) => HeroKeys.GetOrAdd(gameId, static id => "hero:" + id);

    /// <summary>The size at which covers are made: that of the largest card that shows one, so every screen shares one image per game.</summary>
    public static (int Width, int Height) CoverSize(float pixelsPerUnit)
    {
        var metrics = new App.Ui.Logic.ShelfMetrics();
        var width = Mathf.CeilToInt(metrics.CardWidth * metrics.FocusScale * pixelsPerUnit);
        return (width, Mathf.CeilToInt(width * metrics.CardHeight / metrics.CardWidth));
    }

    /// <summary>
    /// The size at which a full-screen image is painted. Never more than 1920 wide: the painted images are soft by
    /// nature, and a quarter of the pixels of a 4K screen is a quarter of the memory and of the wait.
    /// </summary>
    public static (int Width, int Height) HeroSize(Vector2 view, float pixelsPerUnit)
    {
        var width = Mathf.Clamp(Mathf.CeilToInt(view.X * pixelsPerUnit), 320, 1920);
        return (width, Mathf.Max(180, Mathf.RoundToInt(width * view.Y / Mathf.Max(view.X, 1))));
    }

    /// <summary>
    /// Names the picture file to use for an image, or null for none. If the image was already made from something
    /// else, it is made again in the background and swapped in when ready; nothing flickers meanwhile.
    /// </summary>
    public void SetFile(string key, string? path)
    {
        if (path is null ? !_files.Remove(key) : _files.TryGetValue(key, out var old) && old == path) return;
        if (path is not null) _files[key] = path;
        else _palettes.Remove(key);
        if (_running.Contains(key)) _redo.Add(key);
        else if (_made.TryGetValue(key, out var job)) _wanted[key] = job;
    }

    /// <summary>The colors of a real picture, once it was read. Null for painted images, which bring their own.</summary>
    public Palette? PaletteOf(string key) => _palettes.TryGetValue(key, out var palette) ? palette : null;

    /// <summary>True when the image on show was made from a real picture, which brings the game's name with it.</summary>
    public bool IsReal(string key) => _palettes.ContainsKey(key);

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
        for (var i = _retired.Count; i > 0; i--)
        {
            var (old, frames) = _retired.Dequeue();
            if (frames <= 0) old.Dispose(); else _retired.Enqueue((old, frames - 1));
        }
        if (_finished.TryDequeue(out var done))
        {
            _running.Remove(done.Job.Key);
            // The picture file changed while this was being made: make it again from the new one.
            if (_redo.Remove(done.Job.Key)) _wanted[done.Job.Key] = done.Job;
            else if (priority(done.Job.Key) is not null)
            {
                var texture = ImageTexture.CreateFromImage(done.Image);
                Uploads++;
                _budget.Remove(done.Job.Key);
                if (_textures.Remove(done.Job.Key, out var replaced)) _retired.Enqueue((replaced, 3));
                _textures[done.Job.Key] = texture;
                _made[done.Job.Key] = done.Job;
                if (done.Palette is { } palette) _palettes[done.Job.Key] = palette; else _palettes.Remove(done.Job.Key);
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
            var file = _files.GetValueOrDefault(next.Key);
            Interlocked.Increment(ref _busy);
            Task.Run(() =>
            {
                try
                {
                    Palette? palette = null;
                    var image = file is null ? null : FromFile(file, started.Width, started.Height, out palette);
                    if (image is null)
                    {
                        var pixels = CoverPainter.Paint(CoverDesign.For(started.GameId), started.Width, started.Height);
                        image = Image.CreateFromData(started.Width, started.Height, false, Image.Format.Rgba8, pixels);
                    }
                    if (started.Mipmaps) image.GenerateMipmaps();
                    _finished.Enqueue((started, image, palette));
                }
                finally { Interlocked.Decrement(ref _busy); }
            });
        }
    }

    private int _busy;

    /// <summary>
    /// Before the program closes: nothing new is begun, and pictures that are being made on other threads are
    /// waited for, briefly. A thread that is still in the engine's code while the engine shuts down brings the
    /// program down (seen as exit code 139 on the Linux test machine, in the ambient sound's first version).
    /// </summary>
    public void Finish()
    {
        _wanted.Clear();
        var until = System.Environment.TickCount64 + 3000;
        while (Volatile.Read(ref _busy) > 0 && System.Environment.TickCount64 < until) Thread.Sleep(5);
    }

    /// <summary>
    /// Reads a picture file and fits it to the wanted shape, on a worker thread. A picture of roughly the right
    /// shape is cropped around its middle. One that is much wider, such as a store banner standing in for a
    /// missing cover, is shown whole on a ground of its own colors instead of being cut down to a sliver.
    /// Null when the file is not a readable picture; a painted image then takes its place.
    /// </summary>
    private static Image? FromFile(string file, int width, int height, out Palette? palette)
    {
        palette = null;
        Image? image = null;
        try
        {
            if (!File.Exists(file) || new FileInfo(file).Length > 64 * 1024 * 1024) return null;
            image = Image.LoadFromFile(file);
            if (image is null || image.IsEmpty() || image.GetWidth() < 8 || image.GetHeight() < 8) { image?.Dispose(); return null; }
            if (image.IsCompressed() && image.Decompress() != Error.Ok) { image.Dispose(); return null; }
            image.Convert(Image.Format.Rgba8);
            int w = image.GetWidth(), h = image.GetHeight();
            double want = (double)width / height, have = (double)w / h;
            if (have <= want * 1.6)
            {
                var region = have > want ? new Rect2I((int)((w - h * want) / 2), 0, Math.Max(1, (int)(h * want)), h) : new Rect2I(0, (int)((h - w / want) / 2), w, Math.Max(1, (int)(w / want)));
                var cropped = image.GetRegion(region);
                image.Dispose();
                image = cropped;
                image.Resize(width, height, Image.Interpolation.Lanczos);
                palette = Palette.FromPicture(image.GetData(), width, height);
            }
            else
            {
                var bandHeight = Math.Max(1, (int)(width / have));
                image.Resize(width, bandHeight, Image.Interpolation.Lanczos);
                var colors = Palette.FromPicture(image.GetData(), width, bandHeight);
                palette = colors;
                var ground = Image.CreateEmpty(width, height, false, Image.Format.Rgba8);
                for (var y = 0; y < height; y++)
                {
                    var c = Rgb.Lerp(colors.Primary.Scale(0.55f), colors.Deep, (float)y / height);
                    ground.FillRect(new Rect2I(0, y, width, 1), new Color(c.R, c.G, c.B));
                }
                ground.BlitRect(image, new Rect2I(0, 0, width, bandHeight), new Vector2I(0, (int)((height - bandHeight) * 0.36)));
                image.Dispose();
                image = ground;
            }
            return image;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException)
        {
            image?.Dispose();
            return null;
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
        _made.Remove(key);
    }
}
