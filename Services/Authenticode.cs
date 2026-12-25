using System.Runtime.InteropServices;

namespace PkgInspector.Services;

/// <summary>Verifies a file's embedded Authenticode signature with WinVerifyTrust.</summary>
public static class Authenticode
{
    /// <summary>
    /// True when the signature matches the file and chains to a trusted root.
    /// Revocation is not checked, so that inspecting a package stays offline.
    /// </summary>
    public static bool IsTrusted(string path)
    {
        var file = new FileInfoData { Size = (uint)Marshal.SizeOf<FileInfoData>(), Path = path };
        var filePointer = Marshal.AllocHGlobal(Marshal.SizeOf<FileInfoData>());
        Marshal.StructureToPtr(file, filePointer, false);
        try
        {
            var data = new TrustData
            {
                Size = (uint)Marshal.SizeOf<TrustData>(),
                UiChoice = 2,              // WTD_UI_NONE
                UnionChoice = 1,           // WTD_CHOICE_FILE
                File = filePointer,
                ProviderFlags = 0x1000,    // WTD_CACHE_ONLY_URL_RETRIEVAL
            };
            // WINTRUST_ACTION_GENERIC_VERIFY_V2
            var action = new Guid("00AAC56B-CD44-11d0-8CC2-00C04FC295EE");
            return WinVerifyTrust(new IntPtr(-1), ref action, ref data) == 0;
        }
        finally
        {
            Marshal.DestroyStructure<FileInfoData>(filePointer);
            Marshal.FreeHGlobal(filePointer);
        }
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct FileInfoData
    {
        public uint Size;
        [MarshalAs(UnmanagedType.LPWStr)] public string Path;
        public IntPtr Handle;
        public IntPtr KnownSubject;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct TrustData
    {
        public uint Size;
        public IntPtr PolicyCallbackData;
        public IntPtr SipClientData;
        public uint UiChoice;
        public uint RevocationChecks;
        public uint UnionChoice;
        public IntPtr File;
        public uint StateAction;
        public IntPtr StateData;
        public IntPtr UrlReference;
        public uint ProviderFlags;
        public uint UiContext;
        public IntPtr SignatureSettings;
    }

    [DllImport("wintrust.dll", ExactSpelling = true)]
    private static extern int WinVerifyTrust(IntPtr window, ref Guid action, ref TrustData data);
}
