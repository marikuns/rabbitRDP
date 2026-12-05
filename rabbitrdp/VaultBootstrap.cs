using System.Windows;

namespace RabbitRDP;

/// <summary>Unlock/create prompts and one-time migration into the vault.</summary>
internal static class VaultBootstrap
{
    public static void InitializeOnStartup(string configPath, AppConfig root)
    {
        var needsPrompt = root.Vault is not null &&
                          (root.Connections.Any(p => !string.IsNullOrEmpty(p.PasswordEncrypted) ||
                                                     !string.IsNullOrEmpty(p.LegacyPassword)) ||
                           HasInterimCredential(root));
        var hasLegacy = root.Connections.Any(p => !string.IsNullOrEmpty(p.LegacyPassword)) ||
                        HasInterimCredential(root);

        if (needsPrompt || (root.Vault is null && hasLegacy))
            EnsureUnlocked(configPath, root, null);
    }

    public static bool EnsureUnlocked(string configPath, AppConfig root, Window? owner)
    {
        if (VaultSession.IsUnlocked)
            return true;

        if (root.Vault is not null)
        {
            string? error = null;
            while (true)
            {
                var password = MasterPasswordWindow.AskUnlock(owner, error);
                if (password is null)
                    return false;

                var key = VaultService.Unlock(root.Vault, password);
                if (key is null)
                {
                    error = Loc.T("master.error.wrong");
                    continue;
                }

                VaultSession.Unlock(key);
                AfterUnlock(configPath, root);
                return true;
            }
        }

        var created = MasterPasswordWindow.AskCreate(owner);
        if (created is null)
            return false;

        var (vault, newKey) = VaultService.Create(created);
        root.Vault = vault;
        VaultSession.Unlock(newKey);
        AfterUnlock(configPath, root);
        return true;
    }

    private static bool HasInterimCredential(AppConfig root) =>
        root.Connections.Any(p => p.SavePassword &&
                                  string.IsNullOrEmpty(p.PasswordEncrypted) &&
                                  string.IsNullOrEmpty(p.LegacyPassword) &&
                                  LegacyCredentialStore.Read(p.Id) is not null);

    private static void AfterUnlock(string configPath, AppConfig root)
    {
        var key = VaultSession.Key;

        foreach (var profile in root.Connections)
        {
            if (!profile.SavePassword)
            {
                profile.PasswordEncrypted = "";
                profile.LegacyPassword = null;
                profile.PasswordDirty = false;
                LegacyCredentialStore.Delete(profile.Id);
                continue;
            }

            var plain = profile.Password;
            if (string.IsNullOrEmpty(plain))
                plain = profile.LegacyPassword;
            if (string.IsNullOrEmpty(plain) && string.IsNullOrEmpty(profile.PasswordEncrypted))
                plain = LegacyCredentialStore.Read(profile.Id);

            if (!string.IsNullOrEmpty(plain))
            {
                profile.Password = plain;
                profile.PasswordEncrypted = VaultService.Encrypt(key, plain);
                profile.LegacyPassword = null;
                profile.PasswordDirty = false;
            }
            else if (!string.IsNullOrEmpty(profile.PasswordEncrypted))
            {
                var decrypted = VaultService.Decrypt(key, profile.PasswordEncrypted);
                if (decrypted is null)
                    Log.WriteRaw("WARN", $"could not decrypt password for '{profile.Name}'");
                profile.Password = decrypted ?? "";
            }

            profile.LegacyPassword = null;

            // The interim Credential Manager build is superseded by the vault.
            LegacyCredentialStore.Delete(profile.Id);
        }

        try
        {
            ConfigLoader.Save(configPath, root);
        }
        catch (Exception ex)
        {
            Log.WriteRaw("WARN", $"config save after vault unlock failed: {ex.Message}");
        }
    }
}
