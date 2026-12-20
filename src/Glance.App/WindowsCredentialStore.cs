using System.ComponentModel;
using System.Runtime.InteropServices;

using Glance.Core.Providers;
using Glance.Core.Settings;

namespace Glance.App;

/// <summary>
/// Keeps the passwords in the Windows Credential Manager, as generic credentials of the current Windows user.
/// The target name is <c>Glance:{provider}:{data source}</c>. The data source has no password in it.
/// </summary>
internal sealed class WindowsCredentialStore : ICredentialStore
{
    private const int GenericCredential = 1;
    private const int PersistLocalMachine = 2;
    private const int ErrorNotFound = 1168;

    public string? GetPassword(ConnectionProfile profile)
    {
        ArgumentNullException.ThrowIfNull(profile);
        if (!CredRead(TargetOf(profile), GenericCredential, 0, out IntPtr pointer))
        {
            return Marshal.GetLastPInvokeError() == ErrorNotFound ? null : throw new Win32Exception(Marshal.GetLastPInvokeError());
        }

        try
        {
            Credential credential = Marshal.PtrToStructure<Credential>(pointer);
            return Marshal.PtrToStringUni(credential.CredentialBlob, credential.CredentialBlobSize / sizeof(char));
        }
        finally
        {
            CredFree(pointer);
        }
    }

    public void SavePassword(ConnectionProfile profile, string password)
    {
        ArgumentNullException.ThrowIfNull(profile);
        ArgumentNullException.ThrowIfNull(password);
        IntPtr target = Marshal.StringToCoTaskMemUni(TargetOf(profile));
        IntPtr userName = Marshal.StringToCoTaskMemUni(profile.Name);
        IntPtr blob = Marshal.StringToCoTaskMemUni(password);
        try
        {
            Credential credential = new()
            {
                Type = GenericCredential,
                TargetName = target,
                UserName = userName,
                CredentialBlob = blob,
                CredentialBlobSize = password.Length * sizeof(char),
                Persist = PersistLocalMachine,
            };
            if (!CredWrite(ref credential, 0))
            {
                throw new Win32Exception(Marshal.GetLastPInvokeError());
            }
        }
        finally
        {
            // The password does not stay in memory longer than necessary.
            Marshal.ZeroFreeCoTaskMemUnicode(blob);
            Marshal.FreeCoTaskMem(userName);
            Marshal.FreeCoTaskMem(target);
        }
    }

    public void DeletePassword(ConnectionProfile profile)
    {
        ArgumentNullException.ThrowIfNull(profile);
        if (!CredDelete(TargetOf(profile), GenericCredential, 0) && Marshal.GetLastPInvokeError() != ErrorNotFound)
        {
            throw new Win32Exception(Marshal.GetLastPInvokeError());
        }
    }

    private static string TargetOf(ConnectionProfile profile)
    {
        return $"Glance:{profile.ProviderId}:{profile.DataSource}";
    }

    [DllImport("advapi32.dll", EntryPoint = "CredReadW", SetLastError = true, CharSet = CharSet.Unicode, ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CredRead(string target, int type, int flags, out IntPtr credential);

    [DllImport("advapi32.dll", EntryPoint = "CredWriteW", SetLastError = true, ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CredWrite(ref Credential credential, int flags);

    [DllImport("advapi32.dll", EntryPoint = "CredDeleteW", SetLastError = true, CharSet = CharSet.Unicode, ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CredDelete(string target, int type, int flags);

    [DllImport("advapi32.dll", EntryPoint = "CredFree", ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern void CredFree(IntPtr buffer);

    // CREDENTIALW from wincred.h. All fields are blittable, so the struct goes to the API as it is.
    [StructLayout(LayoutKind.Sequential)]
    private struct Credential
    {
        public int Flags;
        public int Type;
        public IntPtr TargetName;
        public IntPtr Comment;
        public int LastWrittenLow;
        public int LastWrittenHigh;
        public int CredentialBlobSize;
        public IntPtr CredentialBlob;
        public int Persist;
        public int AttributeCount;
        public IntPtr Attributes;
        public IntPtr TargetAlias;
        public IntPtr UserName;
    }
}