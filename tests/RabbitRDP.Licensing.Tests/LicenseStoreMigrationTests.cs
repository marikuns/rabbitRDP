using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using RabbitRDP.Licensing;
using Xunit;

namespace RabbitRDP.Licensing.Tests;

public sealed class LicenseStoreMigrationTests
{
    private static readonly byte[] Entropy = Encoding.UTF8.GetBytes("RabbitRDP.License.v2.Store");

    [Fact]
    public void Legacy_dpapi_blob_is_migrated_to_aes()
    {
        if (!OperatingSystem.IsWindows())
            return;

        var directory = TestFiles.NewDirectory();
        try
        {
            var store = new LicenseStore(directory);
            var plain = JsonSerializer.SerializeToUtf8Bytes(
                new StoredLicense { Key = "RBRDP-legacy.signature" }, LicenseJson.Options);
            File.WriteAllBytes(store.FilePath, Protect(plain, Entropy));

            var loaded = store.Load();

            Assert.Equal("RBRDP-legacy.signature", loaded?.Key);

            var bytes = File.ReadAllBytes(store.FilePath);
            Assert.True(bytes.Length > 6);
            Assert.Equal("RBRDP2"u8.ToArray(), bytes[..6]);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void Key_file_is_private_on_unix()
    {
        if (OperatingSystem.IsWindows())
            return;

        var directory = TestFiles.NewDirectory();
        try
        {
            var store = new LicenseStore(directory);
            store.Save(new StoredLicense { Key = "key" });

            var keyPath = Path.Combine(directory, "license.key");
            Assert.True(File.Exists(keyPath));
            Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite,
                         File.GetUnixFileMode(keyPath));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct DataBlob
    {
        public int cbData;
        public IntPtr pbData;
    }

    [DllImport("crypt32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CryptProtectData(
        ref DataBlob pDataIn,
        IntPtr ppszDataDescr,
        ref DataBlob pOptionalEntropy,
        IntPtr pvReserved,
        IntPtr pPromptStruct,
        int dwFlags,
        out DataBlob pDataOut);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr LocalFree(IntPtr hMem);

    private static byte[] Protect(byte[] data, byte[] entropy)
    {
        var dataHandle = GCHandle.Alloc(data, GCHandleType.Pinned);
        var entropyHandle = GCHandle.Alloc(entropy, GCHandleType.Pinned);
        try
        {
            var input = new DataBlob
            {
                cbData = data.Length,
                pbData = dataHandle.AddrOfPinnedObject(),
            };
            var entropyBlob = new DataBlob
            {
                cbData = entropy.Length,
                pbData = entropyHandle.AddrOfPinnedObject(),
            };

            Assert.True(CryptProtectData(ref input, IntPtr.Zero, ref entropyBlob, IntPtr.Zero,
                                         IntPtr.Zero, 0, out var output));
            try
            {
                var result = new byte[output.cbData];
                Marshal.Copy(output.pbData, result, 0, result.Length);
                return result;
            }
            finally
            {
                if (output.pbData != IntPtr.Zero)
                    LocalFree(output.pbData);
            }
        }
        finally
        {
            if (dataHandle.IsAllocated)
                dataHandle.Free();
            if (entropyHandle.IsAllocated)
                entropyHandle.Free();
        }
    }
}
