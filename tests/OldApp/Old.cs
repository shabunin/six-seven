using System;
using System.CodeDom.Compiler;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Runtime.Remoting.Messaging;
using System.Runtime.Serialization.Formatters.Binary;
using System.Security.Permissions;
using System.Text;
using System.Threading;
using System.Web;
using Microsoft.CSharp;

namespace OldApp
{
    public sealed class PanelSettings : System.Configuration.ApplicationSettingsBase
    {
        [System.Configuration.UserScopedSetting, System.Configuration.DefaultSettingValue("default")]
        public string Language
        {
            get => (string)this[nameof(Language)];
            set => this[nameof(Language)] = value;
        }

        public static string RoundTrip(string put)
        {
            var profile = (PanelSettings)Synchronized(new PanelSettings());
            if (put != null) { profile.Language = put; profile.Save(); }
            return ((PanelSettings)Synchronized(new PanelSettings())).Language;
        }
    }

    [Serializable]
    public class Kept { public string Name; public DateTime Time; }

    /// <summary>What .NET has dropped or does in another way, as code for .NET Framework calls it. Each says what it has got.</summary>
    public static class Old
    {
        public static string Deployment() => AppDomain.CurrentDomain.ActivationContext?.Identity.CodeBase ?? "local";

        public static string Calls()
        {
            CallContext.LogicalSetData("a", 5);
            CallContext.SetData("b", "here");
            object there = null, notThere = "";
            var t = new Thread(() => { there = CallContext.LogicalGetData("a"); notThere = CallContext.GetData("b"); });
            t.Start();
            t.Join();
            return there + " " + CallContext.GetData("b") + " " + (notThere == null);
        }

        public static string Rights()
        {
            var folder = Path.GetTempPath();
            return (Directory.GetAccessControl(folder) != null) + " " + Directory.Exists(folder) + " " + (File.GetLastWriteTime(folder) > new DateTime(2000, 1, 1));
        }

        public static string Processes()
        {
            var p = Process.GetCurrentProcess();
            var same = Process.GetProcesses().Where(x => x.Id == p.Id).ToList();
            return same.Count + " " + (Process.GetProcessById(p.Id).ProcessName == p.ProcessName) + " " + (same[0] is Process);
        }

        /// <summary>The name of a page or of a document: the system opens it with what belongs to it.</summary>
        public static string Show(string what)
        {
            using (var p = Process.Start(what)) return p == null ? "nothing" : "a program";
        }

        /// <summary>The name of a program, with its output to read: that is no case for the system.</summary>
        public static string Program(string file)
        {
            using (var p = Process.Start(new ProcessStartInfo(file, "--version") { UseShellExecute = false, RedirectStandardOutput = true }))
            {
                var text = p.StandardOutput.ReadToEnd();
                p.WaitForExit();
                return p.ExitCode + " " + (text.Length > 0);
            }
        }

        public static string Binary()
        {
            var m = new MemoryStream();
            new BinaryFormatter().Serialize(m, new Kept { Name = "a", Time = new DateTime(2026, 1, 2) });
            m.Position = 0;
            var k = (Kept)new BinaryFormatter().Deserialize(m);
            return k.Name + " " + k.Time.Day;
        }

        public static string Web()
        {
            try { throw new HttpException(404, "not there"); }
            catch (HttpException e) { return e.GetHttpCode() + " " + e.Message + " " + HttpUtility.UrlEncode("a b"); }
        }

        public static string Compile()
        {
            var o = new CompilerParameters { GenerateInMemory = true };
            o.ReferencedAssemblies.Add("System.dll");
            o.ReferencedAssemblies.Add(typeof(Old).Assembly.Location);
            var good = new CSharpCodeProvider().CompileAssemblyFromSource(o, "public class A { public static string B() { return new OldApp.Kept { Name = \"made\" }.Name; } }");
            var bad = new CSharpCodeProvider().CompileAssemblyFromSource(o, "public class A {\n int B() { return nothing; } }");
            return good.Errors.HasErrors + " " + good.CompiledAssembly.GetType("A").GetMethod("B").Invoke(null, null) + " " + bad.Errors[0].ErrorNumber + " " + bad.Errors[0].Line;
        }

