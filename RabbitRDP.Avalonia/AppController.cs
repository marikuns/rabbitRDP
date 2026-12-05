using System;
using System.Threading.Tasks;
using Avalonia.Controls;
using RabbitRDP.Licensing;

namespace RabbitRDP.Avalonia;

/// <summary>
/// Minimal shared state for the connection manager. Session orchestration
/// (monitor windows, rendering) is added with the session port.
/// </summary>
public sealed class AppController
{
    private readonly string _configPath;

    public AppController(string configPath)
    {
        _configPath = configPath;
        var (root, selected, _) = ConfigLoader.Load(configPath);
        Root = root;
        Config = selected ?? new ConnectionProfile();
    }

    public AppConfig Root { get; }

    public ConnectionProfile Config { get; private set; }

    public event Action? ProfilesChanged;

    public void SaveRoot() => ConfigLoader.Save(_configPath, Root);

    public void SaveConfig()
    {
        Root.LastConnection = Config.Name;
        Root.LastConnectionId = Config.Id;
        ConfigLoader.Save(_configPath, Root);
    }

    public void SetActive(ConnectionProfile profile)
    {
        Config = profile;
        SaveConfig();
    }

    public void NotifyProfilesChanged() => ProfilesChanged?.Invoke();

    /// <summary>Inserts or replaces a profile and persists the configuration.</summary>
    public void ApplyProfile(ConnectionProfile profile, bool makeActive)
    {
        var index = Root.Connections.FindIndex(p =>
            string.Equals(p.Id, profile.Id, StringComparison.Ordinal));
        if (index >= 0)
            Root.Connections[index] = profile;
        else
            Root.Connections.Add(profile);

        if (makeActive)
        {
            Config = profile;
            Root.LastConnection = profile.Name;
            Root.LastConnectionId = profile.Id;
        }

        ConfigLoader.Save(_configPath, Root);
        NotifyProfilesChanged();
    }

    /// <summary>Placeholder until the RDP session is ported.</summary>
    public void Reconnect(ConnectionProfile profile)
    {
        // The session layer will restart the active session here.
    }

    /// <summary>Ensures the AES-GCM vault is unlocked, prompting the user if needed.</summary>
    public async Task<bool> EnsureVaultUnlockedAsync(Window? owner)
    {
        if (VaultSession.IsUnlocked)
            return true;

        if (Root.Vault is not null)
        {
            string? error = null;
            while (true)
            {
                var password = await MasterPasswordWindow.AskUnlockAsync(owner, error);
                if (password is null)
                    return false;

                var key = VaultService.Unlock(Root.Vault, password);
                if (key is null)
                {
                    error = "Неверный мастер-пароль.";
                    continue;
                }

                VaultSession.Unlock(key);
                AfterUnlock();
                return true;
            }
        }

        var created = await MasterPasswordWindow.AskCreateAsync(owner);
        if (created is null)
            return false;

        var (vault, newKey) = VaultService.Create(created);
        Root.Vault = vault;
        VaultSession.Unlock(newKey);
        AfterUnlock();
        return true;
    }

    private void AfterUnlock()
    {
        var key = VaultSession.Key;
        foreach (var profile in Root.Connections)
        {
            if (!profile.SavePassword)
            {
                profile.PasswordEncrypted = "";
                profile.PasswordDirty = false;
                continue;
            }

            if (!string.IsNullOrEmpty(profile.Password))
            {
                profile.PasswordEncrypted = VaultService.Encrypt(key, profile.Password);
                profile.PasswordDirty = false;
            }
            else if (!string.IsNullOrEmpty(profile.PasswordEncrypted))
            {
                profile.Password = VaultService.Decrypt(key, profile.PasswordEncrypted) ?? "";
            }
        }

        SaveRoot();
    }
}
