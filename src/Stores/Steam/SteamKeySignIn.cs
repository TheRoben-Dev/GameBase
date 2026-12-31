using System.Globalization;
using App.Core.Platform;

namespace App.Stores.Steam;

/// <summary>
/// Sign-in for 1.0: the user's own Steam Web API key (https://steamcommunity.com/dev/apikey), kept in the secret
/// store, which encrypts it for the current Windows user. The key is never logged and never leaves the PC
/// except in calls to Steam itself.
/// </summary>
public sealed class SteamKeySignIn(ISecretStore secrets) : ISteamSignIn
{
    public const string KeyName = "steam.webApiKey", IdName = "steam.steamId";
    private readonly Lock _gate = new();
    private SteamCredentials? _current;
    private bool _read;

    public SteamCredentials? Current
    {
        get
        {
            lock (_gate)
            {
                if (_read) return _current;
                _read = true;
                try
                {
                    if (secrets.Get(KeyName) is { Length: 32 } key && ulong.TryParse(secrets.Get(IdName), NumberStyles.None, CultureInfo.InvariantCulture, out var id) && SteamFiles.IsPersonId(id))
                        _current = new(key, id);
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or System.Security.Cryptography.CryptographicException) { }
                return _current;
            }
        }
    }

    public void Keep(SteamCredentials credentials)
    {
        lock (_gate)
        {
            secrets.Set(KeyName, credentials.Key);
            secrets.Set(IdName, credentials.SteamId.ToString(CultureInfo.InvariantCulture));
            (_current, _read) = (credentials, true);
        }
    }

    public void Forget()
    {
        lock (_gate)
        {
            secrets.Delete(KeyName);
            secrets.Delete(IdName);
            (_current, _read) = (null, true);
        }
    }
}
