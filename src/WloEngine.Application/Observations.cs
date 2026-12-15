using System.Globalization;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.VisualBasic.FileIO;

namespace WloEngine.Application;

public record Observation(string Kind, Dictionary<string, string> Fields, int Line = 1)
{
    public string this[string key] => Fields.GetValueOrDefault(key, "");
    public long? Number(string key) => long.TryParse(this[key], out var n) ? n : null;
    public string Key => JsonSerializer.Serialize(new[] { Kind, this["GameVersion"], this["ObservationType"], this["SampleId"] });
    public string Stage => this["RebirthCount"] == "" ? this["Rebirth"] : this["RebirthCount"];
    static readonly JsonSerializerOptions Labels = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
    public string Cohort => JsonSerializer.Serialize(new[]{Kind,this["GameVersion"],this["Build"],this["Region"],
        this["ObservationType"],this["TemplateId"],this["SubjectType"],Stage,this["RebirthStatus"],this["Class"],this["Element"]}, Labels);
}

public static class ObservationFile
{
    public static readonly string[] Kinds = ["PET", "CHARACTER", "LEVEL", "REBIRTH"];
    public static readonly Dictionary<string, string[]> Headers = Kinds.ToDictionary(k => k, k =>
    {
        using var reader = new StreamReader(typeof(ObservationFile).Assembly.GetManifestResourceStream($"PC_{k}_OBSERVATIONS")!);
        return reader.ReadToEnd().Trim().Split(',');
    });
    static readonly Regex Numeric = new(@"^((Initial|Current|Before|After|Cap)?(STR|CON|INT|WIS|AGI|HP|SP|ATK|MATK|DEF|MDEF|SPD)|SpringHP|SpringSP|Sequence|StatCap|Friendship|Rebirth(Count|Before|After)?|(Max|Initial)?Level(Before|After)?|CurrentExp(Before|After)|NextLevelRequired|ExpGained|CumulativeExp|(Unspent|Allocated)(Before|After)|PointsAwarded)$");
    static readonly Regex Secret = new(@"密碼|密码|帳號|账号|私鑰|憑證|password|passwd|api[_ -]?key|secret|token|private key|bearer |github_pat_|gh[pousr]_|://[^/ ]+@|[\w.]+@[\w.]+\.|(?:user(name)?|pwd|account)\s*[:=]", RegexOptions.IgnoreCase);

    public static Observation Validate(Observation row)
    {
        void Fail(string message) => throw new InvalidDataException($"第 {row.Line} 行／筆 {message}");
        foreach (var (k, v) in row.Fields)
        {
            if (!Headers[row.Kind].Contains(k) || v.Length > 512 || (k.EndsWith("Id") && v.Length > 128) || v.Any(char.IsControl) || Secret.IsMatch(v))
                Fail($"不允許的欄位或疑似私人資料 {k}");
            if (v != "" && Numeric.IsMatch(k) && (!long.TryParse(v, NumberStyles.None, CultureInfo.InvariantCulture, out var n)
                || n > 1_000_000_000_000_000 || (k.Contains("Level") && k != "NextLevelRequired" && n is < 1 or > 100000)))
                Fail($"{k} 數值無效");
        }
        if (string.IsNullOrWhiteSpace(row["SampleId"]) || string.IsNullOrWhiteSpace(row["GameVersion"])) Fail("缺少 SampleId 或 GameVersion");
        if (row["ObservationType"] is not ("" or "Unknown" or "Real" or "Synthetic" or "Custom")) Fail("觀測類型無效");
        if (row.Kind == "LEVEL" && (row.Number("LevelAfter") < row.Number("LevelBefore") ||
            row.Number("LevelBefore") > row.Number("MaxLevel") || row.Number("LevelAfter") > row.Number("MaxLevel"))) Fail("等級前後或上限矛盾");
        if (row["ObservedAt"] != "" && !DateTimeOffset.TryParse(row["ObservedAt"], CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out _)) Fail("時間無效");
        if (row["Rebirth"] != "" && row["RebirthCount"] != "" && row["Rebirth"] != row.Stage) Fail("轉生次數矛盾");
        return row;
    }

    public static Observation[] Parse(string kind, string text, bool json, IEnumerable<Observation> existing)
    {
        var keys = existing.Select(r => r.Key).ToHashSet();
        var rows = new List<Observation>();
        void Add(IEnumerable<KeyValuePair<string, string>> values, int line)
        {
            var map = new Dictionary<string, string>();
            foreach (var (k, v) in values)
                if (!map.TryAdd(k, v)) throw new InvalidDataException($"第 {line} 行／筆 重複欄位 {k}");
            var row = Validate(new(kind, map, line));
            if (!keys.Add(row.Key)) throw new InvalidDataException($"第 {line} 行／筆 重複樣本");
            rows.Add(row);
        }
        text = text.TrimStart('\uFEFF');
        if (json)
        {
            using var doc = JsonDocument.Parse(text);
            foreach (var item in doc.RootElement.EnumerateArray())
                Add(item.EnumerateObject().Select(p => KeyValuePair.Create(p.Name, p.Value.ValueKind switch
                {
                    JsonValueKind.Number or JsonValueKind.String or JsonValueKind.Null => p.Value.ToString(),
                    _ => throw new InvalidDataException($"第 {rows.Count + 1} 筆 須為純量")
                })), rows.Count + 1);
        }
        else
        {
            using var parser = new TextFieldParser(new StringReader(text)) { TrimWhiteSpace = false };
            parser.SetDelimiters(",");
            var header = parser.ReadFields() ?? throw new InvalidDataException("缺少標頭");
            if (header.Except(Headers[kind]).Any()) throw new InvalidDataException("第 1 行 標頭與樣板不符");
            while (!parser.EndOfData)
            {
                var line = (int)parser.LineNumber;
                string[] data;
                try { data = parser.ReadFields()!; }
                catch (MalformedLineException) { throw new InvalidDataException($"第 {line} 行 CSV 引號錯誤"); }
                if (data.Length != header.Length) throw new InvalidDataException($"第 {line} 行 欄數錯誤");
                Add(header.Zip(data, (k, v) => KeyValuePair.Create(k, v.StartsWith("'") && Dangerous(v[1..]) ? v[1..] : v)), line);
            }
        }
        return rows.Count > 0 ? rows.ToArray() : throw new InvalidDataException("無觀測資料");
    }
    static bool Dangerous(string s) => s.TrimStart().FirstOrDefault() is '=' or '+' or '-' or '@' or '\'' or '＝' or '＋' or '－' or '＠';
    static string Quote(string s) => "\"" + (Dangerous(s) ? "'" : "") + s.Replace("\"", "\"\"") + "\"";
    public static string Export(string kind, IEnumerable<Observation> data, bool json)
    {
        var rows = data.Where(x => x.Kind == kind);
        var header = Headers[kind];
        return json ? JsonSerializer.Serialize(rows.Select(x => x.Fields)) :
            string.Join(',', header) + "\r\n" + string.Join("\r\n", rows.Select(x => string.Join(',', header.Select(k => Quote(x[k])))));
    }
}
