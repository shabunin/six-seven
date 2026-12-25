using System.Buffers.Binary;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;

namespace Portable;

/// <summary>
/// Makes a minimal 64-bit Mach-O dylib for macOS (x86_64 and arm64) with an export trie and an ad-hoc
/// SHA-256 code signature, exporting stubs that jump through portable_table or return 0.
/// </summary>
internal static class MachO
{
    private const int Page = 0x4000;
    private const int CodeSignPage = 0x1000;

    public static byte[] Make(IReadOnlyList<string> jumping, IReadOnlyList<string> silent)
    {
        var arm = RuntimeInformation.ProcessArchitecture == Architecture.Arm64;
        var stubCount = jumping.Count + silent.Count;
        var idName = "@rpath/libportable.dylib";
        var sysName = "/usr/lib/libSystem.B.dylib";

        // Load commands layout:
        // 0: LC_SEGMENT_64 __TEXT (+ 1 section __text) = 72 + 80 = 152
        // 1: LC_SEGMENT_64 __DATA (+ 1 section __data) = 72 + 80 = 152
        // 2: LC_SEGMENT_64 __LINKEDIT (0 sections)     = 72
        // 3: LC_ID_DYLIB                               = Align(24 + len + 1, 8)
        // 4: LC_LOAD_DYLIB                             = Align(24 + len + 1, 8)
        // 5: LC_UUID                                   = 24
        // 6: LC_BUILD_VERSION                          = 24
        // 7: LC_SYMTAB                                 = 24
        // 8: LC_DYSYMTAB                               = 80
        // 9: LC_DYLD_EXPORTS_TRIE                      = 16
        // 10: LC_CODE_SIGNATURE                        = 16
        var idCmdSize = Align(24 + idName.Length + 1, 8);
        var sysCmdSize = Align(24 + sysName.Length + 1, 8);
        var sizeofcmds = 152 + 152 + 72 + idCmdSize + sysCmdSize + 24 + 24 + 24 + 80 + 16 + 16;

        var codeAt = Align(32 + sizeofcmds, 16);
        var codeSize = Math.Max(8, 8 * stubCount);
        var textSize = Align(codeAt + codeSize, Page);

        var dataVm = textSize;
        var tableSize = 8 * Math.Max(1, jumping.Count);
        var dataSize = Align(tableSize, Page);

        var linkeditOff = textSize + dataSize;

        // Build export trie (Mach-O C symbols carry a leading underscore).
        var exports = new List<(string Name, ulong Offset)>(stubCount + 1);
        for (var i = 0; i < jumping.Count; i++) exports.Add(("_" + jumping[i], (ulong)(codeAt + 8 * i)));
        for (var i = 0; i < silent.Count; i++) exports.Add(("_" + silent[i], (ulong)(codeAt + 8 * (jumping.Count + i))));
        exports.Add(("_" + SharedObject.Table, (ulong)dataVm));
        var trie = BuildExportTrie(exports);
        var trieAligned = Align(trie.Length, 8);

        // Minimal symtab (1 null string byte) + 16-byte aligned code signature offset.
        var strOff = linkeditOff + trieAligned;
        var strSize = 8;
        var sigOff = Align(strOff + strSize, 16);

        // Ad-hoc SHA-256 CodeSignature size calculation (deterministic before hashing).
        const string sigId = "libportable";
        var nCodeSlots = (sigOff + CodeSignPage - 1) / CodeSignPage;
        var cdHeaderSize = 88; // version 0x20400 CodeDirectory header (up through execSegFlags)
        var identOff = cdHeaderSize;
        var hashOff = identOff + sigId.Length + 1;
        var cdLen = hashOff + nCodeSlots * 32;
        var superLen = 12 + 8 + cdLen; // SuperBlob header (12) + 1 BlobIndex (8) + CodeDirectory
        var sigSize = Align(superLen, 16);

        var linkeditFileSize = (sigOff - linkeditOff) + sigSize;
        var linkeditVmSize = Align(linkeditFileSize, Page);
        var b = new byte[sigOff + sigSize];

        void U32(int at, uint v) => BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(at), v);
        void U64(int at, ulong v) => BinaryPrimitives.WriteUInt64LittleEndian(b.AsSpan(at), v);
        void Str(int at, string s) => Encoding.ASCII.GetBytes(s, b.AsSpan(at));

