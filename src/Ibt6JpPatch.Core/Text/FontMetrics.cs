using System.Buffers.Binary;

namespace Ibt6JpPatch.Core.Text;

/// <summary>Width of a code point in GameMaker text units (the game's font is loaded at 24 px per em).</summary>
public interface ITextMeasurer
{
    /// <summary>Advance width in pixels, or null when the font has no glyph for the code point.</summary>
    int? Advance(int codePoint);
}

/// <summary>
/// Minimal OpenType reader: just enough of 'head', 'hhea', 'maxp', 'hmtx' and 'cmap' (formats 4 and 12)
/// to compute advance widths. Works with CFF (.otf) and TrueType fonts.
/// </summary>
public sealed class FontMetrics : ITextMeasurer
{
    /// <summary>font_add(..., 18, ...) in GameMaker: Studio 1.4 renders 24 px per em (verified in-game).</summary>
    public const int GamePixelsPerEm = 24;

    private readonly Dictionary<int, ushort> _cmap;
    private readonly ushort[] _advances;
    private readonly int _unitsPerEm;
    private readonly int _pixelsPerEm;

    private FontMetrics(Dictionary<int, ushort> cmap, ushort[] advances, int unitsPerEm, int pixelsPerEm)
    {
        _cmap = cmap;
        _advances = advances;
        _unitsPerEm = unitsPerEm;
        _pixelsPerEm = pixelsPerEm;
    }

    public string? FamilyName { get; private init; }

    public static FontMetrics Load(string path, int pixelsPerEm = GamePixelsPerEm) => Load(File.ReadAllBytes(path), pixelsPerEm);

    /// <summary>Reads the metrics. A damaged or truncated font fails with <see cref="InvalidDataException"/>.</summary>
    public static FontMetrics Load(byte[] font, int pixelsPerEm = GamePixelsPerEm)
    {
        try
        {
            return Read(font, pixelsPerEm);
        }
        catch (Exception ex) when (ex is ArgumentException or IndexOutOfRangeException or OverflowException)
        {
            throw new InvalidDataException("フォントファイルが壊れているか、途中で切れています。", ex);
        }
    }

    private static FontMetrics Read(byte[] font, int pixelsPerEm)
    {
        var tables = ReadTableDirectory(font);
        var head = Table(font, tables, "head");
        var hhea = Table(font, tables, "hhea");
        var maxp = Table(font, tables, "maxp");
        var hmtx = Table(font, tables, "hmtx");
        var cmap = Table(font, tables, "cmap");

        int unitsPerEm = U16(head, 18);
        if (unitsPerEm is < 16 or > 16384)
        {
            throw new InvalidDataException($"フォントの unitsPerEm（{unitsPerEm}）が範囲外です。");
        }

        int numberOfHMetrics = U16(hhea, 34);
        int numGlyphs = U16(maxp, 4);

        var advances = new ushort[numGlyphs];
        ushort last = 0;
        for (int g = 0; g < numGlyphs; g++)
        {
            if (g < numberOfHMetrics)
            {
                last = (ushort)U16(hmtx, g * 4);
            }

            advances[g] = last;
        }

        return new FontMetrics(ReadCmap(cmap), advances, unitsPerEm, pixelsPerEm)
        {
            FamilyName = tables.ContainsKey("name") ? TryReadFamilyName(font, tables) : null,
        };
    }

    /// <summary>The name is only informative: a damaged 'name' table must not make the font unusable.</summary>
    private static string? TryReadFamilyName(byte[] font, Dictionary<string, (int Offset, int Length)> tables)
    {
        try
        {
            return ReadFamilyName(Table(font, tables, "name"));
        }
        catch (Exception ex) when (ex is ArgumentException or IndexOutOfRangeException or InvalidDataException)
        {
            return null;
        }
    }

    public bool HasGlyph(int codePoint) => _cmap.ContainsKey(codePoint);

    public int? Advance(int codePoint)
    {
        if (!_cmap.TryGetValue(codePoint, out ushort glyph) || glyph >= _advances.Length)
        {
            return null;
        }

        return (int)Math.Round(_advances[glyph] * (double)_pixelsPerEm / _unitsPerEm, MidpointRounding.AwayFromZero);
    }

    private static Dictionary<string, (int Offset, int Length)> ReadTableDirectory(byte[] font)
    {
        uint tag = BinaryPrimitives.ReadUInt32BigEndian(font);
        if (tag == 0x74746366) // 'ttcf'
        {
            throw new NotSupportedException("TrueType Collection (.ttc) は未対応です。単体の .otf/.ttf を指定してください。");
        }

        int numTables = U16(font, 4);
        var dict = new Dictionary<string, (int, int)>(StringComparer.Ordinal);
        for (int i = 0; i < numTables; i++)
        {
            int rec = 12 + (i * 16);
            string name = System.Text.Encoding.ASCII.GetString(font, rec, 4);
            uint offset = BinaryPrimitives.ReadUInt32BigEndian(font.AsSpan(rec + 8));
            uint length = BinaryPrimitives.ReadUInt32BigEndian(font.AsSpan(rec + 12));
            if ((ulong)offset + length > (ulong)font.Length)
            {
                throw new InvalidDataException($"フォントの '{name}' テーブルがファイルの外を指しています（壊れているか、途中で切れています）。");
            }

            dict[name] = ((int)offset, (int)length);
        }

        return dict;
    }

