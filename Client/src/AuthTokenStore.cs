using System;
using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;

namespace KSA.Mods.Multiplayer
{
    internal static class AuthTokenStore
    {
        private const int CryptProtectUiForbidden = 0x1;
        private static readonly string AuthPath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "Kitten Space Agency",
            "Mods",
            "Multiplayer",
            "auth.dat");

        public static bool Exists => File.Exists(AuthPath);

        public static CachedAuth? Load()
        {
            if (!RuntimeInformation.IsOSPlatform(OSPlatform.Windows) ||
                !File.Exists(AuthPath))
            {
                return null;
            }

            try
            {
                byte[] encrypted = File.ReadAllBytes(AuthPath);
                byte[] plaintext = Unprotect(encrypted);
                return JsonSerializer.Deserialize<CachedAuth>(plaintext);
            }
            catch
            {
                return null;
            }
        }

        public static void Save(CachedAuth auth)
        {
            if (!RuntimeInformation.IsOSPlatform(OSPlatform.Windows) ||
                string.IsNullOrWhiteSpace(auth.RefreshToken))
            {
                return;
            }

            byte[] plaintext = JsonSerializer.SerializeToUtf8Bytes(auth);
            byte[] encrypted = Protect(plaintext);
            string? directory = Path.GetDirectoryName(AuthPath);
            if (directory != null)
                Directory.CreateDirectory(directory);
            File.WriteAllBytes(AuthPath, encrypted);
        }

        public static void Clear()
        {
            try
            {
                if (File.Exists(AuthPath))
                    File.Delete(AuthPath);
            }
            catch
            {
                // A failed cleanup should not break multiplayer.
            }
        }

        private static byte[] Protect(byte[] plaintext)
        {
            DataBlob input = CreateBlob(plaintext);
            try
            {
                if (!CryptProtectData(
                        ref input,
                        "KSA Multiplayer login",
                        IntPtr.Zero,
                        IntPtr.Zero,
                        IntPtr.Zero,
                        CryptProtectUiForbidden,
                        out DataBlob output))
                {
                    throw new Win32Exception(Marshal.GetLastWin32Error());
                }

                return CopyAndFree(output);
            }
            finally
            {
                Marshal.FreeHGlobal(input.Data);
            }
        }

        private static byte[] Unprotect(byte[] encrypted)
        {
            DataBlob input = CreateBlob(encrypted);
            IntPtr description = IntPtr.Zero;
            try
            {
                if (!CryptUnprotectData(
                        ref input,
                        out description,
                        IntPtr.Zero,
                        IntPtr.Zero,
                        IntPtr.Zero,
                        CryptProtectUiForbidden,
                        out DataBlob output))
                {
                    throw new Win32Exception(Marshal.GetLastWin32Error());
                }

                return CopyAndFree(output);
            }
            finally
            {
                Marshal.FreeHGlobal(input.Data);
                if (description != IntPtr.Zero)
                    LocalFree(description);
            }
        }

        private static DataBlob CreateBlob(byte[] value)
        {
            IntPtr data = Marshal.AllocHGlobal(value.Length);
            Marshal.Copy(value, 0, data, value.Length);
            return new DataBlob { Size = value.Length, Data = data };
        }

        private static byte[] CopyAndFree(DataBlob blob)
        {
            try
            {
                byte[] value = new byte[blob.Size];
                Marshal.Copy(blob.Data, value, 0, blob.Size);
                return value;
            }
            finally
            {
                if (blob.Data != IntPtr.Zero)
                    LocalFree(blob.Data);
            }
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct DataBlob
        {
            public int Size;
            public IntPtr Data;
        }

        [DllImport(
            "crypt32.dll",
            CharSet = CharSet.Unicode,
            SetLastError = true)]
        private static extern bool CryptProtectData(
            ref DataBlob dataIn,
            string description,
            IntPtr optionalEntropy,
            IntPtr reserved,
            IntPtr prompt,
            int flags,
            out DataBlob dataOut);

        [DllImport(
            "crypt32.dll",
            CharSet = CharSet.Unicode,
            SetLastError = true)]
        private static extern bool CryptUnprotectData(
            ref DataBlob dataIn,
            out IntPtr description,
            IntPtr optionalEntropy,
            IntPtr reserved,
            IntPtr prompt,
            int flags,
            out DataBlob dataOut);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern IntPtr LocalFree(IntPtr memory);
    }

    internal sealed class CachedAuth
    {
        public string Issuer { get; set; } = "";
        public string ClientId { get; set; } = "";
        public string Username { get; set; } = "";
        public string RefreshToken { get; set; } = "";
    }
}
