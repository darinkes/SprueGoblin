using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text;

namespace SprueGoblin.Core.Platform;

/// <summary>
/// Keeps secrets such as an AI service's API key where the system keeps passwords, never in the settings file:
/// that file is plain JSON and ends up in backups and problem reports.
/// </summary>
public interface ISecretStore
{
    /// <summary>The secret saved under the name; null when there is none or it could not be read.</summary>
    string? Read(string name);

    /// <summary>Saves the secret under the name; false when the system has no place to keep it.</summary>
    bool Save(string name, string secret);

    /// <summary>Removes the secret, if there is one.</summary>
    void Delete(string name);
}

public static class SecretStores
{
    /// <summary>The system's own password store: Credential Manager, the Keychain or the Secret Service.</summary>
    public static ISecretStore ForThisSystem()
    {
        if (OperatingSystem.IsWindows())
        {
            return new WindowsCredentialStore();
        }

        if (OperatingSystem.IsMacOS())
        {
            return new MacKeychainStore();
        }

        return new SecretToolStore();
    }

    /// <summary>A store that keeps nothing: tests, and anything that must never touch the user's real keys.</summary>
    public static ISecretStore None { get; } = new NoSecretStore();

    private sealed class NoSecretStore : ISecretStore
    {
        public string? Read(string name)
        {
            return null;
        }

        public bool Save(string name, string secret)
        {
            return false;
        }

        public void Delete(string name)
        {
        }
    }
}

/// <summary>
/// The system's store, plus memory for what it can't keep: a Linux desktop without a keyring still gets its key
/// used, just not past the end of the session.
/// </summary>
public sealed class SessionSecretStore(ISecretStore system) : ISecretStore
{
    private readonly Dictionary<string, string> _session = [];

    public string? Read(string name)
    {
        return _session.TryGetValue(name, out string? secret) ? secret : system.Read(name);
    }

    /// <summary>Saves the secret; false when it is kept only until the app closes.</summary>
    public bool Save(string name, string secret)
    {
        if (system.Save(name, secret))
        {
            _session.Remove(name);
            return true;
        }

        _session[name] = secret;
        return false;
    }

    public void Delete(string name)
    {
        _session.Remove(name);
        system.Delete(name);
    }

    /// <summary>The secret is kept only until the app closes, since the system could not take it.</summary>
    public bool IsKeptForSessionOnly(string name)
    {
        return _session.ContainsKey(name);
    }
}

/// <summary>Windows' Credential Manager, as generic credentials named "SprueGoblin/&lt;name&gt;".</summary>
[SupportedOSPlatform("windows")]
public sealed partial class WindowsCredentialStore : ISecretStore
{
    private const uint GenericCredential = 1;
    private const uint PersistLocalMachine = 2;

    public string? Read(string name)
    {
        unsafe
        {
            if (!CredRead(TargetName(name), GenericCredential, 0, out Credential* credential))
            {
                return null;
            }

            try
            {
                var blob = new ReadOnlySpan<byte>(credential->CredentialBlob, (int)credential->CredentialBlobSize);
                return Encoding.UTF8.GetString(blob);
            }
            finally
            {
                CredFree(credential);
            }
        }
    }

    public bool Save(string name, string secret)
    {
        byte[] blob = Encoding.UTF8.GetBytes(secret);
        try
        {
            unsafe
            {
                fixed (char* target = TargetName(name))
                fixed (char* userName = "SprueGoblin")
                fixed (byte* data = blob)
                {
                    var credential = new Credential
                    {
                        Type = GenericCredential,
                        TargetName = target,
                        CredentialBlobSize = (uint)blob.Length,
                        CredentialBlob = data,
                        Persist = PersistLocalMachine,
                        UserName = userName,
                    };
                    return CredWrite(&credential, 0);
                }
            }
        }
        finally
        {
            Array.Clear(blob);
        }
    }

    public void Delete(string name)
    {
        CredDelete(TargetName(name), GenericCredential, 0);
    }

    private static string TargetName(string name)
    {
        return "SprueGoblin/" + name;
    }

    // CREDENTIALW from wincred.h; FILETIME is two DWORDs.
    [StructLayout(LayoutKind.Sequential)]
    private unsafe struct Credential
    {
        public uint Flags;
        public uint Type;
        public char* TargetName;
        public char* Comment;
        public uint LastWrittenLow;
        public uint LastWrittenHigh;
        public uint CredentialBlobSize;
        public byte* CredentialBlob;
        public uint Persist;
        public uint AttributeCount;
        public void* Attributes;
        public char* TargetAlias;
        public char* UserName;
    }

