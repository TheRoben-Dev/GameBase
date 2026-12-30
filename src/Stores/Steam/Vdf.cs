using System.Text;

namespace App.Stores.Steam;

/// <summary>One entry of a Valve "KeyValues" text file: either a text value or a list of named children.</summary>
public sealed class VdfNode
{
    private readonly List<KeyValuePair<string, VdfNode>> _children = [];

    public string? Value { get; }
    public IReadOnlyList<KeyValuePair<string, VdfNode>> Children => _children;

    public VdfNode(string? value = null) => Value = value;

    internal void Add(string key, VdfNode node) => _children.Add(new(key, node));

    /// <summary>The first child with this name. Steam writes the same key in different letter cases over the years, so case is ignored.</summary>
    public VdfNode? this[string key]
    {
        get
        {
            foreach (var child in _children)
                if (string.Equals(child.Key, key, StringComparison.OrdinalIgnoreCase)) return child.Value;
            return null;
        }
    }

    /// <summary>Follows child names downward; null as soon as one is missing.</summary>
    public VdfNode? Find(params string[] path)
    {
        var node = this;
        foreach (var key in path)
        {
            node = node[key];
            if (node is null) return null;
        }
        return node;
    }

    public string? Text(string key) => this[key]?.Value;
    public long Number(string key) => long.TryParse(Text(key), out var number) ? number : 0;
}

/// <summary>
/// Reads the text form of Valve's KeyValues format, which Steam uses for its library and app files.
/// Format: https://developer.valvesoftware.com/wiki/KeyValues
/// </summary>
public static class Vdf
{
    // Files we read are a few kilobytes; localconfig.vdf can reach some megabytes. Anything far beyond is not one of them.
    public const int MaxLength = 64 * 1024 * 1024;
    private const int MaxDepth = 64;

    /// <summary>The parsed file as a root whose children are the file's top-level keys. Null when the text is not valid.</summary>
    public static VdfNode? Parse(string text)
    {
        if (text.Length > MaxLength) return null;
        var position = 0;
        var root = new VdfNode();
        return ReadChildren(text, ref position, root, depth: 0, top: true) ? root : null;
    }

    public static VdfNode? ParseFile(string path)
    {
        try
        {
            var file = new FileInfo(path);
            if (!file.Exists || file.Length > MaxLength) return null;
            // Steam rewrites these files while it runs, so others may have them open for writing.
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var reader = new StreamReader(stream, Encoding.UTF8);
            return Parse(reader.ReadToEnd());
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            return null;
        }
    }

    private static bool ReadChildren(string text, ref int position, VdfNode parent, int depth, bool top)
    {
        if (depth > MaxDepth) return false;
        while (true)
        {
            var key = ReadToken(text, ref position, out var kind);
            // A condition such as [$WIN32] may follow a value. Steam's own files don't use them; skip.
            while (kind == Token.Condition) key = ReadToken(text, ref position, out kind);
            if (kind == Token.End) return top;
            if (kind == Token.Close) return !top;
            if (kind != Token.Text) return false;

            var value = ReadToken(text, ref position, out kind);
            while (kind == Token.Condition) value = ReadToken(text, ref position, out kind);
            if (kind == Token.Open)
            {
                var node = new VdfNode();
                if (!ReadChildren(text, ref position, node, depth + 1, top: false)) return false;
                parent.Add(key, node);
            }
            else if (kind == Token.Text)
            {
                parent.Add(key, new VdfNode(value));
            }
            else
            {
                return false;
            }
        }
    }

    private enum Token { Text, Open, Close, Condition, End }

    private static string ReadToken(string text, ref int position, out Token kind)
    {
        while (true)
        {
            while (position < text.Length && (char.IsWhiteSpace(text[position]) || text[position] == '\uFEFF')) position++;
            if (position + 1 < text.Length && text[position] == '/' && text[position + 1] == '/')
            {
                while (position < text.Length && text[position] != '\n') position++;
                continue;
            }
            break;
        }
        if (position >= text.Length) { kind = Token.End; return ""; }

        var c = text[position];
        if (c == '{') { position++; kind = Token.Open; return ""; }
        if (c == '}') { position++; kind = Token.Close; return ""; }
        if (c == '"')
        {
            position++;
            var builder = new StringBuilder();
            while (position < text.Length && text[position] != '"')
            {
                if (text[position] == '\\' && position + 1 < text.Length)
                {
                    position++;
                    builder.Append(text[position] switch { 'n' => '\n', 't' => '\t', 'r' => '\r', var other => other });
                }
                else
                {
                    builder.Append(text[position]);
                }
                position++;
            }
            position++; // the closing quote, or one past the end of a cut-off file
            kind = Token.Text;
            return builder.ToString();
        }
        var start = position;
        while (position < text.Length && !char.IsWhiteSpace(text[position]) && text[position] is not ('{' or '}' or '"')) position++;
        var word = text[start..position];
        kind = word.Length > 2 && word[0] == '[' && word[^1] == ']' ? Token.Condition : Token.Text;
        return word;
    }
}
