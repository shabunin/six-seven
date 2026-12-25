using System.Buffers.Binary;
using System.Runtime.InteropServices;
using System.Text;

namespace Portable;

/// <summary>
/// Makes a library for Linux that has nothing but names: behind each is a jump to wherever a table says, or "return 0". .NET asks the
/// system for a function by its name in a library, so for the functions of Windows there has to be one.
/// </summary>
internal static class SharedObject
{
    /// <summary>The name of the table. It has a place for each name of the first list, in that order.</summary>
    public const string Table = "portable_table";

    public static bool IsPossible => (OperatingSystem.IsLinux() || OperatingSystem.IsMacOS()) && RuntimeInformation.ProcessArchitecture is Architecture.X64 or Architecture.Arm64;

    private const int Header = 64, Program = 56, Symbol = 24, Page = 0x10000;

    public static byte[] Make(IReadOnlyList<string> jumping, IReadOnlyList<string> silent)
    {
        var arm = RuntimeInformation.ProcessArchitecture == Architecture.Arm64;
        string[] names = [.. jumping, .. silent, Table];

        var strings = new MemoryStream();
        strings.WriteByte(0);
        var nameAt = names.Select(n => { var at = (int)strings.Position; strings.Write(Encoding.UTF8.GetBytes(n)); strings.WriteByte(0); return at; }).ToArray();

        // First what is only read, with the code; then, from a page of its own on, what is written.
        const int programs = 4;
        var hashAt = Header + programs * Program;
        var symbolsAt = Align(hashAt + 4 * (2 + 1 + names.Length + 1), 8);
        var stringsAt = symbolsAt + Symbol * (names.Length + 1);
        var codeAt = Align(stringsAt + (int)strings.Length, 16);
        var codeEnd = codeAt + 8 * (jumping.Count + silent.Count);
        var dynamicAt = Align(codeEnd, Page);
        const int entries = 6;
        var tableAt = dynamicAt + 16 * entries;
        var end = tableAt + 8 * Math.Max(1, jumping.Count);

        var b = new byte[end];
        void Short(int at, int v) => BinaryPrimitives.WriteUInt16LittleEndian(b.AsSpan(at), (ushort)v);
        void Int(int at, uint v) => BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(at), v);
        void Long(int at, long v) => BinaryPrimitives.WriteInt64LittleEndian(b.AsSpan(at), v);

        new byte[] { 0x7F, (byte)'E', (byte)'L', (byte)'F', 2, 1, 1 }.CopyTo(b, 0);
        Short(16, 3); Short(18, arm ? 183 : 62); Int(20, 1);
        Long(32, Header);
        Short(52, Header); Short(54, Program); Short(56, programs); Short(58, 64);

        void Part(int n, uint type, uint flags, int at, int length, int align)
        {
            var p = Header + n * Program;
            Int(p, type); Int(p + 4, flags);
            Long(p + 8, at); Long(p + 16, at); Long(p + 24, at); Long(p + 32, length); Long(p + 40, length); Long(p + 48, align);
        }
        Part(0, 1, 5, 0, codeEnd, Page);
        Part(1, 1, 6, dynamicAt, end - dynamicAt, Page);
        Part(2, 2, 6, dynamicAt, 16 * entries, 8);
        Part(3, 0x6474E551, 6, 0, 0, 16); // the stack is not for code

        // One chain with all names: there are few.
        Int(hashAt, 1); Int(hashAt + 4, (uint)names.Length + 1); Int(hashAt + 8, 1);
        for (var i = 1; i <= names.Length; i++) Int(hashAt + 12 + 4 * i, i < names.Length ? (uint)i + 1 : 0);

        for (var i = 0; i < names.Length; i++)
        {
            var s = symbolsAt + Symbol * (i + 1);
            var isTable = i == names.Length - 1;
            Int(s, (uint)nameAt[i]);
            b[s + 4] = (byte)(0x10 | (isTable ? 1 : 2));
            Short(s + 6, 1);
            Long(s + 8, isTable ? tableAt : codeAt + 8 * i);
            Long(s + 16, 8);
        }
        strings.ToArray().CopyTo(b, stringsAt);

        for (var i = 0; i < names.Length - 1; i++)
        {
            var at = codeAt + 8 * i;
            if (i < jumping.Count)
            {
                var far = tableAt + 8 * i - at;
                if (arm) { Int(at, 0x58000010 | (uint)(far / 4) << 5); Int(at + 4, 0xD61F0200); } // ldr x16, there; br x16
                else { b[at] = 0xFF; b[at + 1] = 0x25; Int(at + 2, (uint)(far - 6)); }            // jmp [rip + there]
            }
            else if (arm) { Int(at, 0xD2800000); Int(at + 4, 0xD65F03C0); } // mov x0, 0; ret
            else { b[at] = 0x31; b[at + 1] = 0xC0; b[at + 2] = 0xC3; }      // xor eax, eax; ret
        }

        long[] dynamic = [4, hashAt, 5, stringsAt, 6, symbolsAt, 10, strings.Length, 11, Symbol, 0, 0];
        for (var i = 0; i < dynamic.Length; i++) Long(dynamicAt + 8 * i, dynamic[i]);
        return b;
    }

    private static int Align(int at, int to) => (at + to - 1) / to * to;

    /// <summary>Loads such a library and fills its table.</summary>
    public static unsafe nint Load(IReadOnlyList<(string Name, nint Code)> jumping, IReadOnlyList<string> silent)
    {
        var isMac = OperatingSystem.IsMacOS();
        var names = jumping.Select(static j => j.Name).ToArray();
        var content = isMac ? MachO.Make(names, silent) : Make(names, silent);
        var ext = isMac ? ".dylib" : ".so";
        // Not everywhere may a program be run from the folder for temporary files.
        foreach (var folder in new[] { Path.GetTempPath(), Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolderOption.Create) })
        {
            var file = Path.Combine(folder, $"portable-{Guid.NewGuid():N}{ext}");
            try
            {
                using (var s = new FileStream(file, new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write, UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute }))
                    s.Write(content);
                if (!NativeLibrary.TryLoad(file, out var library)) continue;
                var table = (nint*)NativeLibrary.GetExport(library, Table);
                for (var i = 0; i < jumping.Count; i++) table[i] = jumping[i].Code;
                return library;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            finally { try { File.Delete(file); } catch (IOException) { } }
        }
        return 0;
    }
}
