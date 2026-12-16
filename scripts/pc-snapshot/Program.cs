using System.Text;
using System.Text.Json;
using WloEngine.Application;

Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
if (args.Length != 2) throw new ArgumentException("指定客戶端根目錄和全新庫外輸出目錄。");
var dest = Path.GetFullPath(args[1]);
if (Directory.Exists(dest)) throw new IOException("輸出已存在。");
var options = new JsonSerializerOptions { Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter() } };
var reports = new List<EvidenceReport>();
foreach (string line in File.ReadLines(Path.Combine(AppContext.BaseDirectory, "snapshot.csv")).Skip(1))
{
    var fields = line.Split(',');
    string file = fields[0];
    var bytes = File.ReadAllBytes(Path.Combine(args[0], "data", file));
    if (PcEvidence.Hash(bytes) != fields[1]) throw new InvalidDataException(file + " 版本不同。");
    var source = new PcSource(file, "WLOnline-8d9f5ee0", "本機靜態樣本");
    var report = PcEvidence.Snapshot(source, bytes);
    reports.Add(report);
}
Directory.CreateDirectory(dest);
foreach (var report in reports)
{
    Console.WriteLine($"{report.Source.FileName} {report.Width} {report.Rows.Length} " +
        string.Join(" ", report.Rows.GroupBy(r => r.Status).Select(g => $"{g.Key}={g.Count()}")));
    File.WriteAllText(Path.Combine(dest, report.Source.FileName + ".json"), JsonSerializer.Serialize(report, options));
}

namespace WloEngine.Application
{
    // 單獨編譯研究工具，沿用原有欄位和檢查，不變更正式匯入清單。
    public static partial class PcEvidence
    {
        internal static EvidenceReport Snapshot(PcSource source, byte[] bytes)
        {
            var hash = Hash(bytes);
            ValidateProvenance(source, hash);
            if (source.FileName == "eve.Emg") return ReadBlocks(source, bytes, hash);
            if (source.FileName == "Formula.dat") return Parse(source, bytes);
            Format format = source.FileName switch
            {
                "Npc.Dat" => new(138, 38, 12, new Slot("名稱", 0, 11)),
                "SceneData.Dat" => new(131, 0, 4, new Slot("名稱候選", 2, 23)),
                "Item.Dat" => Formats["Item.dat"],
                _ => Formats[source.FileName]
            };
            return ReadStrings(source, bytes, hash, format);
        }
    }
}
