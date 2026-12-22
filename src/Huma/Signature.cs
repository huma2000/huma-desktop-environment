using System.Runtime.InteropServices;
using System.Security.Cryptography.X509Certificates;

namespace Huma;

/// <summary>Who signed a file (Authenticode), if Windows trusts the signature and the file is as it was signed; and what an installer says it is.</summary>
internal static class Signature
{
    /// <summary>The signer's name ("CN=…, O=…"); null: not signed, changed since, or not trusted.</summary>
    public static string? SignerOf(string path)
    {
        var name = Marshal.StringToCoTaskMemUni(path);
        var filePointer = Marshal.AllocCoTaskMem(Marshal.SizeOf<WINTRUST_FILE_INFO>());
        var action = new Guid("00AAC56B-CD44-11d0-8CC2-00C04FC295EE"); // WINTRUST_ACTION_GENERIC_VERIFY_V2
        var data = new WINTRUST_DATA
        {
            cbStruct = Marshal.SizeOf<WINTRUST_DATA>(), dwUIChoice = 2 /* none */, dwUnionChoice = 1 /* a file */,
            pFile = filePointer, dwStateAction = 1 /* verify */,
        };
        try
        {
            Marshal.StructureToPtr(new WINTRUST_FILE_INFO { cbStruct = Marshal.SizeOf<WINTRUST_FILE_INFO>(), pcwszFilePath = name }, filePointer, false);
            if (WinVerifyTrust(new IntPtr(-1), ref action, ref data) != 0) return null;
            var provider = WTHelperProvDataFromStateData(data.hWVTStateData);
            var signer = provider == IntPtr.Zero ? IntPtr.Zero : WTHelperGetProvSignerFromChain(provider, 0, false, 0);
            var certificate = signer == IntPtr.Zero ? IntPtr.Zero : WTHelperGetProvCertFromChain(signer, 0);
            if (certificate == IntPtr.Zero) return null;
            using var signedBy = new X509Certificate2(Marshal.ReadIntPtr(certificate, IntPtr.Size)); // CRYPT_PROVIDER_CERT.pCert, after its size
            return signedBy.Subject;
        }
        finally
        {
            data.dwStateAction = 2; // close
            _ = WinVerifyTrust(new IntPtr(-1), ref action, ref data);
            Marshal.FreeCoTaskMem(filePointer);
            Marshal.FreeCoTaskMem(name);
        }
    }

    /// <summary>A property of a Windows Installer package (its Property table: UpgradeCode, Manufacturer…); null if it has none or isn't one.</summary>
    public static string? InstallerProperty(string msi, string name)
    {
        if (name.Any(c => !char.IsAsciiLetterOrDigit(c))) throw new ArgumentException("Not a property's name", nameof(name));
        if (MsiOpenDatabaseW(msi, IntPtr.Zero /* MSIDBOPEN_READONLY */, out var database) != 0) return null;
        try
        {
            if (MsiDatabaseOpenViewW(database, $"SELECT `Value` FROM `Property` WHERE `Property`='{name}'", out var view) != 0) return null;
            try
            {
                if (MsiViewExecute(view, IntPtr.Zero) != 0 || MsiViewFetch(view, out var record) != 0) return null;
                try
                {
                    var size = 0;
                    var empty = new char[1];
                    if (MsiRecordGetStringW(record, 1, empty, ref size) is not (0 or 234 /* ERROR_MORE_DATA */)) return null;
                    var value = new char[++size];
                    return MsiRecordGetStringW(record, 1, value, ref size) == 0 ? new string(value, 0, size) : null;
                }
                finally { MsiCloseHandle(record); }
            }
            finally { MsiCloseHandle(view); }
        }
        finally { MsiCloseHandle(database); }
    }

    [DllImport("msi.dll", CharSet = CharSet.Unicode)] private static extern uint MsiOpenDatabaseW(string path, IntPtr persist, out IntPtr database);
    [DllImport("msi.dll", CharSet = CharSet.Unicode)] private static extern uint MsiDatabaseOpenViewW(IntPtr database, string query, out IntPtr view);
    [DllImport("msi.dll")] private static extern uint MsiViewExecute(IntPtr view, IntPtr record);
    [DllImport("msi.dll")] private static extern uint MsiViewFetch(IntPtr view, out IntPtr record);
    [DllImport("msi.dll", CharSet = CharSet.Unicode)] private static extern uint MsiRecordGetStringW(IntPtr record, uint field, [Out] char[] value, ref int size);
    [DllImport("msi.dll")] private static extern uint MsiCloseHandle(IntPtr handle);

    [StructLayout(LayoutKind.Sequential)]
    private struct WINTRUST_FILE_INFO
    {
        public int cbStruct;
        public IntPtr pcwszFilePath, hFile, pgKnownSubject;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WINTRUST_DATA
    {
        public int cbStruct;
        public IntPtr pPolicyCallbackData, pSIPClientData;
        public uint dwUIChoice, fdwRevocationChecks, dwUnionChoice;
        public IntPtr pFile;
        public uint dwStateAction;
        public IntPtr hWVTStateData, pwszURLReference;
        public uint dwProvFlags, dwUIContext;
        public IntPtr pSignatureSettings;
    }

    [DllImport("wintrust.dll")] private static extern int WinVerifyTrust(IntPtr window, ref Guid action, ref WINTRUST_DATA data);
    [DllImport("wintrust.dll")] private static extern IntPtr WTHelperProvDataFromStateData(IntPtr state);
    [DllImport("wintrust.dll")] private static extern IntPtr WTHelperGetProvSignerFromChain(IntPtr provider, uint signer, [MarshalAs(UnmanagedType.Bool)] bool counter, uint counterSigner);
    [DllImport("wintrust.dll")] private static extern IntPtr WTHelperGetProvCertFromChain(IntPtr signer, uint certificate);
}
