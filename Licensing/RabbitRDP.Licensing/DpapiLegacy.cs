using System.Runtime.InteropServices;
using System.Text;

namespace RabbitRDP.Licensing;

/// <summary>
/// Reads the pre-AES license file that older Windows builds protected with
/// DPAPI. Kept separate from the normal store path: new writes always use
/// <see cref="AesGcmLicenseProtector"/>.
/// </summary>
internal static class DpapiLegacy
{
    private static readonly byte[] Entropy = Encoding.UTF8.GetBytes("RabbitRDP.License.v2.Store");

    public static byte[]? TryUnprotect(byte[] data)
    {
        if (!OperatingSystem.IsWindows() || data.Length == 0)
            return null;

        var dataHandle = GCHandle.Alloc(data, GCHandleType.Pinned);
        var entropyHandle = GCHandle.Alloc(Entropy, GCHandleType.Pinned);
        try
        {
            var input = new NativeMethods.DataBlob
            {
                cbData = data.Length,
                pbData = dataHandle.AddrOfPinnedObject(),
            };
            var entropy = new NativeMethods.DataBlob
            {
                cbData = Entropy.Length,
                pbData = entropyHandle.AddrOfPinnedObject(),
            };

            if (!NativeMethods.CryptUnprotectData(ref input, IntPtr.Zero, ref entropy, IntPtr.Zero,
                                                  IntPtr.Zero, 0, out var output))
                return null;

            try
            {
                if (output.pbData == IntPtr.Zero || output.cbData <= 0)
                    return null;

                var plain = new byte[output.cbData];
                Marshal.Copy(output.pbData, plain, 0, plain.Length);
                return plain;
            }
            finally
            {
                if (output.pbData != IntPtr.Zero)
                    NativeMethods.LocalFree(output.pbData);
            }
        }
        catch
        {
            return null;
        }
        finally
        {
            if (dataHandle.IsAllocated)
                dataHandle.Free();
            if (entropyHandle.IsAllocated)
                entropyHandle.Free();
        }
    }

    private static class NativeMethods
    {
        [StructLayout(LayoutKind.Sequential)]
        internal struct DataBlob
        {
            public int cbData;
            public IntPtr pbData;
        }

        [DllImport("crypt32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool CryptUnprotectData(
            ref DataBlob pDataIn,
            IntPtr ppszDataDescr,
            ref DataBlob pOptionalEntropy,
            IntPtr pvReserved,
            IntPtr pPromptStruct,
            int dwFlags,
            out DataBlob pDataOut);

        [DllImport("kernel32.dll", SetLastError = true)]
        internal static extern IntPtr LocalFree(IntPtr hMem);
    }
}