    private static ReadOnlySpan<byte> Table(byte[] font, Dictionary<string, (int Offset, int Length)> tables, string tag)
    {
        if (!tables.TryGetValue(tag, out var t))
        {
            throw new InvalidDataException($"フォントに '{tag}' テーブルがありません。");
        }

        return font.AsSpan(t.Offset, t.Length);
    }

    private static int U16(ReadOnlySpan<byte> s, int offset) => BinaryPrimitives.ReadUInt16BigEndian(s[offset..]);

    private static uint U32(ReadOnlySpan<byte> s, int offset) => BinaryPrimitives.ReadUInt32BigEndian(s[offset..]);

    private static Dictionary<int, ushort> ReadCmap(ReadOnlySpan<byte> cmap)
    {
        int numTables = U16(cmap, 2);
        int best = -1;
        int bestScore = -1;
        for (int i = 0; i < numTables; i++)
        {
            int rec = 4 + (i * 8);
            int platform = U16(cmap, rec);
            int encoding = U16(cmap, rec + 2);
            int offset = (int)U32(cmap, rec + 4);
            int format = U16(cmap, offset);
            int score = (platform, encoding, format) switch
            {
                (3, 10, 12) => 4,
                (0, 4, 12) or (0, 6, 12) => 3,
                (3, 1, 4) => 2,
                (0, _, 4) => 1,
                _ => -1,
            };
            if (score > bestScore)
            {
                bestScore = score;
                best = offset;
            }
        }

        if (best < 0)
        {
            throw new InvalidDataException("フォントに Unicode の cmap がありません。");
        }

        var map = new Dictionary<int, ushort>();
        var sub = cmap[best..];
        int fmt = U16(sub, 0);
        if (fmt == 12)
        {
            uint groups = U32(sub, 12);
            if (groups > (uint)(sub.Length - 16) / 12)
            {
                throw new InvalidDataException("フォントの cmap が壊れています（グループの数が多すぎます）。");
            }

            long total = 0;
            for (int i = 0; i < groups; i++)
            {
                int g = 16 + (i * 12);
                uint start = U32(sub, g);
                uint end = U32(sub, g + 4);
                uint glyph = U32(sub, g + 8);

                // A group past U+10FFFF, reversed, or (with end = 0xFFFFFFFF) never ending would be damage.
                total += (long)end - start + 1;
                if (start > end || end > 0x10FFFF || total > 0x110000)
                {
                    throw new InvalidDataException("フォントの cmap が壊れています（Unicode の範囲外のグループがあります）。");
                }

                for (uint cp = start; cp <= end; cp++)
                {
                    map[(int)cp] = (ushort)(glyph + (cp - start));
                }
            }
        }
        else
        {
            int segX2 = U16(sub, 6);
            int endOff = 14;
            int startOff = endOff + segX2 + 2;
            int deltaOff = startOff + segX2;
            int rangeOff = deltaOff + segX2;
            for (int s = 0; s < segX2 / 2; s++)
            {
                int end = U16(sub, endOff + (s * 2));
                int start = U16(sub, startOff + (s * 2));
                short delta = (short)U16(sub, deltaOff + (s * 2));
                int ro = U16(sub, rangeOff + (s * 2));
                for (int cp = start; cp <= end && cp != 0xFFFF; cp++)
                {
                    int glyph;
                    if (ro == 0)
                    {
                        glyph = (cp + delta) & 0xFFFF;
                    }
                    else
                    {
                        int addr = rangeOff + (s * 2) + ro + ((cp - start) * 2);
                        glyph = U16(sub, addr);
                        if (glyph != 0)
                        {
                            glyph = (glyph + delta) & 0xFFFF;
                        }
                    }

                    if (glyph != 0)
                    {
                        map[cp] = (ushort)glyph;
                    }
                }
            }
        }

        return map;
    }

    private static string? ReadFamilyName(ReadOnlySpan<byte> name)
    {
        int count = U16(name, 2);
        int strOffset = U16(name, 4);
        for (int i = 0; i < count; i++)
        {
            int rec = 6 + (i * 12);
            int platform = U16(name, rec);
            int nameId = U16(name, rec + 6);
            int length = U16(name, rec + 8);
            int offset = U16(name, rec + 10);
            if (nameId == 1 && platform == 3)
            {
                return System.Text.Encoding.BigEndianUnicode.GetString(name.Slice(strOffset + offset, length));
            }
        }

        return null;
    }
}
