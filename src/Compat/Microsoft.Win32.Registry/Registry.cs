using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.AccessControl;
using System.Security.Principal;
using Microsoft.Win32.SafeHandles;
using SixSeven.Compat;

namespace Microsoft.Win32
{
    public enum RegistryHive { ClassesRoot = unchecked((int)0x80000000), CurrentUser, LocalMachine, Users, PerformanceData, CurrentConfig }
    public enum RegistryValueKind { String = 1, ExpandString = 2, Binary = 3, DWord = 4, MultiString = 7, QWord = 11, Unknown = 0, None = -1 }
    public enum RegistryKeyPermissionCheck { Default, ReadSubTree, ReadWriteSubTree }
    [Flags] public enum RegistryOptions { None, Volatile }
    [Flags] public enum RegistryValueOptions { None, DoNotExpandEnvironmentNames }
    public enum RegistryView { Default = 0, Registry64 = 256, Registry32 = 512 }

    public static class Registry
    {
        public static readonly RegistryKey CurrentUser = RegistryKey.OpenBaseKey(RegistryHive.CurrentUser, RegistryView.Default);
        public static readonly RegistryKey LocalMachine = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Default);
        public static readonly RegistryKey ClassesRoot = RegistryKey.OpenBaseKey(RegistryHive.ClassesRoot, RegistryView.Default);
        public static readonly RegistryKey Users = RegistryKey.OpenBaseKey(RegistryHive.Users, RegistryView.Default);
        public static readonly RegistryKey PerformanceData = RegistryKey.OpenBaseKey(RegistryHive.PerformanceData, RegistryView.Default);
        public static readonly RegistryKey CurrentConfig = RegistryKey.OpenBaseKey(RegistryHive.CurrentConfig, RegistryView.Default);

        private static RegistryKey Split(string keyName, out string rest)
        {
            ArgumentNullException.ThrowIfNull(keyName);
            var at = keyName.IndexOf('\\');
            rest = at < 0 ? "" : keyName[(at + 1)..];
            return (at < 0 ? keyName : keyName[..at]).ToUpperInvariant() switch
            {
                "HKEY_CURRENT_USER" => CurrentUser, "HKEY_LOCAL_MACHINE" => LocalMachine, "HKEY_CLASSES_ROOT" => ClassesRoot,
                "HKEY_USERS" => Users, "HKEY_PERFORMANCE_DATA" => PerformanceData, "HKEY_CURRENT_CONFIG" => CurrentConfig,
                _ => throw new ArgumentException("Registry key name must start with a valid base key name.", nameof(keyName)),
            };
        }

        public static object? GetValue(string keyName, string? valueName, object? defaultValue)
        {
            using var k = Split(keyName, out var rest).OpenSubKey(rest);
            return k?.GetValue(valueName, defaultValue);
        }