        // mach_header_64
        U32(0, 0xFEEDFACF);
        U32(4, arm ? 0x0100000Cu : 0x01000007u);
        U32(8, arm ? 0u : 3u);
        U32(12, 6); // MH_DYLIB
        U32(16, 11); // ncmds
        U32(20, (uint)sizeofcmds);
        U32(24, 0x00000085); // MH_NOUNDEFS | MH_DYLDLINK | MH_TWOLEVEL

        var c = 32;
        void Segment(string name, ulong vmaddr, ulong vmsize, ulong fileoff, ulong filesize, uint prot, uint nsects, int size)
        {
            U32(c, 0x19); U32(c + 4, (uint)size);
            Str(c + 8, name);
            U64(c + 24, vmaddr); U64(c + 32, vmsize);
            U64(c + 40, fileoff); U64(c + 48, filesize);
            U32(c + 56, prot); U32(c + 60, prot);
            U32(c + 64, nsects); U32(c + 68, 0);
            c += 72;
        }
        void Section(string sect, string seg, ulong addr, ulong size, uint off, uint align, uint flags)
        {
            Str(c, sect); Str(c + 16, seg);
            U64(c + 32, addr); U64(c + 40, size);
            U32(c + 48, off); U32(c + 52, align);
            U32(c + 56, 0); U32(c + 60, 0);
            U32(c + 64, flags);
            c += 80;
        }

        // 0: __TEXT + __text
        Segment("__TEXT", 0, (ulong)textSize, 0, (ulong)textSize, 5, 1, 152);
        Section("__text", "__TEXT", (ulong)codeAt, (ulong)codeSize, (uint)codeAt, 4, 0x80000400);

        // 1: __DATA + __data
        Segment("__DATA", (ulong)dataVm, (ulong)dataSize, (ulong)dataVm, (ulong)dataSize, 3, 1, 152);
        Section("__data", "__DATA", (ulong)dataVm, (ulong)tableSize, (uint)dataVm, 3, 0);

        // 2: __LINKEDIT
        Segment("__LINKEDIT", (ulong)linkeditOff, (ulong)linkeditVmSize, (ulong)linkeditOff, (ulong)linkeditFileSize, 1, 0, 72);

        // 3: LC_ID_DYLIB
        U32(c, 0x0D); U32(c + 4, (uint)idCmdSize); U32(c + 8, 24); U32(c + 12, 2); U32(c + 16, 0x00010000); U32(c + 20, 0x00010000);
        Str(c + 24, idName);
        c += idCmdSize;

        // 4: LC_LOAD_DYLIB
        U32(c, 0x0C); U32(c + 4, (uint)sysCmdSize); U32(c + 8, 24); U32(c + 12, 2); U32(c + 16, 0x05270000); U32(c + 20, 0x00010000);
        Str(c + 24, sysName);
        c += sysCmdSize;

        // 5: LC_UUID
        U32(c, 0x1B); U32(c + 4, 24);
        Guid.NewGuid().TryWriteBytes(b.AsSpan(c + 8, 16));
        c += 24;

        // 6: LC_BUILD_VERSION (macOS 13.0)
        U32(c, 0x32); U32(c + 4, 24); U32(c + 8, 1); U32(c + 12, 0x000D0000); U32(c + 16, 0x000D0000); U32(c + 20, 0);
        c += 24;

        // 6: LC_SYMTAB (empty symbol table pointing inside __LINKEDIT)
        U32(c, 0x02); U32(c + 4, 24); U32(c + 8, (uint)strOff); U32(c + 12, 0); U32(c + 16, (uint)strOff); U32(c + 20, (uint)strSize);
        c += 24;

