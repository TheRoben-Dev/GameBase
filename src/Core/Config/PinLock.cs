using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace App.Core.Config;

public enum PinAnswer { Right, Wrong, Wait, NoPin }

/// <summary>
/// The PIN that stands before the hidden games. Only a salted, slow hash of it is kept, in a file of its own in
/// the data folder. It keeps someone on the sofa out, not someone at the keyboard: whoever can delete that file
/// can choose a new PIN, and that is also the way back in for a user who forgot theirs.
/// </summary>
/// <param name="path">Where the hash is kept. Null keeps it in memory only, as the simulator does.</param>
public sealed class PinLock(string? path, TimeProvider time)
{
    public const int FreeTries = 5;
    private const int Iterations = 200_000, HashBytes = 32;
    private readonly Lock _gate = new();
    private (byte[] Salt, byte[] Hash, int Iterations)? _pin;
    private bool _loaded;
    private int _wrong;
    private DateTimeOffset _waitUntil;

    /// <summary>A PIN is four or six digits, nothing else.</summary>
    public static bool IsPin(string? text) => text is { Length: 4 or 6 } && text.All(char.IsAsciiDigit);

    public bool HasPin
    {
        get { lock (_gate) return Load() is not null; }
    }

    /// <summary>Whole seconds until the next try is taken, after too many wrong ones. Zero when a try is free.</summary>
    public int WaitSeconds
    {
        get { lock (_gate) return Wait(); }
    }

    public PinAnswer Check(string pin)
    {
        lock (_gate)
        {
            if (Load() is not { } kept) return PinAnswer.NoPin;
            if (Wait() > 0) return PinAnswer.Wait;
            if (IsPin(pin) && CryptographicOperations.FixedTimeEquals(Hash(pin, kept.Salt, kept.Iterations), kept.Hash))
            {
                _wrong = 0;
                return PinAnswer.Right;
            }
            // Five tries are free. After that each wrong one costs a wait that doubles, up to a quarter of an hour.
            if (++_wrong >= FreeTries) _waitUntil = time.GetUtcNow() + TimeSpan.FromSeconds(Math.Min(900, 30 * Math.Pow(2, _wrong - FreeTries)));
            return PinAnswer.Wrong;
        }
    }

    /// <returns>False for what is no PIN, or when it could not be written down.</returns>
    public bool Set(string pin)
    {
        if (!IsPin(pin)) return false;
        lock (_gate)
        {
            var salt = RandomNumberGenerator.GetBytes(16);
            var next = (salt, Hash(pin, salt, Iterations), Iterations);
            if (path is not null)
            {
                try
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
                    var json = new JsonObject { ["salt"] = Convert.ToBase64String(next.salt), ["hash"] = Convert.ToBase64String(next.Item2), ["iterations"] = Iterations };
                    File.WriteAllText(path + ".new", json.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
                    File.Move(path + ".new", path, overwrite: true);
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
            }
            (_pin, _loaded, _wrong, _waitUntil) = (next, true, 0, default);
            return true;
        }
    }

    private int Wait() => (int)Math.Ceiling(Math.Max(0, (_waitUntil - time.GetUtcNow()).TotalSeconds));

    private (byte[] Salt, byte[] Hash, int Iterations)? Load()
    {
        // The file is looked at each time while there is no PIN, so that deleting it is all a reset takes.
        if (path is null || (_loaded && _pin is not null && File.Exists(path))) return _pin;
        (_pin, _loaded) = (null, true);
        try
        {
            if (!File.Exists(path) || new FileInfo(path).Length > 4096) return null;
            var json = JsonNode.Parse(File.ReadAllText(path)) as JsonObject;
            if (json?["salt"] is JsonValue s && s.TryGetValue<string>(out var salt) && json["hash"] is JsonValue h && h.TryGetValue<string>(out var hash)
                && json["iterations"] is JsonValue i && i.TryGetValue<int>(out var iterations) && iterations is >= 1000 and <= 10_000_000)
            {
                var (saltBytes, hashBytes) = (Convert.FromBase64String(salt), Convert.FromBase64String(hash));
                if (saltBytes.Length >= 8 && hashBytes.Length == HashBytes) _pin = (saltBytes, hashBytes, iterations);
            }
        }
        // A file that can't be read is no PIN. The next one chosen replaces it.
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or FormatException or InvalidOperationException) { }
        return _pin;
    }

    private static byte[] Hash(string pin, byte[] salt, int iterations) =>
        Rfc2898DeriveBytes.Pbkdf2(Encoding.UTF8.GetBytes(pin), salt, iterations, HashAlgorithmName.SHA256, HashBytes);
}
