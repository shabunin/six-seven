using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace SixSeven.Core;

/// <summary>Where passwords are kept. Only the user who has put them there gets them back.</summary>
public interface IPasswordVault
{
    /// <summary>What the user calls this place.</summary>
    string Name { get; }
    bool IsAvailable { get; }
    /// <returns>Null when there is none.</returns>
    /// <exception cref="IOException">Whether there is one cannot be told: the place is locked, or it does not answer.</exception>
    string? Read(string key);
    /// <param name="label">What the user sees when he looks into the place himself.</param>
    /// <exception cref="IOException">The system does not want to keep it.</exception>
    void Write(string key, string label, string password);
    /// <exception cref="IOException">It may still be there.</exception>
    void Delete(string key);
}

/// <summary>
/// The place that the system has for passwords: the Credential Manager of Windows, the keychain of macOS, and the
/// keyring of the desktop on Linux, for which the program secret-tool has to be there. We never write one into a file.
/// </summary>
public static partial class PasswordVault
{
    private const string Service = "SixSeven";

    public static IPasswordVault System { get; } = OperatingSystem.IsWindows() ? new WindowsVault() : OperatingSystem.IsMacOS() ? new MacVault() : new LinuxVault();

    // ------------------------------------------------------------ Windows

    private sealed unsafe class WindowsVault : IPasswordVault
    {
        private const uint Generic = 1, ThisComputer = 2;
        private const int NotFound = 1168, NotLoggedOn = 1312;

        public string Name => "Windows Credential Manager";
        public bool IsAvailable { get; } = Native.CredRead(Target("?"), Generic, 0, out _) || Marshal.GetLastPInvokeError() != NotLoggedOn;
        private static string Target(string key) => $"{Service}:{key}";
        private static IOException Refusal(int error) => new(error == NotLoggedOn
            ? "Windows gives passwords only to somebody who has signed in at the computer itself, and not over ssh."
            : new Win32Exception(error).Message);

        public string? Read(string key)
        {
            if (!Native.CredRead(Target(key), Generic, 0, out var found)) return Marshal.GetLastPInvokeError() is var error and not NotFound ? throw Refusal(error) : null;
            try { return Encoding.Unicode.GetString(found->Blob, (int)found->BlobSize); }
            finally { Native.CredFree(found); }
        }

        public void Write(string key, string label, string password)
        {
            var secret = Encoding.Unicode.GetBytes(password);
            try
            {
                fixed (char* target = Target(key), comment = label, user = Environment.UserName)
                fixed (byte* blob = secret)
                {
                    var c = new Credential { Type = Generic, TargetName = target, Comment = comment, UserName = user, Blob = blob, BlobSize = (uint)secret.Length, Persist = ThisComputer };
                    if (!Native.CredWrite(&c, 0)) throw Refusal(Marshal.GetLastPInvokeError());
                }
            }
            finally { Array.Clear(secret); }
        }

