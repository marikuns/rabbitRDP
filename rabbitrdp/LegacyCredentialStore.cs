using System.Runtime.InteropServices;
using System.Text;

namespace RabbitRDP;

/// <summary>
/// Legacy Windows Credential Manager access, kept only for the one-time
/// migration from the interim build. New passwords use the AES-GCM vault.
/// </summary>
internal static class LegacyCredentialStore
{
    private const int CredTypeGeneric = 1;
    private const int ErrorNotFound = 1168;
    // Compatibility: interim builds stored credentials under the old brand.
    private const string TargetPrefix = "SuperRDP/";

    public static string? Read(string profileId)
    {
        if (string.IsNullOrWhiteSpace(profileId))
            return null;

        var target = Target(profileId);
        if (!CredRead(target, CredTypeGeneric, 0, out var credentialPtr) ||
            credentialPtr == IntPtr.Zero)
        {
            var error = Marshal.GetLastWin32Error();
            if (error != ErrorNotFound)
                Log.WriteRaw("WARN", $"credential read failed for {target}: {error}");
            return null;
        }

        try
        {
            var credential = Marshal.PtrToStructure<CREDENTIAL>(credentialPtr);
            if (credential.CredentialBlob == IntPtr.Zero || credential.CredentialBlobSize == 0)
                return null;

            var bytes = new byte[credential.CredentialBlobSize];
            Marshal.Copy(credential.CredentialBlob, bytes, 0, bytes.Length);
            var text = bytes.Length % 2 == 0
                ? Encoding.Unicode.GetString(bytes)
                : Encoding.UTF8.GetString(bytes);
            return text.TrimEnd('\0');
        }
        finally
        {
            CredFree(credentialPtr);
        }
    }

    public static void Delete(string profileId)
    {
        if (string.IsNullOrWhiteSpace(profileId))
            return;

        var target = Target(profileId);
        if (!CredDelete(target, CredTypeGeneric, 0))
        {
            var error = Marshal.GetLastWin32Error();
            if (error != ErrorNotFound)
                Log.WriteRaw("WARN", $"credential delete failed for {target}: {error}");
        }
    }

    private static string Target(string profileId) => TargetPrefix + profileId;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct CREDENTIAL
    {
        public uint Flags;
        public uint Type;
        [MarshalAs(UnmanagedType.LPWStr)] public string TargetName;
        [MarshalAs(UnmanagedType.LPWStr)] public string? Comment;
        public System.Runtime.InteropServices.ComTypes.FILETIME LastWritten;
        public uint CredentialBlobSize;
        public IntPtr CredentialBlob;
        public uint Persist;
        public uint AttributeCount;
        public IntPtr Attributes;
        [MarshalAs(UnmanagedType.LPWStr)] public string? TargetAlias;
        [MarshalAs(UnmanagedType.LPWStr)] public string UserName;
    }

    [DllImport("advapi32.dll", EntryPoint = "CredReadW", CharSet = CharSet.Unicode,
        SetLastError = true)]
    private static extern bool CredRead(string target, int type, int flags, out IntPtr credential);

    [DllImport("advapi32.dll", EntryPoint = "CredDeleteW", CharSet = CharSet.Unicode,
        SetLastError = true)]
    private static extern bool CredDelete(string target, int type, int flags);

    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern void CredFree(IntPtr buffer);
}
