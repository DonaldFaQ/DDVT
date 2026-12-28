namespace DDVT.Toolset.Core.Analysis;

/// <summary>Edits static HDR10 SEI messages in an Annex-B HEVC stream.</summary>
internal static class HevcHdrEditor
{
    private static readonly byte[] StartCode = [0, 0, 0, 1];

    public static async Task EditAsync(string input, string output, double min, double max,
        double cll, double fall, CancellationToken token)
    {
        static ushort U16(double n) => checked((ushort)Math.Round(n));
        static void Put16(List<byte> b, ushort n) { b.Add((byte)(n >> 8)); b.Add((byte)n); }
        static void Put32(List<byte> b, uint n) { b.Add((byte)(n >> 24)); b.Add((byte)(n >> 16)); b.Add((byte)(n >> 8)); b.Add((byte)n); }
        var mastering = new List<byte>();
        // BT.2020 primaries in HEVC order G, B, R, then D65 white.
        foreach (ushort n in new ushort[] { 8500, 39850, 6550, 2300, 35400, 14600, 15635, 16450 }) Put16(mastering, n);
        Put32(mastering, checked((uint)Math.Round(max * 10000)));
        Put32(mastering, checked((uint)Math.Round(min * 10000)));
        var light = new List<byte>(); Put16(light, U16(cll)); Put16(light, U16(fall));
        var sei = new List<byte> { 137, 24 }; sei.AddRange(mastering);
        sei.Add(144); sei.Add(4); sei.AddRange(light); sei.Add(0x80);
        byte[] hdrNal = [0x4e, 0x01, .. Escape(sei)];
        using var source = new FileStream(input, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 20, FileOptions.SequentialScan);
        using var dest = new FileStream(output, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1 << 20, FileOptions.SequentialScan);
        bool inserted = false;
        foreach (byte[] nal in ReadNals(source, token))
        {
            token.ThrowIfCancellationRequested();
            if (nal.Length < 2) throw new InvalidDataException(T("Invalid HEVC NAL unit."));
            int type = (nal[0] >> 1) & 63;
            if (type <= 31 && nal.Length > 2 && (nal[2] & 0x80) != 0 &&
                (!inserted || type is >= 16 and <= 23))
            {
                await dest.WriteAsync(StartCode, token); await dest.WriteAsync(hdrNal, token); inserted = true;
            }
            byte[]? data = type is 39 or 40 ? RemoveStaticSei(nal) : nal;
            if (data is null) continue;
            await dest.WriteAsync(StartCode, token); await dest.WriteAsync(data, token);
        }
        if (!inserted) throw new InvalidDataException(T("No HEVC picture found for HDR metadata editing."));
    }

    private static byte[] Escape(IEnumerable<byte> bytes)
    {
        var result = new List<byte>(); int zeros = 0;
        foreach (byte b in bytes)
        {
            if (zeros >= 2 && b <= 3) { result.Add(3); zeros = 0; }
            result.Add(b); zeros = b == 0 ? zeros + 1 : 0;
        }
        return result.ToArray();
    }

    private static byte[]? RemoveStaticSei(byte[] nal)
    {
        var rbsp = new List<byte>(); int zeros = 0;
        for (int i = 2; i < nal.Length; i++)
        {
            byte b = nal[i];
            if (zeros >= 2 && b == 3 && i + 1 < nal.Length && nal[i + 1] <= 3) { zeros = 0; continue; }
            rbsp.Add(b); zeros = b == 0 ? zeros + 1 : 0;
        }
        var kept = new List<byte>(); int pos = 0;
        int ReadNumber()
        {
            int n = 0;
            while (pos < rbsp.Count) { byte b = rbsp[pos++]; n = checked(n + b); if (b != 255) return n; }
            throw new InvalidDataException(T("Invalid HEVC SEI message."));
        }
        while (pos < rbsp.Count && !(pos == rbsp.Count - 1 && rbsp[pos] == 0x80))
        {
            int begin = pos, type = ReadNumber(), size = ReadNumber();
            if (size > rbsp.Count - pos) throw new InvalidDataException(T("Invalid HEVC SEI message."));
            pos += size;
            if (type is not (137 or 144)) kept.AddRange(rbsp.GetRange(begin, pos - begin));
        }
        if (kept.Count == 0) return null;
        kept.Add(0x80);
        return [nal[0], nal[1], .. Escape(kept)];
    }

    private static IEnumerable<byte[]> ReadNals(Stream stream, CancellationToken token)
    {
        byte[] buffer = new byte[(1 << 20) + 2];
        using var nal = new MemoryStream(); int carry = 0; bool started = false;
        int read;
        while ((read = stream.Read(buffer, carry, buffer.Length - carry)) > 0)
        {
            token.ThrowIfCancellationRequested();
            int length = read + carry, offset = 0;
            while (offset < length)
            {
                int relative = buffer.AsSpan(offset, length - offset).IndexOf(new byte[] { 0, 0, 1 });
                if (relative < 0) break;
                int index = offset + relative;
                if (started)
                {
                    nal.Write(buffer, offset, index - offset);
                    // The optional zero byte belongs to the four-byte start code.
                    if (nal.Length > 0 && nal.GetBuffer()[nal.Length - 1] == 0) nal.SetLength(nal.Length - 1);
                    if (nal.Length > 0) yield return nal.ToArray();
                }
                nal.SetLength(0); nal.Position = 0; started = true; offset = index + 3;
            }
            carry = Math.Min(2, length - offset);
            if (started) nal.Write(buffer, offset, length - offset - carry);
            Buffer.BlockCopy(buffer, length - carry, buffer, 0, carry);
        }
        if (started) nal.Write(buffer, 0, carry);
        if (started && nal.Length > 0) yield return nal.ToArray();
    }
}