        public static void SetValue(string keyName, string? valueName, object value) => SetValue(keyName, valueName, value, RegistryValueKind.Unknown);
        public static void SetValue(string keyName, string? valueName, object value, RegistryValueKind valueKind)
        {
            using var k = Split(keyName, out var rest).CreateSubKey(rest);
            k.SetValue(valueName, value, valueKind);
        }
    }

    public sealed class RegistryKey : MarshalByRefObject, IDisposable
    {
        private readonly Node _node;
        private readonly bool _isHive, _isWritable;
        private bool _isClosed;

        private RegistryKey(Node node, string name, RegistryView view, bool isWritable, bool isHive = false) => (_node, Name, View, _isWritable, _isHive) = (node, name, view, isWritable, isHive);

        public string Name { get; }
        public RegistryView View { get; }
        public override string ToString() => Name;

        /// <summary>Something is done with the key, and nobody else is at it meanwhile.</summary>
        private T Do<T>(Func<Node, T> what, bool changes = false)
        {
            ObjectDisposedException.ThrowIf(_isClosed, this);
            if (changes && !_isWritable) throw new UnauthorizedAccessException("Cannot write to the registry key.");
            lock (Store.Lock)
            {
                if (_node.IsDeleted) throw new IOException("Illegal operation attempted on a registry key that has been marked for deletion.");
                var result = what(_node);
                if (changes && !_node.IsVolatile) Store.Save();
                return result;
            }
        }

        private static string Clean(string subkey)
        {
            ArgumentNullException.ThrowIfNull(subkey);
            var parts = subkey.Split('\\', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Any(p => p.Length > 255)) throw new ArgumentException("Registry key names should not be greater than 255 characters.", nameof(subkey));
            return string.Join('\\', parts);
        }

        private string Under(string subkey) => subkey.Length == 0 ? Name : Name + "\\" + subkey;

        // ------------------------------------------------------------ keys

        public static RegistryKey OpenBaseKey(RegistryHive hKey, RegistryView view)
        {
            var name = hKey switch
            {
                RegistryHive.ClassesRoot => "HKEY_CLASSES_ROOT", RegistryHive.CurrentUser => "HKEY_CURRENT_USER", RegistryHive.LocalMachine => "HKEY_LOCAL_MACHINE",
                RegistryHive.Users => "HKEY_USERS", RegistryHive.PerformanceData => "HKEY_PERFORMANCE_DATA", RegistryHive.CurrentConfig => "HKEY_CURRENT_CONFIG",
                _ => throw new ArgumentException("Registry HKEY was out of the legal range.", nameof(hKey)),
            };
            lock (Store.Lock) return new(Store.Hive(name), name, view, true, true);
        }

        public static RegistryKey OpenRemoteBaseKey(RegistryHive hKey, string machineName) => OpenRemoteBaseKey(hKey, machineName, RegistryView.Default);
        public static RegistryKey OpenRemoteBaseKey(RegistryHive hKey, string machineName, RegistryView view) =>
            machineName.Length == 0 ? OpenBaseKey(hKey, view) : throw new IOException("The network path was not found.");

        public RegistryKey? OpenSubKey(string name) => OpenSubKey(name, false);
        public RegistryKey? OpenSubKey(string name, bool writable)
        {
            name = Clean(name);
            return Do(n => n.Find(name)) is { } k ? new(k, Under(name), View, writable) : null;
        }
        public RegistryKey? OpenSubKey(string name, RegistryKeyPermissionCheck permissionCheck) => OpenSubKey(name, IsWritable(permissionCheck));
        public RegistryKey? OpenSubKey(string name, RegistryRights rights) => OpenSubKey(name, (rights & (RegistryRights.SetValue | RegistryRights.CreateSubKey)) != 0);
        public RegistryKey? OpenSubKey(string name, RegistryKeyPermissionCheck permissionCheck, RegistryRights rights) => OpenSubKey(name, rights);
        private bool IsWritable(RegistryKeyPermissionCheck check) => check == RegistryKeyPermissionCheck.Default ? _isWritable : check == RegistryKeyPermissionCheck.ReadWriteSubTree;

        public RegistryKey CreateSubKey(string subkey) => CreateSubKey(subkey, _isWritable);
        public RegistryKey CreateSubKey(string subkey, bool writable) => CreateSubKey(subkey, writable, RegistryOptions.None);
        public RegistryKey CreateSubKey(string subkey, bool writable, RegistryOptions options)
        {
            subkey = Clean(subkey);
            // One that is there already is only opened, whatever the rights are.
            if (Do(n => n.Find(subkey)) is { } there) return new(there, Under(subkey), View, writable);
            return new(Do(n => n.Make(subkey, n.IsVolatile || options.HasFlag(RegistryOptions.Volatile)), true), Under(subkey), View, writable);
        }
        public RegistryKey CreateSubKey(string subkey, RegistryKeyPermissionCheck permissionCheck) => CreateSubKey(subkey, IsWritable(permissionCheck));
        public RegistryKey CreateSubKey(string subkey, RegistryKeyPermissionCheck permissionCheck, RegistryOptions options) => CreateSubKey(subkey, IsWritable(permissionCheck), options);
        public RegistryKey CreateSubKey(string subkey, RegistryKeyPermissionCheck permissionCheck, RegistrySecurity? registrySecurity) => CreateSubKey(subkey, IsWritable(permissionCheck));
        public RegistryKey CreateSubKey(string subkey, RegistryKeyPermissionCheck permissionCheck, RegistryOptions registryOptions, RegistrySecurity? registrySecurity) => CreateSubKey(subkey, IsWritable(permissionCheck), registryOptions);

        public void DeleteSubKey(string subkey) => DeleteSubKey(subkey, true);
        public void DeleteSubKey(string subkey, bool throwOnMissingSubKey) => Delete(subkey, throwOnMissingSubKey, false);
        public void DeleteSubKeyTree(string subkey) => DeleteSubKeyTree(subkey, true);
        public void DeleteSubKeyTree(string subkey, bool throwOnMissingSubKey) => Delete(subkey, throwOnMissingSubKey, true);

        private void Delete(string subkey, bool isWanted, bool withAll)
        {
            subkey = Clean(subkey);
            if (subkey.Length == 0) throw new ArgumentException("Cannot delete a registry hive's subtree.", nameof(subkey));
            Do(n =>
            {
                var at = subkey.LastIndexOf('\\');
                var parent = at < 0 ? n : n.Find(subkey[..at]);
                if (parent == null || !parent.Keys.TryGetValue(subkey[(at + 1)..], out var k))
                    return isWanted ? throw new ArgumentException("Cannot delete a subkey tree because the subkey does not exist.") : false;
                if (!withAll && k.Keys.Count > 0) throw new InvalidOperationException("Registry key has subkeys and recursive removes are not supported by this method.");
                Forget(k);
                return parent.Keys.Remove(subkey[(at + 1)..]);
            }, true);
            static void Forget(Node n) { n.IsDeleted = true; foreach (var k in n.Keys.Values) Forget(k); }
        }

        public int SubKeyCount => Do(n => n.Keys.Count);
        public string[] GetSubKeyNames() => Do(n => n.Keys.Keys.ToArray());

        // ------------------------------------------------------------ values

        public int ValueCount => Do(n => n.Values.Count);
        public string[] GetValueNames() => Do(n => n.Values.Keys.ToArray());
        public object? GetValue(string? name) => GetValue(name, null);
        public object? GetValue(string? name, object? defaultValue) => GetValue(name, defaultValue, RegistryValueOptions.None);
        public object? GetValue(string? name, object? defaultValue, RegistryValueOptions options) => Do(n => !n.Values.TryGetValue(name ?? "", out var v) ? defaultValue : v switch
        {
            (RegistryValueKind.ExpandString, string s) when !options.HasFlag(RegistryValueOptions.DoNotExpandEnvironmentNames) => Environment.ExpandEnvironmentVariables(s),
            // What the caller does with it stays with the caller.
            (_, Array a) => a.Clone(),
            _ => v.Value,
        });

        public RegistryValueKind GetValueKind(string? name) => Do(n => n.Values.TryGetValue(name ?? "", out var v) ? v.Kind : throw new IOException("The specified registry key does not exist."));

        public void SetValue(string? name, object value) => SetValue(name, value, RegistryValueKind.Unknown);
        public void SetValue(string? name, object value, RegistryValueKind valueKind)
        {
            ArgumentNullException.ThrowIfNull(value);
            if (name is { Length: > 16383 }) throw new ArgumentException("Registry value names should not be greater than 16,383 characters.", nameof(name));
            if (!Enum.IsDefined(valueKind)) throw new ArgumentException("The specified RegistryValueKind is an invalid value.", nameof(valueKind));
            if (valueKind == RegistryValueKind.Unknown) valueKind = value switch
            {
                int => RegistryValueKind.DWord,
                byte[] => RegistryValueKind.Binary,
                string[] => RegistryValueKind.MultiString,
                Array => throw new ArgumentException($"RegistryKey.SetValue does not support arrays of type '{value.GetType().Name}'. Only Byte[] and String[] are supported."),
                _ => RegistryValueKind.String,
            };
            object kept;
            try
            {
                kept = valueKind switch
                {
                    RegistryValueKind.DWord => Convert.ToInt32(value, CultureInfo.InvariantCulture),
                    RegistryValueKind.QWord => Convert.ToInt64(value, CultureInfo.InvariantCulture),
                    RegistryValueKind.String or RegistryValueKind.ExpandString => value.ToString() ?? "",
                    RegistryValueKind.MultiString => ((string[])value).Contains(null) ? throw new ArgumentException("RegistryKey.SetValue does not allow a String[] that contains a null String reference.") : ((string[])value).Clone(),
                    _ => ((byte[])value).Clone(),
                };
            }
            catch (Exception e) when (e is OverflowException or InvalidOperationException or FormatException or InvalidCastException)
            {
                throw new ArgumentException("The type of the value object did not match the specified RegistryValueKind or the object could not be properly converted.", e);
            }
            Do(n => { n.Values[name ?? ""] = (valueKind, kept); return true; }, true);
        }

        public void DeleteValue(string name) => DeleteValue(name, true);
        public void DeleteValue(string name, bool throwOnMissingValue) => Do(n => n.Values.Remove(name ?? "") || !throwOnMissingValue ? true : throw new ArgumentException("No value exists with that name."), true);

        // ------------------------------------------------------------ the rest

        // Everything is written already.
        public void Flush() { }
        // The great ones stay open for all.
        public void Close() => _isClosed = !_isHive;
        public void Dispose() => Close();

        public SafeRegistryHandle Handle => throw new PlatformNotSupportedException("A registry key has a handle on Windows only.");
        public static RegistryKey FromHandle(SafeRegistryHandle handle) => FromHandle(handle, RegistryView.Default);
        public static RegistryKey FromHandle(SafeRegistryHandle handle, RegistryView view) => throw new PlatformNotSupportedException("A registry key has a handle on Windows only.");
        public RegistrySecurity GetAccessControl() => new();
        public RegistrySecurity GetAccessControl(AccessControlSections includeSections) => new();
        public void SetAccessControl(RegistrySecurity registrySecurity) => throw new PlatformNotSupportedException("The rights to registry keys are there on Windows only.");
    }
}

