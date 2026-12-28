using System.Buffers.Binary;
using System.Text;
using System.Globalization;

namespace DDVT.Toolset.Core.Analysis;

/// <summary>Edits constant-rate timing in a non-fragmented MP4 without rewriting media data.</summary>
public static class Mp4FrameRateEditor
{
    private readonly record struct Box(string Type, int Payload, int End);
    private static InvalidDataException Invalid() =>
        new(T("The MP4 timing structure is unsupported or invalid."));
    private static uint U32(byte[] b, int p) => BinaryPrimitives.ReadUInt32BigEndian(b.AsSpan(p, 4));
    private static ulong U64(byte[] b, int p) => BinaryPrimitives.ReadUInt64BigEndian(b.AsSpan(p, 8));
    private static void Put32(byte[] b, int p, uint v) => BinaryPrimitives.WriteUInt32BigEndian(b.AsSpan(p, 4), v);
    private static void Put64(byte[] b, int p, ulong v) => BinaryPrimitives.WriteUInt64BigEndian(b.AsSpan(p, 8), v);
    private static void Require(Box b, int end) { if (end > b.End) throw Invalid(); }
    private static List<Box> Boxes(byte[] b, int start, int end)
    {
        var result = new List<Box>();
        while (start < end)
        {
            if (end - start < 8) throw Invalid();
            ulong size = U32(b, start);
            string type = Encoding.ASCII.GetString(b, start + 4, 4);
            int h = 8;
            if (size == 1) { if (end - start < 16) throw Invalid(); size = U64(b, start + 8); h = 16; }
            if (size == 0) size = (ulong)(end - start);
            if (size < (ulong)h || size > (ulong)(end - start)) throw Invalid();
            int next = start + (int)size;
            result.Add(new Box(type, start + h, next)); start = next;
        }
        return result;
    }
    private static List<Box> Children(byte[] b, Box parent) => Boxes(b, parent.Payload, parent.End);
    private static Box One(List<Box> boxes, string type)
    {
        var matches = boxes.Where(b => b.Type == type).ToArray();
        return matches.Length == 1 ? matches[0] : throw Invalid();
    }
    private static int Version(byte[] b, Box box)
    {
        Require(box, box.Payload + 4);
        int v = b[box.Payload]; return v <= 1 ? v : throw Invalid();
    }
    private static int ScaleOffset(byte[] b, Box box)
    {
        int p = box.Payload + (Version(b, box) == 0 ? 12 : 20);
        Require(box, p + 4); return p;
    }
    private static int DurationOffset(byte[] b, Box box, bool track)
    {
        int v = Version(b, box);
        int p = box.Payload + (track ? (v == 0 ? 20 : 28) : (v == 0 ? 16 : 24));
        Require(box, p + (v == 0 ? 4 : 8)); return p;
    }
    private static ulong ReadDuration(byte[] b, Box box, bool track)
    {
        int p = DurationOffset(b, box, track);
        return Version(b, box) == 0 ? U32(b, p) : U64(b, p);
    }
    private static void WriteDuration(byte[] b, Box box, bool track, ulong value)
    {
        int p = DurationOffset(b, box, track);
        if (Version(b, box) == 0) { if (value > uint.MaxValue) throw Invalid(); Put32(b, p, (uint)value); }
        else Put64(b, p, value);
    }
    private static ulong ScaleUnsigned(ulong value, uint num, uint den) =>
        checked((ulong)decimal.Round((decimal)value * num / den, 0, MidpointRounding.AwayFromZero));
    private static long ScaleSigned(long value, uint num, uint den) =>
        checked((long)decimal.Round((decimal)value * num / den, 0, MidpointRounding.AwayFromZero));

