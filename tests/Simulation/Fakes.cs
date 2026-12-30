using System.Net;
using System.Text;
using App.Core.Diagnostics;

namespace App.Tests.Simulation;

/// <summary>Keeps every log line as "event key=value ...", for tests that check what was and was not logged.</summary>
public sealed class ListLog : ILog
{
    public List<string> Lines { get; } = [];
    public void Write(LogLevel level, string evt, params ReadOnlySpan<(string Key, object? Value)> fields)
    {
        var line = new StringBuilder(evt);
        foreach (var (key, value) in fields) line.Append(' ').Append(key).Append('=').Append(value);
        lock (Lines) Lines.Add(line.ToString());
    }
}

/// <summary>Answers by the part of the address that names the method or file. Everything else is "not found".</summary>
public sealed class FakeWeb : HttpMessageHandler
{
    private readonly Dictionary<string, Func<string, (HttpStatusCode, byte[])>> _answers = [];
    public List<string> Asked { get; } = [];
    public bool Offline { get; set; }

    public void Answer(string part, string body, HttpStatusCode status = HttpStatusCode.OK) => _answers[part] = _ => (status, Encoding.UTF8.GetBytes(body));
    public void AnswerWith(string part, Func<string, string> body) => _answers[part] = address => (HttpStatusCode.OK, Encoding.UTF8.GetBytes(body(address)));
    public void AnswerBytes(string part, byte[] body) => _answers[part] = _ => (HttpStatusCode.OK, body);

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        var address = request.RequestUri!.ToString();
        Asked.Add(address);
        if (Offline) throw new HttpRequestException(HttpRequestError.NameResolutionError, $"No such host is known ({address})");
        foreach (var (part, answer) in _answers)
        {
            if (!address.Contains(part, StringComparison.Ordinal)) continue;
            var (status, body) = answer(address);
            return Task.FromResult(new HttpResponseMessage(status) { Content = new ByteArrayContent(body) });
        }
        return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound) { Content = new ByteArrayContent([]) });
    }
}