    [LibraryImport("advapi32.dll", EntryPoint = "CredWriteW", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static unsafe partial bool CredWrite(Credential* credential, uint flags);

    [LibraryImport("advapi32.dll", EntryPoint = "CredReadW", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static unsafe partial bool CredRead(string targetName, uint type, uint flags, out Credential* credential);

    [LibraryImport("advapi32.dll", EntryPoint = "CredDeleteW", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CredDelete(string targetName, uint type, uint flags);

    [LibraryImport("advapi32.dll", EntryPoint = "CredFree")]
    private static unsafe partial void CredFree(void* buffer);
}

/// <summary>
/// The macOS login keychain, as generic passwords of the service "SprueGoblin". The older keychain functions are
/// used because they take plain strings; the newer ones need CoreFoundation dictionaries built by hand.
/// </summary>
[SupportedOSPlatform("macos")]
public sealed partial class MacKeychainStore : ISecretStore
{
    private const string Security = "/System/Library/Frameworks/Security.framework/Security";
    private const string CoreFoundation = "/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation";
    private static readonly byte[] s_service = Encoding.UTF8.GetBytes("SprueGoblin");

    public string? Read(string name)
    {
        try
        {
            unsafe
            {
                byte[] account = Encoding.UTF8.GetBytes(name);
                fixed (byte* service = s_service)
                fixed (byte* accountName = account)
                {
                    uint length;
                    void* data;
                    nint item;
                    int status = SecKeychainFindGenericPassword(
                        0, (uint)s_service.Length, service, (uint)account.Length, accountName, &length, &data, &item);
                    if (status != 0)
                    {
                        return null;
                    }

                    try
                    {
                        return Encoding.UTF8.GetString(new ReadOnlySpan<byte>(data, (int)length));
                    }
                    finally
                    {
                        SecKeychainItemFreeContent(0, data);
                        CFRelease(item);
                    }
                }
            }
        }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException)
        {
            return null;
        }
    }

    public bool Save(string name, string secret)
    {
        byte[] password = Encoding.UTF8.GetBytes(secret);
        try
        {
            unsafe
            {
                byte[] account = Encoding.UTF8.GetBytes(name);
                fixed (byte* service = s_service)
                fixed (byte* accountName = account)
                fixed (byte* passwordData = password)
                {
                    // An existing entry is changed rather than added twice, which the keychain refuses.
                    nint item = FindItem(service, accountName, account.Length);
                    if (item != 0)
                    {
                        try
                        {
                            return SecKeychainItemModifyAttributesAndData(item, 0, (uint)password.Length, passwordData) == 0;
                        }
                        finally
                        {
                            CFRelease(item);
                        }
                    }

                    return SecKeychainAddGenericPassword(
                        0, (uint)s_service.Length, service, (uint)account.Length, accountName, (uint)password.Length, passwordData, 0) == 0;
                }
            }
        }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException)
        {
            return false;
        }
        finally
        {
            Array.Clear(password);
        }
    }

    public void Delete(string name)
    {
        try
        {
            unsafe
            {
                byte[] account = Encoding.UTF8.GetBytes(name);
                fixed (byte* service = s_service)
                fixed (byte* accountName = account)
                {
                    nint item = FindItem(service, accountName, account.Length);
                    if (item != 0)
                    {
                        SecKeychainItemDelete(item);
                        CFRelease(item);
                    }
                }
            }
        }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException)
        {
            // Nothing could have been saved either.
        }
    }

    /// <summary>The entry, without reading its password; 0 when there is none. The caller releases it.</summary>
    private static unsafe nint FindItem(byte* service, byte* accountName, int accountLength)
    {
        nint item;
        int status = SecKeychainFindGenericPassword(0, (uint)s_service.Length, service, (uint)accountLength, accountName, null, null, &item);
        return status == 0 ? item : 0;
    }

    // Null for the password's length and data asks only for the entry.
    [LibraryImport(Security)]
    private static unsafe partial int SecKeychainFindGenericPassword(
        nint keychain, uint serviceNameLength, byte* serviceName, uint accountNameLength, byte* accountName,
        uint* passwordLength, void** passwordData, nint* item);

    [LibraryImport(Security)]
    private static unsafe partial int SecKeychainAddGenericPassword(
        nint keychain, uint serviceNameLength, byte* serviceName, uint accountNameLength, byte* accountName,
        uint passwordLength, byte* passwordData, nint item);

    [LibraryImport(Security)]
    private static unsafe partial int SecKeychainItemModifyAttributesAndData(nint item, nint attributes, uint length, byte* data);

    [LibraryImport(Security)]
    private static unsafe partial int SecKeychainItemFreeContent(nint attributes, void* data);

    [LibraryImport(Security)]
    private static partial int SecKeychainItemDelete(nint item);

    [LibraryImport(CoreFoundation)]
    private static partial void CFRelease(nint item);
}

/// <summary>
/// The Secret Service of a Linux desktop (GNOME Keyring, KWallet) through libsecret's secret-tool. The secret goes
/// through standard input, never the command line, which other users could read.
/// </summary>
public sealed class SecretToolStore : ISecretStore
{
    private static readonly TimeSpan s_timeout = TimeSpan.FromSeconds(30);

    public string? Read(string name)
    {
        (int exitCode, string output) = Run(["lookup", .. Attributes(name)], input: null);
        string secret = output.TrimEnd('\n', '\r');
        return exitCode == 0 && secret.Length > 0 ? secret : null;
    }

    public bool Save(string name, string secret)
    {
        return Run(["store", "--label", "SprueGoblin: " + name, .. Attributes(name)], secret).ExitCode == 0;
    }

    public void Delete(string name)
    {
        Run(["clear", .. Attributes(name)], input: null);
    }

    private static string[] Attributes(string name)
    {
        return ["application", "SprueGoblin", "name", name];
    }

    /// <summary>Runs secret-tool; exit code -1 when it isn't installed or doesn't finish in time.</summary>
    private static (int ExitCode, string Output) Run(IReadOnlyList<string> arguments, string? input)
    {
        var startInfo = new ProcessStartInfo("secret-tool")
        {
            UseShellExecute = false,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        foreach (string argument in arguments)
        {
            startInfo.ArgumentList.Add(argument);
        }

        try
        {
            using Process process = Process.Start(startInfo) ?? throw new InvalidOperationException("secret-tool did not start.");
            if (input is not null)
            {
                process.StandardInput.Write(input);
            }

            process.StandardInput.Close();
            Task<string> output = process.StandardOutput.ReadToEndAsync();
            _ = process.StandardError.ReadToEndAsync();
            if (!process.WaitForExit(s_timeout))
            {
                process.Kill();
                return (-1, "");
            }

            return (process.ExitCode, output.Result);
        }
        catch (Exception e) when (e is Win32Exception or InvalidOperationException or IOException)
        {
            return (-1, "");
        }
    }
}
