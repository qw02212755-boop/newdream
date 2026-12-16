using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace WloEngine.Application;

public enum Proof { Unknown, Hypothesis, FileTextConfirmed, FieldConfirmed, EventReferenceConfirmed, RuntimeVerified, Conflict }

public record PcSource(string FileName, string SourceId, string Origin, string Version = "UNKNOWN",
    string? VersionEvidence = null, bool Synthetic = false)
{
    public bool KnownVersion => !string.IsNullOrWhiteSpace(VersionEvidence) &&
        Version.Trim().ToUpperInvariant() is not ("UNKNOWN" or "未知" or "?" or "N/A" or "");
}

// 每份配置只適用於一個指定雜湊。欄位位置相對於紀錄開頭。
public record PcLayout(string Sha256, string FileName, string HeaderHex, int Width, int Count, string Encoding,
    int TextOffset, int TextLength, string FieldEvidence, int? IdOffset = null, string? IdEvidence = null);

public record EvidenceRow(string Sha256, string ParserVersion, int Offset, int Length, int? PhysicalIndex,
    uint? GameId, Proof Status, string? Text, int? TextOffset, int? IdOffset, string? Field = null);
public record EvidenceReport(PcSource Source, string Sha256, int Size, string ParserVersion, int HeaderSize,
    int? Width, int Tail, string Encoding, Proof Status, PcLayout? Layout, EvidenceRow[] Rows)
{
    public string Key => PcEvidence.Hash(JsonSerializer.SerializeToUtf8Bytes(new { Source, Sha256, ParserVersion, HeaderSize, Width, Encoding, Layout }));
}
public record EvidencePair(int LeftIndex, int RightIndex, uint GameId, int[] DifferentOffsets);
public record FileComparison(bool SameHash, bool CanMatch, EvidencePair[] Pairs, string[] CandidateNames, int? FirstDifference);

public static partial class PcEvidence
{
    internal static bool IsWlro(string name, int size, string hash) =>
        (name, size, hash) switch
        {
            ("Item.Dat", 3283731, "808a38e7c8eb55a530fe7aec35da3dfbc9aa8bf2c53dccadfcbbbfe3ccf0f98c") => true,
            ("Mark.dat", 1193927, "8c29e36b5039c20720b91fd7a182bda4b589c27b4007f1c6169be3b7ddb0d928") => true,
            ("Npc.Dat", 680340, "c7e63508fa49c331018fdcdc4f317fb97bb9c33a62856d3c3b43784133c7a9f1") => true,
            ("SceneData.Dat", 153532, "44ab56662d85ec3e5ec1b7f207f8d00c5e199353116bb37a2fe87d7276cfa02a") => true,
            ("Skill.dat", 141044, "2dd7933f653724cfee86ecf67a7a886301488de6ecf797ba96597c88328f689b") => true,
            ("Talk.dat", 5108248, "c2ac8b0d7e1328d3b4e4086097d50b5873dcc65ca10949893a4c74424ef89a4f") => true,
            ("eve.Emg", 5164521, "52bf3603fc1bfd5353456f98122a8da6ee0a313ea88cf92f6a86eed564e392ed") => true,
            _ => false
        };

    public const string Version = "pc-1.5.1b.2";
    public const int MaxSize = 32 * 1024 * 1024;
    static readonly string[] Names = ["Item.dat", "Npc.dat", "Skill.dat", "Talk.dat", "Mark.dat", "Formula.dat", "SceneData.Dat", "eve.Emg"];
    static readonly string[] Hints = ["披風", "轉生", "復活", "洗點", "考驗", "莎莎", "卸除", "皇帝的陵寢", "伊琳", "疾風", "弗雷德", "維多利亞", "山姆", "暗殺", "聖殿之盾", "騎士精神", "詛咒", "安息", "預言", "reborn", "rebirth", "revive", "cloak", "LV100"];
    public static string Hash(ReadOnlySpan<byte> input) => Convert.ToHexStringLower(SHA256.HashData(input));

    // 只排除確定命中的位元組。未命中不代表已證實來源。
    private static readonly HashSet<string> SyntheticHashes = LoadSyntheticHashes();

    private static HashSet<string> LoadSyntheticHashes()
    {
        using var reader = new StreamReader(typeof(PcEvidence).Assembly.GetManifestResourceStream("PcSyntheticHashes")!);
        var hashes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        while (reader.ReadLine() is { } line)
        {
            var hash = line.Split(' ', 2)[0];
            if (hash.Length != 64 || !hash.All(Uri.IsHexDigit))
                throw new InvalidDataException("合成樣本雜湊清單格式錯誤。");
            hashes.Add(hash);
        }
        return hashes;
    }

    public static bool Misclassified(PcSource source, string hash) =>
        !source.Synthetic && SyntheticHashes.Contains(hash);