        public static string Permission()
        {
            new ReflectionPermission(ReflectionPermissionFlag.MemberAccess).Demand();
            return "granted";
        }

        public static string Codepage()
        {
            return Encoding.GetEncoding(1252).GetBytes("€")[0] + " " + Encoding.GetEncoding("iso-8859-15").GetBytes("€")[0];
        }

        /// <summary>A library that the app has already, by the name of its file, and a thread for windows.</summary>
        public static string Loads()
        {
            var a = typeof(Old).Assembly;
            var t = new Thread(() => { });
            t.SetApartmentState(ApartmentState.STA);
            t.Start();
            t.Join();
            return (Assembly.LoadFrom(a.Location) == a) + " " + (AppDomain.CurrentDomain.Load(a.FullName) == a);
        }

        [System.Runtime.InteropServices.DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool VirtualProtect(IntPtr address, UIntPtr size, uint protection, out uint old);

        /// <summary>Where the library is in memory. A byte of it is written there, the same as before.</summary>
        public static string Image()
        {
            var image = System.Runtime.InteropServices.Marshal.GetHINSTANCE(typeof(Old).Module);
            if (image == (IntPtr)(-1)) return "none";
            var said = (char)System.Runtime.InteropServices.Marshal.ReadByte(image) + "" + (char)System.Runtime.InteropServices.Marshal.ReadByte(image, 1);
            var at = image + 0x40;
            uint old;
            var open = VirtualProtect(at, (UIntPtr)1, 0x04, out old);
            System.Runtime.InteropServices.Marshal.WriteByte(at, System.Runtime.InteropServices.Marshal.ReadByte(at));
            return said + " " + open + " " + VirtualProtect(at, (UIntPtr)1, old, out old);
        }

        [System.Runtime.InteropServices.DllImport("kernel32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode, SetLastError = true)]
        private static extern int GetModuleFileName(IntPtr module, StringBuilder name, int size);

        /// <summary>Folders of all users, where apps keep catalogs; and the file of the program, as an app asks Windows for it.</summary>
        public static string Folders()
        {
            var all = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);
            var name = new StringBuilder(1024);
            var n = GetModuleFileName(IntPtr.Zero, name, name.Capacity);
            return all + " " + Directory.Exists(all) + " " + (n == name.Length && File.Exists(name.ToString()));
        }

        [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential, Pack = 4)]
        private struct FileInformation
        {
            public int Attributes;
            public long Created, Accessed, Written;
            public int Volume, SizeHigh, SizeLow, Links, IndexHigh, IndexLow;
        }

        [System.Runtime.InteropServices.DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool GetFileInformationByHandle(Microsoft.Win32.SafeHandles.SafeFileHandle file, out FileInformation information);

        /// <summary>What Windows says about an open file: how big, how many names, which file it is, when it was written.</summary>
        public static string Information()
        {
            var path = Path.GetTempFileName();
            try
            {
                FileInformation a, b;
                bool ok;
                using (var f = new FileStream(path, FileMode.Create, FileAccess.ReadWrite, FileShare.ReadWrite))
                {
                    f.Write(new byte[10], 0, 10);
                    f.Flush();
                    ok = GetFileInformationByHandle(f.SafeFileHandle, out a);
                    using (var g = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite)) ok &= GetFileInformationByHandle(g.SafeFileHandle, out b);
                }
                var written = DateTime.FromFileTimeUtc(a.Written);
                return ok + " " + ((long)a.SizeHigh << 32 | (uint)a.SizeLow) + " " + a.Links + " " + (a.IndexLow == b.IndexLow && a.IndexHigh == b.IndexHigh && a.Volume == b.Volume)
                    + " " + (Math.Abs((written - File.GetLastWriteTimeUtc(path)).TotalSeconds) < 2) + " " + ((a.Attributes & 0x10) == 0);
            }
            finally { File.Delete(path); }
        }

        private sealed class Bits : MemoryStream
        {
            public Bits(byte[] b) : base(b) { }
            public override int Read(byte[] buffer, int offset, int count) { return base.Read(buffer, offset, Math.Min(count, 1000)); }
        }

        /// <summary>Settings that were kept encrypted, read back at once as old code does.</summary>
        public static string Decrypted()
        {
            var text = new byte[100000];
            for (var i = 0; i < text.Length; i++) text[i] = (byte)('a' + i % 26);
            using (var aes = System.Security.Cryptography.Aes.Create())
            {
                var kept = new MemoryStream();
                using (var c = new System.Security.Cryptography.CryptoStream(kept, aes.CreateEncryptor(), System.Security.Cryptography.CryptoStreamMode.Write)) c.Write(text, 0, text.Length);
                var back = new byte[text.Length + 100];
                // Under it, a stream that gives little at a time, as one of the network does.
                Stream s = new System.Security.Cryptography.CryptoStream(new Bits(kept.ToArray()), aes.CreateDecryptor(), System.Security.Cryptography.CryptoStreamMode.Read);
                var n = s.Read(back, 0, back.Length);
                var packed = new MemoryStream();
                using (var z = new System.IO.Compression.GZipStream(packed, System.IO.Compression.CompressionMode.Compress)) z.Write(text, 0, text.Length);
                var m = new System.IO.Compression.GZipStream(new Bits(packed.ToArray()), System.IO.Compression.CompressionMode.Decompress).Read(back, 0, back.Length);
                return n + " " + m;
            }
        }

        /// <summary>The algorithms that it takes when nobody says which one. The sums are examples of the standards: FIPS 180 has "abc", RFC 2202 the key "Jefe".</summary>
        public static string Algorithms()
        {
            string Begin(byte[] sum) => BitConverter.ToString(sum).Replace("-", "").ToLowerInvariant().Substring(0, 8);
            var text = Encoding.ASCII.GetBytes("what do ya want for nothing?");
            using (var hash = System.Security.Cryptography.HashAlgorithm.Create())
            using (var keyed = System.Security.Cryptography.KeyedHashAlgorithm.Create())
            using (var hmac = System.Security.Cryptography.HMAC.Create())
            using (var symmetric = System.Security.Cryptography.SymmetricAlgorithm.Create())
            using (var asymmetric = System.Security.Cryptography.AsymmetricAlgorithm.Create())
            {
                keyed.Key = hmac.Key = Encoding.ASCII.GetBytes("Jefe");
                return Begin(hash.ComputeHash(Encoding.ASCII.GetBytes("abc"))) + " " + Begin(keyed.ComputeHash(text)) + " " + Begin(hmac.ComputeHash(text))
                    + " " + symmetric.GetType().Name + " " + symmetric.KeySize + " " + symmetric.BlockSize + " " + asymmetric.GetType().Name;
            }
        }

        /// <summary>How a logging library keeps more programs from writing into one file at once.</summary>
        public static string Shared()
        {
            var rights = new System.Security.AccessControl.MutexSecurity();
            bool made, again;
            using (var first = new System.Threading.Mutex(false, "six-old-" + Guid.NewGuid().ToString("N"), out made, rights))
            using (new System.Threading.Mutex(false, "six-old-other" + Guid.NewGuid().ToString("N"), out again, rights))
            {
                first.WaitOne();
                first.ReleaseMutex();
                return made + " " + again;
            }
        }

        /// <summary>How a logging library turns text into a value of a property.</summary>
        public static string Operators()
        {
            var m = typeof(string).GetMethod("op_Implicit", BindingFlags.Public | BindingFlags.Static, null, new[] { typeof(string) }, null);
            return (m == null ? "none" : m.Invoke(null, new object[] { "a" }).ToString()) + " " + typeof(string).GetMethod("Trim", Type.EmptyTypes).Invoke(" b ", null);
        }

        /// <summary>The settings of the domain, as logging libraries look for theirs.</summary>
        public static string Settings()
        {
            var s = AppDomain.CurrentDomain.SetupInformation;
            return System.IO.Path.GetExtension(s.ConfigurationFile) + " " + (s.PrivateBinPath ?? "none");
        }

        public static string Events()
        {
            EventHandler changed = (_, __) => { };
            Microsoft.Win32.SystemEvents.TimeChanged += changed;
            Microsoft.Win32.SystemEvents.TimeChanged -= changed;
            return "silent";
        }

        /// <summary>Names of files as on Windows: \ between the folders, and letters of another size than on the disk.</summary>
        public static string Files(string folder)
        {
            var said = "";
            Directory.CreateDirectory(folder + "\\Some\\Data");
            for (var i = 0; i < 3; i++)
            {
                // Jumps over the calls, and more after the name than the name.
                if (i == 1) continue;
                using (var s = new FileStream(folder + "\\Some\\Data\\One" + i + ".TXT", i == 0 ? FileMode.Create : FileMode.CreateNew, FileAccess.Write))
                    s.WriteByte((byte)('a' + i));
            }
            File.Copy(folder + "\\some\\data\\one0.txt", folder + "\\SOME\\copy.txt", true);
            try { File.ReadAllText(folder + "\\some\\none.txt"); }
            catch (FileNotFoundException) { said += "none "; }
            foreach (var name in new[] { "\\Some\\DATA\\one2.txt", "/Some/Copy.TXT" })
                said += File.Exists(folder + name) ? File.ReadAllText(folder + name) : "-";
            // Printed pages, as those of XPS are kept.
            using (System.IO.Packaging.Package.Open(folder + "\\Some\\Print.xps", FileMode.Create)) { }
            return said + " " + Path.GetFileName("a\\b.txt") + " " + new FileInfo(folder + "\\some\\COPY.txt").Length + " " + new Uri("http://a/B").AbsolutePath
                + " " + (File.Exists(folder + "\\SOME\\print.XPS") ? "pages" : "-");
        }

        /// <summary>The same names for the helpers that .NET Framework has beside them: tables, packed files, loading from an address.</summary>
        public static string Helpers(string folder)
        {
            Directory.CreateDirectory(folder + "\\Tables");
            File.WriteAllText(folder + "\\Tables\\Words.csv", "one;two\r\n");
            var said = "";
            using (var table = new Microsoft.VisualBasic.FileIO.TextFieldParser(folder + "\\tables\\WORDS.csv"))
            {
                table.SetDelimiters(";");
                said += table.ReadFields().Length;
            }
            using (var packed = ZipFile.Open(folder + "\\Tables\\All.zip", ZipArchiveMode.Create)) packed.CreateEntryFromFile(folder + "\\tables\\words.csv", "in\\words.csv");
            using (var packed = ZipFile.OpenRead(folder + "\\TABLES\\all.zip"))
            {
                packed.Entries[0].ExtractToFile(folder + "\\tables\\Out.csv", true);
                said += " " + packed.Entries[0].FullName;
            }
            using (var web = new System.Net.WebClient()) web.DownloadFile(new Uri(folder.Replace('\\', '/') + "/Tables/Out.csv"), folder + "\\tables\\Loaded.csv");
            Microsoft.VisualBasic.FileIO.FileSystem.CopyFile(folder + "\\tables\\LOADED.csv", folder + "\\tables\\Again.csv");
            return said + " " + string.Join(" ", Directory.GetFiles(folder + "\\TABLES").Select(Path.GetFileName).OrderBy(n => n, StringComparer.Ordinal))
                + " " + AssemblyName.GetAssemblyName(Path.GetDirectoryName(typeof(Old).Assembly.Location) + "\\OLDAPP.dll").Name;
        }

        /// <summary>A file beside the library, found as many apps do it: without "file:///" a drive comes first on Windows.</summary>
        public static string Beside(string name)
        {
            var library = typeof(Old).Assembly.CodeBase.Substring("file:///".Length);
            return File.ReadAllText(Path.GetDirectoryName(library) + "\\" + name);
        }

        /// <summary>The same names where a dialog begins with them.</summary>
        public static string Dialogs(string folder)
        {
            var save = new Microsoft.Win32.SaveFileDialog { InitialDirectory = folder + "\\lamps", FileName = folder + "\\LAMPS\\all.xml" };
            var open = new System.Windows.Forms.OpenFileDialog { InitialDirectory = folder + "\\Lamps" };
            var where = new System.Windows.Forms.FolderBrowserDialog { SelectedPath = folder + "\\lamps" };
            return string.Join("|", save.InitialDirectory, save.FileName, open.InitialDirectory, where.SelectedPath);
        }

        /// <summary>What an app keeps in the registry, under a key that is not there yet and is gone in the end.</summary>
        public static string Registry(string name)
        {
            var user = Microsoft.Win32.Registry.CurrentUser;
            var said = (user.OpenSubKey(name) == null) + " " + user.Name;
            using (var k = user.CreateSubKey(name + "\\One\\Two"))
            {
                k.SetValue("text", "a");
                k.SetValue("number", 5);
                k.SetValue("long", 5L);
                k.SetValue("wide", 5, Microsoft.Win32.RegistryValueKind.QWord);
                k.SetValue("bytes", new byte[] { 1, 2 });
                k.SetValue("many", new[] { "b", "c" });
                k.SetValue("path", "%SIXSEVEN_TEST_WORD%", Microsoft.Win32.RegistryValueKind.ExpandString);
                k.SetValue(null, "plain");
                Environment.SetEnvironmentVariable("SIXSEVEN_TEST_WORD", "word");
                said += " " + k.Name.EndsWith("\\One\\Two") + " " + k.ValueCount + " " + string.Join(",", k.GetValueNames().OrderBy(n => n, StringComparer.Ordinal).Select(n => n + ":" + k.GetValueKind(n) + "=" + (k.GetValue(n) is string[] s ? string.Join("+", s) : k.GetValue(n) is byte[] b ? b.Length.ToString() : k.GetValue(n))));
                said += " " + k.GetValue("path", null, Microsoft.Win32.RegistryValueOptions.DoNotExpandEnvironmentNames) + " " + k.GetValue("none", "otherwise");
            }
            said += " " + Microsoft.Win32.Registry.GetValue("HKEY_CURRENT_USER\\" + name + "\\one\\TWO\\", "NUMBER", 1) + " " + (Microsoft.Win32.Registry.GetValue("HKEY_CURRENT_USER\\" + name + "\\none", "a", 1) == null);
            using (var k = user.OpenSubKey(name))
            {
                said += " " + string.Join(",", k.GetSubKeyNames()) + " " + k.SubKeyCount;
                said += " " + Thrown(() => k.SetValue("a", 1)) + " " + Thrown(() => k.CreateSubKey("a"));
            }
            said += " " + Thrown(() => user.DeleteSubKey(name)) + " " + Thrown(() => user.DeleteSubKey(name + "\\none")) + " " + Thrown(() => user.DeleteSubKey(name + "\\none", false));
            using (var k = user.OpenSubKey(name + "\\One\\Two", true))
            {
                k.DeleteValue("text");
                said += " " + (k.GetValue("text") == null) + " " + Thrown(() => k.DeleteValue("text")) + " " + Thrown(() => k.SetValue("a", "no number", Microsoft.Win32.RegistryValueKind.DWord)) + " " + Thrown(() => k.SetValue("a", new[] { 1.5 })) + " " + Thrown(() => k.GetValueKind("none"));
                user.DeleteSubKeyTree(name);
                said += " " + Thrown(() => k.SetValue("a", 1));
                k.Close();
                said += " " + Thrown(() => k.GetValue("a"));
            }
            user.Close();
            return said + " " + (user.OpenSubKey(name) == null) + " " + Thrown(() => user.DeleteSubKeyTree(name)) + " " + Thrown(() => Microsoft.Win32.Registry.GetValue("HKEY_NONE", "", 0));
        }

        private static string Thrown(Action a)
        {
            try { a(); return "-"; } catch (Exception e) { return e.GetType().Name.Replace("Exception", ""); }
        }

        public static string Cache()
        {
            var c = System.Runtime.Caching.MemoryCache.Default;
            c.Set("a", 7, new System.Runtime.Caching.CacheItemPolicy { SlidingExpiration = TimeSpan.FromMinutes(1) });
            return c["a"].ToString();
        }
    }
}