        // 7: LC_DYSYMTAB
        U32(c, 0x0B); U32(c + 4, 80);
        c += 80;

        // 8: LC_DYLD_EXPORTS_TRIE
        U32(c, 0x80000033); U32(c + 4, 16); U32(c + 8, (uint)linkeditOff); U32(c + 12, (uint)trieAligned);
        c += 16;

        // 9: LC_CODE_SIGNATURE
        U32(c, 0x1D); U32(c + 4, 16); U32(c + 8, (uint)sigOff); U32(c + 12, (uint)sigSize);

        // Emit machine-code stubs in __TEXT,__text.
        for (var i = 0; i < stubCount; i++)
        {
            var at = codeAt + 8 * i;
            if (i < jumping.Count)
            {
                var far = dataVm + 8 * i - at;
                if (arm) { U32(at, 0x58000010 | (uint)(far / 4) << 5); U32(at + 4, 0xD61F0200); } // ldr x16, there; br x16
                else { b[at] = 0xFF; b[at + 1] = 0x25; U32(at + 2, (uint)(far - 6)); }            // jmp [rip + there]
            }
            else if (arm) { U32(at, 0xD2800000); U32(at + 4, 0xD65F03C0); } // mov x0, #0; ret
            else { b[at] = 0x31; b[at + 1] = 0xC0; b[at + 2] = 0xC3; }      // xor eax, eax; ret
        }

        // Write export trie in __LINKEDIT.
        trie.CopyTo(b, linkeditOff);

        // Write ad-hoc SHA-256 code signature (big-endian CS_SuperBlob + CS_CodeDirectory).
        void Be32(int at, uint v) => BinaryPrimitives.WriteUInt32BigEndian(b.AsSpan(at), v);
        void Be64(int at, ulong v) => BinaryPrimitives.WriteUInt64BigEndian(b.AsSpan(at), v);

        Be32(sigOff + 0, 0xFADE0CC0); // CSMAGIC_EMBEDDED_SIGNATURE
        Be32(sigOff + 4, (uint)superLen);
        Be32(sigOff + 8, 1);          // count = 1
        Be32(sigOff + 12, 0);         // CSSLOT_CODEDIRECTORY
        Be32(sigOff + 16, 20);        // offset to CodeDirectory

        var cd = sigOff + 20;
        Be32(cd + 0, 0xFADE0C02);     // CSMAGIC_CODEDIRECTORY
        Be32(cd + 4, (uint)cdLen);
        Be32(cd + 8, 0x00020400);     // version 2.4 (supports execSeg)
        Be32(cd + 12, 0x00020002);    // CS_ADHOC | CS_LINKER_SIGNED
        Be32(cd + 16, (uint)hashOff); // hashOffset
        Be32(cd + 20, (uint)identOff);// identOffset
        Be32(cd + 24, 0);             // nSpecialSlots
        Be32(cd + 28, (uint)nCodeSlots);
        Be32(cd + 32, (uint)sigOff);  // codeLimit
        b[cd + 36] = 32;              // hashSize (SHA-256)
        b[cd + 37] = 2;               // hashType (SHA-256)
        b[cd + 38] = 0;               // platform
        b[cd + 39] = 12;              // pageSize = log2(4096)
        Be32(cd + 40, 0);             // spare2
        Be32(cd + 44, 0);             // scatterOffset
        Be32(cd + 48, 0);             // teamOffset
        Be32(cd + 52, 0);             // spare3
        Be64(cd + 56, 0);             // codeLimit64
        Be64(cd + 64, 0);             // execSegBase
        Be64(cd + 72, (ulong)textSize); // execSegLimit
        Be64(cd + 80, 0);             // execSegFlags (0 for dylib)
        Str(cd + identOff, sigId);