    public static void SetFrameRate(string path, string rate)
    {
        var parts = rate.Split('/');
        if (parts.Length is < 1 or > 2 || !uint.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out uint numerator) ||
            numerator == 0 || (parts.Length == 2 && (!uint.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out uint d) || d == 0)))
            throw Invalid();
        uint denominator = parts.Length == 2 ? uint.Parse(parts[1], CultureInfo.InvariantCulture) : 1;
        using var file = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        long moovOffset = -1;
        byte[]? moov = null;
        Span<byte> header = stackalloc byte[16];
        while (file.Position < file.Length)
        {
            long start = file.Position;
            file.ReadExactly(header[..8]);
            ulong size = BinaryPrimitives.ReadUInt32BigEndian(header);
            string type = Encoding.ASCII.GetString(header.Slice(4, 4));
            int headerSize = 8;
            if (size == 1) { file.ReadExactly(header[8..16]); size = BinaryPrimitives.ReadUInt64BigEndian(header[8..]); headerSize = 16; }
            if (size == 0) size = (ulong)(file.Length - start);
            if (size < (ulong)headerSize || size > (ulong)(file.Length - start)) throw Invalid();
            if (type == "moof") throw Invalid();
            if (type == "moov")
            {
                if (moov != null || size > 128 * 1024 * 1024) throw Invalid();
                moovOffset = start;
                moov = new byte[(int)size];
                file.Position = start;
                file.ReadExactly(moov);
            }
            file.Position = checked(start + (long)size);
        }
        if (moov == null || moovOffset < 0) throw Invalid();
        var roots = Boxes(moov, 0, moov.Length);
        if (roots.Count != 1 || roots[0].Type != "moov") throw Invalid();
        var children = Children(moov, roots[0]);
        if (children.Any(b => b.Type == "mvex")) throw Invalid();
        var movie = One(children, "mvhd");
        uint movieScale = U32(moov, ScaleOffset(moov, movie));
        if (movieScale == 0) throw Invalid();
        ulong maxDuration = 0;
        bool edited = false;
        foreach (var track in children.Where(b => b.Type == "trak"))
        {
            var tc = Children(moov, track);
            var tkhd = One(tc, "tkhd");
            var mc = Children(moov, One(tc, "mdia"));
            var handler = One(mc, "hdlr");
            Require(handler, handler.Payload + 12);
            bool video = Encoding.ASCII.GetString(moov, handler.Payload + 8, 4) == "vide";
            if (!video) { maxDuration = Math.Max(maxDuration, ReadDuration(moov, tkhd, true)); continue; }
            if (edited) throw Invalid();
            edited = true;
            var mdhd = One(mc, "mdhd");
            var table = One(Children(moov, One(mc, "minf")), "stbl");
            var sc = Children(moov, table);
            var stts = One(sc, "stts");
            Require(stts, stts.Payload + 16);
            uint entries = U32(moov, stts.Payload + 4);
            if (entries == 0 || entries > (stts.End - stts.Payload - 8) / 8) throw Invalid();
            uint oldDelta = U32(moov, stts.Payload + 12);
            if (oldDelta == 0) throw Invalid();
            ulong samples = 0;
            for (int i = 0; i < entries; i++)
            {
                int pos = stts.Payload + 8 + i * 8;
                if (U32(moov, pos + 4) != oldDelta) throw Invalid();
                samples = checked(samples + U32(moov, pos));
                Put32(moov, pos + 4, denominator);
            }
            if (samples == 0) throw Invalid();
            var ctts = sc.Where(b => b.Type == "ctts").ToArray();
            if (ctts.Length > 1) throw Invalid();
            if (ctts.Length == 1)
            {
                var c = ctts[0];
                Require(c, c.Payload + 8);
                byte version = moov[c.Payload];
                if (version > 1) throw Invalid();
                uint n = U32(moov, c.Payload + 4);
                if (n > (c.End - c.Payload - 8) / 8) throw Invalid();
                ulong count = 0;
                for (int i = 0; i < n; i++)
                {
                    int pos = c.Payload + 8 + i * 8;
                    count += U32(moov, pos);
                    long offset = version == 0 ? U32(moov, pos + 4) : unchecked((int)U32(moov, pos + 4));
                    long scaled = ScaleSigned(offset, denominator, oldDelta);
                    if (version == 0 && (scaled < 0 || scaled > uint.MaxValue) ||
                        version == 1 && (scaled < int.MinValue || scaled > int.MaxValue)) throw Invalid();
                    Put32(moov, pos + 4, unchecked((uint)scaled));
                }
                if (count != samples) throw Invalid();
            }
            ulong duration = checked(samples * denominator);
            Put32(moov, ScaleOffset(moov, mdhd), numerator);
            WriteDuration(moov, mdhd, false, duration);
            ulong trackDuration = ScaleUnsigned(duration, movieScale, numerator);
            var edits = tc.Where(b => b.Type == "edts").ToArray();
            if (edits.Length > 1) throw Invalid();
            if (edits.Length == 1)
            {
                var elst = One(Children(moov, edits[0]), "elst");
                Require(elst, elst.Payload + 8);
                byte version = moov[elst.Payload];
                if (version > 1 || U32(moov, elst.Payload + 4) != 1) throw Invalid();
                int p = elst.Payload + 8;
                Require(elst, p + (version == 0 ? 12 : 20));
                long mediaTime = version == 0 ? unchecked((int)U32(moov, p + 4)) : unchecked((long)U64(moov, p + 8));
                int ratePos = p + (version == 0 ? 8 : 16);
                if (U32(moov, ratePos) != 0x00010000 || mediaTime < 0) throw Invalid();
                long newMediaTime = ScaleSigned(mediaTime, denominator, oldDelta);
                if ((ulong)newMediaTime > duration) throw Invalid();
                if (version == 0)
                {
                    if (newMediaTime > int.MaxValue || trackDuration > uint.MaxValue) throw Invalid();
                    Put32(moov, p, (uint)trackDuration); Put32(moov, p + 4, (uint)newMediaTime);
                }
                else { Put64(moov, p, trackDuration); Put64(moov, p + 8, (ulong)newMediaTime); }
            }
            WriteDuration(moov, tkhd, true, trackDuration);
            maxDuration = Math.Max(maxDuration, trackDuration);
        }
        if (!edited) throw Invalid();
        WriteDuration(moov, movie, false, maxDuration);
        file.Position = moovOffset;
        file.Write(moov);
        file.Flush();
    }
}