    public static void ValidateProvenance(PcSource source, string hash)
    {
        if (Misclassified(source, hash))
            throw new InvalidDataException("來源與已知合成樣本的 SHA-256 相同。請勾選合成測試或使用 --synthetic 重新匯入。");
    }

    static string Family(string file) => Names.FirstOrDefault(n => file.Equals(n, StringComparison.OrdinalIgnoreCase)
        || file.StartsWith(n + ".", StringComparison.OrdinalIgnoreCase)) ?? throw new InvalidDataException("檔名不在研究清單內。");

    public static int? Candidate(string file) => file.ToLowerInvariant() switch
    {
        "item.dat.bak_orig" => 457,
        "item.dat" => 451,
        "talk.dat" => 292,
        "mark.dat" => 553,
        "npc.dat" or "skill.dat" => 148,
        _ => null
    };

    static Encoding Codec(string name)
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        var page = name switch { "UTF-8" => 65001, "Big5" => 950, "GBK" => 936, _ => throw new InvalidDataException("不支援此編碼。") };
        return Encoding.GetEncoding(page, EncoderFallback.ExceptionFallback, DecoderFallback.ExceptionFallback);
    }

    static void Bounds(int offset, int length, int limit)
    {
        if (offset < 0 || length <= 0 || offset > limit - length) throw new InvalidDataException("欄位或紀錄超出邊界。");
    }

    static string Decode(ReadOnlySpan<byte> field, Encoding encoding)
    {
        var end = field.IndexOf((byte)0);
        if (end >= 0)
        {
            if (field[end..].ContainsAnyExcept((byte)0)) throw new InvalidDataException("文字尾端不是零填充。");
            field = field[..end];
        }
        var value = encoding.GetString(field);
        if (value.Any(char.IsControl) || !encoding.GetBytes(value).AsSpan().SequenceEqual(field))
            throw new InvalidDataException("文字無法無損還原。");
        return value;
    }

    public static EvidenceReport Parse(PcSource source, byte[] bytes, PcLayout? layout = null,
        int header = 0, int? width = null, string encoding = "UTF-8")
    {
        if (bytes.Length is 0 or > MaxSize || new[] { source.FileName, source.SourceId, source.Origin, source.Version }
            .Any(s => string.IsNullOrWhiteSpace(s) || s.Length > 256 || s.Any(char.IsControl)) || source.FileName.IndexOfAny(['/', '\\']) >= 0)
            throw new InvalidDataException("來源資料或長度無效。");
        _ = Family(source.FileName);
        var hash = Hash(bytes);
        ValidateProvenance(source, hash);
        if (layout == null && header == 0 && width == null && !source.Synthetic && IsPc16(source.FileName, bytes.Length, hash))
        {
            if (source.FileName.StartsWith("eve.Emg", StringComparison.Ordinal)) return ReadBlocks(source, bytes, hash);
            if (Formats.TryGetValue(source.FileName, out var format)) return ReadStrings(source, bytes, hash, format);
        }
        // WLRO 樣本獨立核對，僅使用同名、同長、同雜湊的配置。
        if (layout == null && header == 0 && width == null && !source.Synthetic &&
            IsWlro(source.FileName, bytes.Length, hash))
        {
            var name = Family(source.FileName);
            if (name == "eve.Emg") return ReadBlocks(source, bytes, hash);
            var profile = name switch
            {
                "Npc.dat" => new Format(138, 38, 12, new Slot("名稱", 0, 11)),
                "SceneData.Dat" => new Format(131, 0, 4, new Slot("場景文字", 2, 23)),
                _ => Formats[name]
            };
            return ReadStrings(source, bytes, hash, profile);
        }
        width ??= Candidate(source.FileName);
        if (layout != null)
        {
            if (!hash.Equals(layout.Sha256, StringComparison.OrdinalIgnoreCase) || layout.FileName != source.FileName || string.IsNullOrWhiteSpace(layout.FieldEvidence))
                throw new InvalidDataException("配置缺少證據或不屬於此檔。");
            if (layout.HeaderHex == null || layout.HeaderHex.Length > bytes.Length * 2) throw new InvalidDataException("檔頭長度無效。");
            var signature = Convert.FromHexString(layout.HeaderHex);
            if (!bytes.AsSpan().StartsWith(signature)) throw new InvalidDataException("檔頭不符。");
            header = signature.Length;
            width = layout.Width;
            encoding = layout.Encoding;
            if (layout.Count <= 0 || (long)layout.Count * layout.Width + header != bytes.Length)
                throw new InvalidDataException("筆數、尾端或檔案大小不符。");
            Bounds(layout.TextOffset, layout.TextLength, layout.Width);
            if (layout.IdOffset is int id)
            {
                Bounds(id, 4, layout.Width);
                if (string.IsNullOrWhiteSpace(layout.IdEvidence) || (id < layout.TextOffset + layout.TextLength && layout.TextOffset < id + 4))
                    throw new InvalidDataException("識別欄位缺少獨立依據或與文字重疊。");
            }
        }
        if (header < 0 || header >= bytes.Length || width is <= 0 or > 65536 || (width == null && header != 0))
            throw new InvalidDataException("檔頭或分段長度不合法。");
        if (width == null)
            return new(source, hash, bytes.Length, Version, header, null, bytes.Length - header, "Unknown", Proof.Unknown, null,
                [new(hash, Version, header, bytes.Length - header, null, null, Proof.Unknown, null, null, null)]);

        int stride = width.Value, count = (bytes.Length - header) / stride, tail = (bytes.Length - header) % stride;
        if (count > 100000) throw new InvalidDataException("分段超過十萬筆。");
        var codec = Codec(encoding);
        var rows = new List<EvidenceRow>();
        var ids = new HashSet<uint>();
        // 無結構證據時只定位可逆的原文字串片段，不指定欄位或 ID。
        var tokens = Hints.Select(t =>
        {
            try { return codec.GetBytes(t); } catch (EncoderFallbackException) { return Array.Empty<byte>(); }
        }).Where(t => t.Length > 0).ToArray();
        for (int i = 0; i < count; i++)
        {
            int offset = header + i * stride;
            var record = bytes.AsSpan(offset, stride);
            if (layout == null)
            {
                string? hint = null;
                int? position = null;
                foreach (var token in tokens)
                {
                    int hit = record.IndexOf(token);
                    if (hit < 0) continue;
                    hint = Decode(record.Slice(hit, token.Length), codec);
                    position = offset + hit;
                    break;
                }
                rows.Add(new(hash, Version, offset, stride, i, null, Proof.Hypothesis, hint, position, null));
                continue;
            }
            var text = Decode(record.Slice(layout.TextOffset, layout.TextLength), codec);
            uint? gameId = null;
            if (layout.IdOffset is int at)
            {
                gameId = BinaryPrimitives.ReadUInt32LittleEndian(record[at..]);
                if (!ids.Add(gameId.Value)) throw new InvalidDataException("識別碼重複，不能確立唯一映射。");
            }
            rows.Add(new(hash, Version, offset, stride, i, gameId, gameId != null ? Proof.FieldConfirmed :
                text.Length == 0 ? Proof.Unknown : Proof.FileTextConfirmed, text, offset + layout.TextOffset, offset + layout.IdOffset));
        }
        if (tail > 0) rows.Add(new(hash, Version, bytes.Length - tail, tail, null, null, Proof.Conflict, null, null, null));
        return new(source, hash, bytes.Length, Version, header, stride, tail, encoding,
            tail > 0 ? Proof.Conflict : layout == null ? Proof.Hypothesis : Proof.FieldConfirmed, layout, rows.ToArray());
    }

    public static FileComparison Compare(EvidenceReport left, byte[] a, EvidenceReport right, byte[] b)
    {
        if (Hash(a) != left.Sha256 || Hash(b) != right.Sha256 || Family(left.Source.FileName) != Family(right.Source.FileName))
            throw new InvalidDataException("來源雜湊或檔案類型不符。");
        ValidateProvenance(left.Source, left.Sha256);
        ValidateProvenance(right.Source, right.Sha256);
        int common = a.AsSpan().CommonPrefixLength(b);
        var same = left.Sha256 == right.Sha256;
        bool can = left.Source.KnownVersion && right.Source.KnownVersion && left.Source.Version == right.Source.Version &&
            left.Source.Synthetic == right.Source.Synthetic && left.Layout?.IdOffset != null && right.Layout?.IdOffset != null;
        var pairs = new List<EvidencePair>();
        if (can)
        {
            var index = right.Rows.ToDictionary(r => r.GameId!.Value);
            foreach (var x in left.Rows)
            {
                if (!index.TryGetValue(x.GameId!.Value, out var y)) continue;
                var differences = Enumerable.Range(0, Math.Max(x.Length, y.Length))
                    .Where(i => i >= x.Length || i >= y.Length || a[x.Offset + i] != b[y.Offset + i]).ToArray();
                pairs.Add(new(x.PhysicalIndex!.Value, y.PhysicalIndex!.Value, x.GameId.Value, differences));
            }
        }
        var candidates = left.Layout == null || right.Layout == null ? [] : left.Rows.Select(x => x.Text).Intersect(right.Rows.Select(x => x.Text)).OfType<string>()
            .Where(t => t.Length > 0).ToArray();
        return new(same, can, pairs.ToArray(), candidates, same ? null : common);
    }
}