        for (var i = 0; i < nCodeSlots; i++)
        {
            var start = i * CodeSignPage;
            var len = Math.Min(CodeSignPage, sigOff - start);
            SHA256.HashData(b.AsSpan(start, len), b.AsSpan(cd + hashOff + i * 32, 32));
        }

        return b;
    }

    private static int Align(int at, int to) => (at + to - 1) / to * to;

    // ------------------------------------------------------------ Mach-O Export Trie

    private sealed class TrieNode
    {
        public ulong? ExportOffset;
        public List<(string Edge, TrieNode Child)> Children { get; } = [];
        public int ByteOffset;
    }

    private static byte[] BuildExportTrie(List<(string Name, ulong Offset)> exports)
    {
        var root = new TrieNode();
        foreach (var (name, offset) in exports.OrderBy(static e => e.Name, StringComparer.Ordinal))
            Insert(root, name, offset);

        var nodes = new List<TrieNode>();
        Collect(root, nodes);

        // Fixpoint iteration for ULEB128 child offsets (converges in 2-3 passes).
        var changed = true;
        while (changed)
        {
            changed = false;
            var pos = 0;
            foreach (var n in nodes)
            {
                if (n.ByteOffset != pos) { n.ByteOffset = pos; changed = true; }
                pos += MeasureNode(n);
            }
        }

        using var ms = new MemoryStream();
        foreach (var n in nodes) WriteNode(ms, n);
        return ms.ToArray();
    }

    private static void Insert(TrieNode node, string remaining, ulong offset)
    {
        if (remaining.Length == 0) { node.ExportOffset = offset; return; }
        for (var i = 0; i < node.Children.Count; i++)
        {
            var (edge, child) = node.Children[i];
            var common = 0;
            while (common < edge.Length && common < remaining.Length && edge[common] == remaining[common]) common++;
            if (common == 0) continue;
            if (common == edge.Length) { Insert(child, remaining[common..], offset); return; }
            var split = new TrieNode();
            split.Children.Add((edge[common..], child));
            node.Children[i] = (edge[..common], split);
            Insert(split, remaining[common..], offset);
            return;
        }
        var leaf = new TrieNode { ExportOffset = offset };
        node.Children.Add((remaining, leaf));
    }

    private static void Collect(TrieNode n, List<TrieNode> all)
    {
        all.Add(n);
        foreach (var (_, child) in n.Children) Collect(child, all);
    }

    private static int MeasureNode(TrieNode n)
    {
        var termLen = n.ExportOffset is { } off ? 1 + UlebSize(off) : 0;
        var len = UlebSize((ulong)termLen) + termLen + 1;
        foreach (var (edge, child) in n.Children)
            len += Encoding.UTF8.GetByteCount(edge) + 1 + UlebSize((ulong)child.ByteOffset);
        return len;
    }

    private static void WriteNode(MemoryStream ms, TrieNode n)
    {
        if (n.ExportOffset is { } off)
        {
            var termLen = 1 + UlebSize(off);
            WriteUleb(ms, (ulong)termLen);
            ms.WriteByte(0); // EXPORT_SYMBOL_FLAGS_KIND_REGULAR
            WriteUleb(ms, off);
        }
        else ms.WriteByte(0);

        ms.WriteByte((byte)n.Children.Count);
        foreach (var (edge, child) in n.Children)
        {
            ms.Write(Encoding.UTF8.GetBytes(edge));
            ms.WriteByte(0);
            WriteUleb(ms, (ulong)child.ByteOffset);
        }
    }

    private static int UlebSize(ulong v)
    {
        var n = 1;
        while (v >= 0x80) { v >>= 7; n++; }
        return n;
    }

    private static void WriteUleb(MemoryStream ms, ulong v)
    {
        do
        {
            var b = (byte)(v & 0x7F);
            v >>= 7;
            if (v != 0) b |= 0x80;
            ms.WriteByte(b);
        } while (v != 0);
    }
}
