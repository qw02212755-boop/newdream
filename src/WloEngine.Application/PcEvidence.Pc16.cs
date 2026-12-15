using System.Buffers.Binary;
using System.Text;

namespace WloEngine.Application;

public static partial class PcEvidence
{
    private static readonly HashSet<string> Pc16Sources = LoadSources();

    private static HashSet<string> LoadSources()
    {
        using var reader = new StreamReader(typeof(PcEvidence).Assembly.GetManifestResourceStream("Pc16Sources")!);
        return reader.ReadToEnd().Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries).Skip(1).ToHashSet();
    }

    private static bool IsPc16(string name, int size, string hash) =>
        Pc16Sources.Contains(FormattableString.Invariant($"{name},{size},{hash}"));

    internal record Slot(string Name, int Start, int End);
    internal record Format(int Width, int Marker, byte Value, params Slot[] Slots);
    private static readonly Dictionary<string, Format> Formats = new()
    {
        ["Item.dat.bak_orig"] = new(457, 120, 9, new Slot("名稱", 0, 21), new Slot("描述", 152, 407)),
        ["Talk.dat"] = new(292, 0, 3, new Slot("對話", 2, 257)),
        ["Skill.dat"] = new(148, 21, 11, new Slot("名稱", 0, 21), new Slot("說明", 66, 97)),
        ["Npc.dat"] = new(148, 48, 12, new Slot("名稱", 0, 21)),
        ["Mark.dat"] = new(553, 258, 4, new Slot("標題", 0, 255), new Slot("內容", 261, 516)),
        ["Item.dat"] = new(451, 114, 9, new Slot("名稱", 0, 15), new Slot("描述", 146, 401))
    };

    // 第零段是帶單一標記的空白段。保留實體編號，不推測標記或欄位的遊戲 ID。
    internal static EvidenceReport ReadStrings(PcSource source, byte[] bytes, string hash, Format format)
    {
        int w = format.Width;
        if (w < 1 || bytes.Length < 2 * w || bytes.Length % w != 0 ||
            bytes[format.Marker] != format.Value || bytes.Take(w).Count(x => x != 0) != 1)
            throw new InvalidDataException("開頭標記或紀錄邊界不符。");
        var codec = Codec("Big5");
        var rows = new List<EvidenceRow>();
        for (int offset = w; offset < bytes.Length; offset += w)
        {
            foreach (var slot in format.Slots)
            {
                int length = bytes[offset + slot.Start];
                int start = slot.End - length;
                if (start <= slot.Start || bytes.AsSpan(offset + slot.Start + 1, start - slot.Start - 1).ContainsAnyExcept((byte)0))
                    throw new InvalidDataException($"第 {offset / w} 段的文字長度或填充錯誤。");
                string? text = null;
                var status = Proof.Unknown;
                if (length > 0)
                {
                    var data = bytes.AsSpan(offset + start, length).ToArray();
                    Array.Reverse(data);
                    status = Proof.Conflict;
                    try
                    {
                        var value = codec.GetString(data);
                        if (!value.Contains('\0') && codec.GetBytes(value).AsSpan().SequenceEqual(data))
                        {
                            text = value;
                            status = Proof.FileTextConfirmed;
                        }
                    }
                    catch (ArgumentException ex) when (ex is DecoderFallbackException or EncoderFallbackException)
                    {
                        // 個別殘缺字元不影響其他欄位，也不以替代字元補齊。
                    }
                }
                rows.Add(new(hash, Version, offset, w, offset / w, null, status, text,
                    length == 0 ? null : offset + start, null, slot.Name));
            }
        }
        return new(source, hash, bytes.Length, Version, w, w, 0, "CP950 / reverse",
            rows.Any(x => x.Status == Proof.Conflict) ? Proof.Conflict : Proof.FieldConfirmed, null, rows.ToArray());
    }

    // 僅驗證外層目錄及區段。兩個 16 位欄位不必相同，第二欄重現於區段起點。
    internal static EvidenceReport ReadBlocks(PcSource source, byte[] bytes, string hash)
    {
        ushort Word(int position) => BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(position, 2));
        int Number(int position) => BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(position, 4));
        if (bytes.Length < 12) throw new InvalidDataException("事件檔頭截斷。");
        int count = Number(8);
        if (count <= 0 || count > (bytes.Length - 12) / 10) throw new InvalidDataException("索引筆數越界。");
        int next = 12 + 10 * count;
        var rows = new List<EvidenceRow>();
        for (int i = 0; i < count; i++)
        {
            int entry = 12 + i * 10, offset = Number(entry + 4), length = Word(entry + 8);
            Bounds(offset, length, bytes.Length);
            if (offset != next || length < 2 || Word(entry + 2) != Word(offset))
                throw new InvalidDataException($"事件區段 {i} 邊界或標記錯誤。");
            rows.Add(new(hash, Version, offset, length, i, null, Proof.FieldConfirmed, null, null, null, "區段"));
            next = offset + length;
        }
        if (bytes.Length - next < 2 || bytes.Length - next != 2 + 24 * Word(next))
            throw new InvalidDataException("尾表長度錯誤。");
        rows.Add(new(hash, Version, next, bytes.Length - next, null, null, Proof.Unknown, null, null, null, "尾表"));
        return new(source, hash, bytes.Length, Version, 12 + 10 * count, null, 0, "Binary LE", Proof.FieldConfirmed, null, rows.ToArray());
    }
}
