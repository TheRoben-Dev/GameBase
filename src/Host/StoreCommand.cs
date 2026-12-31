using App.Core.Stores;

namespace App.Host;

/// <summary>
/// Signing in to a store from the command line, until the first-time setup screen exists. The secret is read
/// from standard input and never from the arguments, where other programs and the shell's history could see it.
/// </summary>
public static class StoreCommand
{
    public static string Usage => $"""
      --steam-sign-in [STEAMID64]
                     Read your own Steam Web API key from standard input, check it with Steam and keep it, encrypted
                     for your Windows account. Get the key at https://steamcommunity.com/dev/apikey and pass it without
                     typing it into the command, for example in PowerShell after copying it:
                       Get-Clipboard | & {App.Core.AppInfo.Name}.Host.exe --steam-sign-in
                     Without a number, the account that last signed in to Steam on this PC is used.
      --steam-sign-out
                     Forget the key.
      --steam-status Say whether a key is kept. The key itself is never shown.
""";

    public static bool Wanted(string[] args) => args.Any(a => a is "--steam-sign-in" or "--steam-sign-out" or "--steam-status");

    public static async Task<int> RunAsync(string[] args, IStoreSignIn? steam, TextReader input, TextWriter output, CancellationToken ct)
    {
        if (steam is null)
        {
            output.WriteLine("Steam is not part of this run.");
            return 2;
        }
        if (args.Contains("--steam-sign-out"))
        {
            steam.SignOut();
            output.WriteLine("The Steam key was forgotten.");
            return 0;
        }
        if (args.Contains("--steam-status"))
        {
            output.WriteLine(steam.SignedIn ? "A Steam key is kept for this Windows account." : "No Steam key is kept.");
            return 0;
        }

        var at = Array.IndexOf(args, "--steam-sign-in");
        var account = at + 1 < args.Length && !args[at + 1].StartsWith("--", StringComparison.Ordinal) ? args[at + 1] : null;
        // One line and no more: a key is 32 characters, and nothing longer is ever kept in memory here.
        var buffer = new char[256];
        var read = await input.ReadBlockAsync(buffer.AsMemory(), ct);
        var secret = new string(buffer, 0, read).Split('\n', '\r')[0];
        Array.Clear(buffer);
        var answer = await steam.SignInAsync(secret, account, ct);
        output.WriteLine(answer.Problem switch
        {
            StoreProblem.None => $"Signed in as {answer.Value}. Owned games, playtime, achievements and friends are fetched from now on.",
            StoreProblem.KeyRefused => "Steam did not accept this key. A key is 32 letters and digits, from https://steamcommunity.com/dev/apikey.",
            StoreProblem.NotSignedIn => account is null
                ? "No Steam account was found on this PC. Add your SteamID64 (17 digits) after --steam-sign-in."
                : "That is not a SteamID64. It has 17 digits and starts with 7656.",
            StoreProblem.Private => "The key works, but Steam shows nothing for this account. Set \"Game details\" to public in Steam's privacy settings, or check the SteamID64.",
            StoreProblem.Offline => "Steam could not be reached. Nothing was kept. Try again when the PC is online.",
            StoreProblem.NotKept => "Steam accepted the key, but this PC could not store it. Nothing was kept.",
            StoreProblem.Busy or StoreProblem.DailyLimit => "Steam is not answering right now. Nothing was kept. Try again later.",
            _ => "The key could not be checked or kept. Nothing was changed.",
        });
        return answer.Ok ? 0 : 1;
    }
}