        public void Delete(string key)
        {
            if (!Native.CredDelete(Target(key), Generic, 0) && Marshal.GetLastPInvokeError() is var error and not NotFound) throw Refusal(error);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    internal unsafe struct Credential
    {
        public uint Flags, Type;
        public char* TargetName, Comment;
        public long LastWritten;
        public uint BlobSize;
        public byte* Blob;
        public uint Persist, AttributeCount;
        public void* Attributes;
        public char* TargetAlias, UserName;
    }

    // ------------------------------------------------------------ macOS

    private sealed unsafe class MacVault : IPasswordVault
    {
        private static readonly byte[] Us = Encoding.UTF8.GetBytes(Service);
        private const int NotFound = -25300, MayNotAsk = -25308, Cancelled = -128, NotAllowed = -25293;

        private static IOException Refusal(int state) => new(state switch
        {
            MayNotAsk => "The keychain is locked, and macOS cannot ask for its password here. That is so over ssh.",
            Cancelled or NotAllowed => "The keychain was not opened.",
            _ => $"The keychain does not answer: error {state}.",
        });

        public string Name => "macOS Keychain";
        public bool IsAvailable => true;

        private static nint Find(string key, out string? password, bool isRead)
        {
            var account = Encoding.UTF8.GetBytes(key);
            password = null;
            uint length = 0;
            void* data = null;
            nint item;
            int state;
            fixed (byte* service = Us, name = account) state = Native.SecKeychainFindGenericPassword(0, (uint)Us.Length, service, (uint)account.Length, name, isRead ? &length : null, isRead ? &data : null, &item);
            if (state != 0) return state == NotFound ? 0 : throw Refusal(state);
            if (!isRead) return item;
            password = Encoding.UTF8.GetString((byte*)data, (int)length);
            _ = Native.SecKeychainItemFreeContent(0, data);
            return item;
        }

        public string? Read(string key)
        {
            var item = Find(key, out var password, true);
            if (item != 0) Native.CFRelease(item);
            return password;
        }

        public void Write(string key, string label, string password)
        {
            Delete(key);
            var (account, secret) = (Encoding.UTF8.GetBytes(key), Encoding.UTF8.GetBytes(password));
            int state;
            fixed (byte* service = Us, name = account, data = secret) state = Native.SecKeychainAddGenericPassword(0, (uint)Us.Length, service, (uint)account.Length, name, (uint)secret.Length, data, null);
            Array.Clear(secret);
            if (state != 0) throw Refusal(state);
        }

        public void Delete(string key)
        {
            var item = Find(key, out _, false);
            if (item == 0) return;
            var state = Native.SecKeychainItemDelete(item);
            Native.CFRelease(item);
            if (state != 0) throw Refusal(state);
        }
    }

    // ------------------------------------------------------------ Linux

    private sealed class LinuxVault : IPasswordVault
    {
        private const string Tool = "secret-tool";

        public string Name => "the keyring of the desktop";
        public bool IsAvailable { get; } = (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator).Any(p => p.Length > 0 && File.Exists(Path.Combine(p, Tool)));

        // The password goes through a pipe, so that no list of programs shows it.
        private static (int Code, string Text) Run(string? input, params string[] arguments)
        {
            var start = new ProcessStartInfo(Tool) { RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
            foreach (var a in arguments) start.ArgumentList.Add(a);
            try
            {
                using var p = Process.Start(start)!;
                var (text, error) = (p.StandardOutput.ReadToEndAsync(), p.StandardError.ReadToEndAsync());
                p.StandardInput.Write(input ?? "");
                p.StandardInput.Close();
                // The desktop may ask the user to open the keyring first.
                if (!p.WaitForExit(120_000)) { p.Kill(); return (-1, "The keyring has not answered."); }
                return p.ExitCode == 0 ? (0, text.Result) : (p.ExitCode, error.Result.Trim());
            }
            catch (Win32Exception e) { return (-1, e.Message); }
        }

        /// <summary>The tool says nothing when there is no password, and nothing either when the keyring is locked and nobody opens it.</summary>
        private static IOException? Refusal(string key, string why) =>
            why.Length > 0 ? new($"The keyring does not answer: {(why.StartsWith(Tool + ": ", StringComparison.Ordinal) ? why[(Tool.Length + 2)..] : why)}")
            : Run(null, "search", "--all", "application", Service, "key", key) is (0, { Length: > 0 }) ? new("The keyring is locked.") : null;

        public string? Read(string key) => Run(null, "lookup", "application", Service, "key", key) switch
        {
            (0, var found) => found.Length > 0 ? found : null,
            (_, var why) => Refusal(key, why) is { } refusal ? throw refusal : null,
        };

        public void Write(string key, string label, string password)
        {
            if (Run(password, "store", $"--label={label}", "application", Service, "key", key) is (not 0, var why)) throw Refusal(key, why) ?? new("The keyring has not taken the password.");
        }

        public void Delete(string key)
        {
            if (Run(null, "clear", "application", Service, "key", key) is (not 0, var why) && Refusal(key, why) is { } refusal) throw refusal;
        }
    }

    private static unsafe partial class Native
    {
        private const string Security = "/System/Library/Frameworks/Security.framework/Security";

        [LibraryImport("advapi32", EntryPoint = "CredReadW", StringMarshalling = StringMarshalling.Utf16, SetLastError = true)][return: MarshalAs(UnmanagedType.Bool)] internal static partial bool CredRead(string target, uint type, uint flags, out Credential* found);
        [LibraryImport("advapi32", EntryPoint = "CredWriteW", SetLastError = true)][return: MarshalAs(UnmanagedType.Bool)] internal static partial bool CredWrite(Credential* credential, uint flags);
        [LibraryImport("advapi32", EntryPoint = "CredDeleteW", StringMarshalling = StringMarshalling.Utf16, SetLastError = true)][return: MarshalAs(UnmanagedType.Bool)] internal static partial bool CredDelete(string target, uint type, uint flags);
        [LibraryImport("advapi32")] internal static partial void CredFree(Credential* buffer);

        [LibraryImport(Security)] internal static partial int SecKeychainAddGenericPassword(nint keychain, uint serviceLength, byte* service, uint accountLength, byte* account, uint passwordLength, byte* password, nint* item);
        [LibraryImport(Security)] internal static partial int SecKeychainFindGenericPassword(nint keychain, uint serviceLength, byte* service, uint accountLength, byte* account, uint* passwordLength, void** password, nint* item);
        [LibraryImport(Security)] internal static partial int SecKeychainItemFreeContent(nint attributes, void* data);
        [LibraryImport(Security)] internal static partial int SecKeychainItemDelete(nint item);
        [LibraryImport("/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation")] internal static partial void CFRelease(nint o);
    }
}
