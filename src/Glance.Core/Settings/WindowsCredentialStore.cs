using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;

using Glance.Core.Providers;

namespace Glance.Core.Settings;

/// <summary>
/// Keeps the passwords in the Windows Credential Manager, as generic credentials of the current Windows user.
/// The app and <c>glance-mcp.exe</c> both use it, so it is in Core. A macOS app uses another <see cref="ICredentialStore"/>.
/// </summary>
/// <remarks>
/// The target name is <c>Glance:{provider}:{data source}</c> for the password of the user, and
/// <c>Glance:agent:{provider}:{data source}</c> for the agent login. The data source has no password in it.
/// </remarks>
[SupportedOSPlatform("windows")]
public sealed class WindowsCredentialStore : ICredentialStore
{
    private const int GenericCredential = 1;
    private const int PersistLocalMachine = 2;
    private const int ErrorNotFound = 1168;

    public string? GetPassword(ConnectionProfile profile)
    {
        ArgumentNullException.ThrowIfNull(profile);
        return Read(TargetOf(profile))?.Password;
    }

    public void SavePassword(ConnectionProfile profile, string password)
    {
        ArgumentNullException.ThrowIfNull(profile);
        ArgumentNullException.ThrowIfNull(password);
        Write(TargetOf(profile), profile.Name, password);
    }

    public void DeletePassword(ConnectionProfile profile)
    {
        ArgumentNullException.ThrowIfNull(profile);
        Delete(TargetOf(profile));
    }

    public AgentLogin? GetAgentLogin(ConnectionProfile profile)
    {
        ArgumentNullException.ThrowIfNull(profile);
        return Read(AgentTargetOf(profile)) is { } credential ? new AgentLogin(credential.UserName, credential.Password) : null;
    }

    public void SaveAgentLogin(ConnectionProfile profile, AgentLogin login)
    {
        ArgumentNullException.ThrowIfNull(profile);
        ArgumentNullException.ThrowIfNull(login);
        Write(AgentTargetOf(profile), login.Login, login.Password);
    }

    public void DeleteAgentLogin(ConnectionProfile profile)
    {
        ArgumentNullException.ThrowIfNull(profile);
        Delete(AgentTargetOf(profile));
    }

    private static string TargetOf(ConnectionProfile profile)
    {
        return $"Glance:{profile.ProviderId}:{profile.DataSource}";
    }

    private static string AgentTargetOf(ConnectionProfile profile)
    {
        return $"Glance:agent:{profile.ProviderId}:{profile.DataSource}";
    }

    private static (string UserName, string Password)? Read(string target)
    {
        if (!CredRead(target, GenericCredential, 0, out IntPtr pointer))
        {
            return Marshal.GetLastPInvokeError() == ErrorNotFound ? null : throw new Win32Exception(Marshal.GetLastPInvokeError());
        }

        try
        {
            Credential credential = Marshal.PtrToStructure<Credential>(pointer);
            return (
                Marshal.PtrToStringUni(credential.UserName) ?? "",
                Marshal.PtrToStringUni(credential.CredentialBlob, credential.CredentialBlobSize / sizeof(char)));
        }
        finally
        {
            CredFree(pointer);
        }
    }

    private static void Write(string targetName, string userNameText, string password)
    {
        IntPtr target = Marshal.StringToCoTaskMemUni(targetName);
        IntPtr userName = Marshal.StringToCoTaskMemUni(userNameText);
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

    private static void Delete(string target)
    {
        if (!CredDelete(target, GenericCredential, 0) && Marshal.GetLastPInvokeError() != ErrorNotFound)
        {
            throw new Win32Exception(Marshal.GetLastPInvokeError());
        }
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