namespace Microsoft.Win32.SafeHandles
{
    public sealed class SafeRegistryHandle : SafeHandleZeroOrMinusOneIsInvalid
    {
        public SafeRegistryHandle() : base(false) { }
        public SafeRegistryHandle(IntPtr preexistingHandle, bool ownsHandle) : base(false) => SetHandle(preexistingHandle);
        protected override bool ReleaseHandle() => true;
    }
}

// Only for the names: .NET has no rights of the Windows kind elsewhere, and refuses to make them.
namespace System.Security.AccessControl
{
    [Flags]
    public enum RegistryRights
    {
        QueryValues = 1, SetValue = 2, CreateSubKey = 4, EnumerateSubKeys = 8, Notify = 16, CreateLink = 32, ReadKey = 0x20019, ExecuteKey = ReadKey, WriteKey = 0x20006,
        Delete = 0x10000, ReadPermissions = 0x20000, ChangePermissions = 0x40000, TakeOwnership = 0x80000, FullControl = 0xF003F,
    }

    public sealed class RegistryAccessRule(IdentityReference identity, RegistryRights registryRights, InheritanceFlags inheritanceFlags, PropagationFlags propagationFlags, AccessControlType type)
        : AccessRule(identity, (int)registryRights, false, inheritanceFlags, propagationFlags, type)
    {
        public RegistryAccessRule(IdentityReference identity, RegistryRights registryRights, AccessControlType type) : this(identity, registryRights, InheritanceFlags.None, PropagationFlags.None, type) { }
        public RegistryAccessRule(string identity, RegistryRights registryRights, AccessControlType type) : this(new NTAccount(identity), registryRights, type) { }
        public RegistryAccessRule(string identity, RegistryRights registryRights, InheritanceFlags inheritanceFlags, PropagationFlags propagationFlags, AccessControlType type) : this(new NTAccount(identity), registryRights, inheritanceFlags, propagationFlags, type) { }
        public RegistryRights RegistryRights => (RegistryRights)AccessMask;
    }

