using System.Buffers.Binary;
using System.Text;

if (args.Length != 1) {
    Console.Error.WriteLine("usage: TinyGlyfFont <assets-dir>");
    return 1;
}

var dir = args[0];
Directory.CreateDirectory(dir);
var baseFont = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Fonts), "FRSCRIPT.TTF");
if (!File.Exists(baseFont)) {
    Console.Error.WriteLine("missing " + baseFont);
    return 1;
}

var tables = TinyGlyfFont.Read(File.ReadAllBytes(baseFont));
(string File, string Family)[] fonts = [
    ("FluentSystemIcons-Size10.otf", "Fluent System Icons Size10"),
    ("FluentSystemIcons-Size12.otf", "Fluent System Icons Size12"),
    ("FluentSystemIcons-Size16.otf", "Fluent System Icons Size16"),
    ("FluentSystemIcons-Size20.otf", "Fluent System Icons Size20"),
    ("FluentSystemIcons-Size24.otf", "Fluent System Icons Size24"),
    ("FluentSystemIcons-Size28.otf", "Fluent System Icons Size28"),
    ("FluentSystemIcons-Size32.otf", "Fluent System Icons Size32"),
    ("FluentSystemIcons-Size48.otf", "Fluent System Icons Size48"),
    ("SeagullFluentIcons.otf", "Seagull Fluent Icons"),
];
foreach (var (file, family) in fonts) {
    tables["name"] = TinyGlyfFont.BuildName(family);
    File.WriteAllBytes(Path.Combine(dir, file), TinyGlyfFont.WrapSfnt(tables));
}

return 0;

internal static class TinyGlyfFont {
    public static Dictionary<string, byte[]> Read(byte[] file) {
        var numTables = BinaryPrimitives.ReadUInt16BigEndian(file.AsSpan(4));
        var tables = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        for (var i = 0; i < numTables; i++) {
            var rec = 12 + i * 16;
            var tag = Encoding.ASCII.GetString(file, rec, 4);
            var offset = (int)BinaryPrimitives.ReadUInt32BigEndian(file.AsSpan(rec + 8));
            var length = (int)BinaryPrimitives.ReadUInt32BigEndian(file.AsSpan(rec + 12));
            var data = new byte[length];
            Buffer.BlockCopy(file, offset, data, 0, length);
            tables[tag] = data;
        }

        tables.Remove("DSIG");
        return tables;
    }

    public static byte[] BuildName(string familyName) {
        var family = Encoding.BigEndianUnicode.GetBytes(familyName);
        var subfamily = Encoding.BigEndianUnicode.GetBytes("Regular");
        var postscript = Encoding.BigEndianUnicode.GetBytes(familyName.Replace(" ", "", StringComparison.Ordinal));
        var records = new (ushort Id, byte[] Data)[] { (1, family), (2, subfamily), (4, family), (6, postscript) };
        const int header = 6;
        const int recordSize = 12;
        var storage = header + recordSize * records.Length;
        using var ms = new MemoryStream();
        using var w = new BinaryWriter(ms);
        WriteU16(w, 0);
        WriteU16(w, (ushort)records.Length);
        WriteU16(w, (ushort)storage);
        var offset = 0;
        foreach (var (id, data) in records) {
            WriteU16(w, 3);
            WriteU16(w, 1);
            WriteU16(w, 0x0409);
            WriteU16(w, id);
            WriteU16(w, (ushort)data.Length);
            WriteU16(w, (ushort)offset);
            offset += data.Length;
        }

        foreach (var (_, data) in records) {
            w.Write(data);
        }

        return ms.ToArray();
    }

    public static byte[] WrapSfnt(Dictionary<string, byte[]> tables) {
        var tags = tables.Keys.OrderBy(t => t, StringComparer.Ordinal).ToArray();
        var numTables = (ushort)tags.Length;
        var entrySelector = (ushort)Math.Floor(Math.Log2(numTables));
        var searchRange = (ushort)((1 << entrySelector) * 16);
        var rangeShift = (ushort)(numTables * 16 - searchRange);

        var offset = 12 + 16 * numTables;
        var records = new List<(string Tag, int Checksum, int Offset, int Length, byte[] Data)>();
        foreach (var tag in tags) {
            var data = Pad4(tables[tag]);
            records.Add((tag, Checksum(data), offset, tables[tag].Length, data));
            offset += data.Length;
        }

        using var ms = new MemoryStream();
        using var w = new BinaryWriter(ms);
        WriteU32(w, 0x00010000);
        WriteU16(w, numTables);
        WriteU16(w, searchRange);
        WriteU16(w, entrySelector);
        WriteU16(w, rangeShift);
        foreach (var r in records) {
            w.Write(Encoding.ASCII.GetBytes(r.Tag));
            WriteU32(w, (uint)r.Checksum);
            WriteU32(w, (uint)r.Offset);
            WriteU32(w, (uint)r.Length);
        }

        foreach (var r in records) {
            w.Write(r.Data);
        }

        var file = ms.ToArray();
        var head = records.First(r => r.Tag == "head");
        BinaryPrimitives.WriteInt32BigEndian(file.AsSpan(head.Offset + 8), 0);
        var sum = Checksum(file);
        var adjustment = unchecked((int)(0xB1B0AFBA - (uint)sum));
        BinaryPrimitives.WriteInt32BigEndian(file.AsSpan(head.Offset + 8), adjustment);
        return file;
    }

    private static byte[] Pad4(byte[] data) {
        var pad = (4 - (data.Length % 4)) % 4;
        if (pad == 0) {
            return data;
        }

        var copy = new byte[data.Length + pad];
        Buffer.BlockCopy(data, 0, copy, 0, data.Length);
        return copy;
    }

    private static int Checksum(byte[] data) {
        uint sum = 0;
        for (var i = 0; i < data.Length; i += 4) {
            uint v = 0;
            for (var b = 0; b < 4 && i + b < data.Length; b++) {
                v |= (uint)data[i + b] << (24 - 8 * b);
            }

            sum += v;
        }

        return (int)sum;
    }

    private static void WriteU16(BinaryWriter w, ushort v) {
        w.Write((byte)(v >> 8));
        w.Write((byte)(v & 0xFF));
    }

    private static void WriteU32(BinaryWriter w, uint v) {
        w.Write((byte)(v >> 24));
        w.Write((byte)(v >> 16));
        w.Write((byte)(v >> 8));
        w.Write((byte)(v & 0xFF));
    }
}