    public sealed class RegistryAuditRule(IdentityReference identity, RegistryRights registryRights, InheritanceFlags inheritanceFlags, PropagationFlags propagationFlags, AuditFlags flags)
        : AuditRule(identity, (int)registryRights, false, inheritanceFlags, propagationFlags, flags)
    {
        public RegistryAuditRule(string identity, RegistryRights registryRights, InheritanceFlags inheritanceFlags, PropagationFlags propagationFlags, AuditFlags flags) : this(new NTAccount(identity), registryRights, inheritanceFlags, propagationFlags, flags) { }
        public RegistryRights RegistryRights => (RegistryRights)AccessMask;
    }

    public sealed class RegistrySecurity() : NativeObjectSecurity(true, ResourceType.RegistryKey)
    {
        public override Type AccessRightType => typeof(RegistryRights);
        public override Type AccessRuleType => typeof(RegistryAccessRule);
        public override Type AuditRuleType => typeof(RegistryAuditRule);
        public override AccessRule AccessRuleFactory(IdentityReference identityReference, int accessMask, bool isInherited, InheritanceFlags inheritanceFlags, PropagationFlags propagationFlags, AccessControlType type) => new RegistryAccessRule(identityReference, (RegistryRights)accessMask, inheritanceFlags, propagationFlags, type);
        public override AuditRule AuditRuleFactory(IdentityReference identityReference, int accessMask, bool isInherited, InheritanceFlags inheritanceFlags, PropagationFlags propagationFlags, AuditFlags flags) => new RegistryAuditRule(identityReference, (RegistryRights)accessMask, inheritanceFlags, propagationFlags, flags);
        public void AddAccessRule(RegistryAccessRule rule) => base.AddAccessRule(rule);
        public void SetAccessRule(RegistryAccessRule rule) => base.SetAccessRule(rule);
        public void ResetAccessRule(RegistryAccessRule rule) => base.ResetAccessRule(rule);
        public bool RemoveAccessRule(RegistryAccessRule rule) => base.RemoveAccessRule(rule);
        public void AddAuditRule(RegistryAuditRule rule) => base.AddAuditRule(rule);
    }
}
