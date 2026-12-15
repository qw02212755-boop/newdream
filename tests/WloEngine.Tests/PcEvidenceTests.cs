using System.Text;
using WloEngine.Application;
using WloEngine.Infrastructure;
using Xunit;

namespace WloEngine.Tests;

public class PcEvidenceTests
{
    static readonly PcSource Main = new("Item.dat", "S1", "合成樣本", "TEST-A", "測試定義", true);
    static readonly PcSource Backup = Main with { FileName = "Item.dat.bak_orig", SourceId = "S2" };
    // 合成格式，2 位元組檔頭，兩筆 16 位元組紀錄，末兩位元組無語意。
    static byte[] Sample(byte last = 99)
    {
        byte[] data = new byte[34];
        data[0] = 0xfa; data[1] = 0xce;
        data[2] = 42; data[18] = 55;
        Encoding.UTF8.GetBytes("披風").CopyTo(data, 6);
        Encoding.UTF8.GetBytes("測試").CopyTo(data, 22);
        data[^1] = last;
        return data;
    }
    static PcLayout Layout(byte[] bytes, PcSource source) => new(PcEvidence.Hash(bytes), source.FileName,
        "FACE", 16, 2, "UTF-8", 4, 10, "合成文字位置", 0, "合成 ID 位置");
    static EvidenceReport Parse(PcSource src, byte[] data) => PcEvidence.Parse(src, data, Layout(data, src));

    [Fact]
    public void EvidenceIncludesProvenanceAndPhysicalLocation()
    {
        var bytes = Sample();
        var result = Parse(Main, bytes);
        var row = result.Rows[0];
        Assert.Equal(PcEvidence.Hash(bytes), row.Sha256);
        Assert.Equal(PcEvidence.Version, row.ParserVersion);
        Assert.Equal(0, row.PhysicalIndex);
        Assert.Equal(2, row.Offset);
        Assert.Equal(6, row.TextOffset);
        Assert.Equal(2, row.IdOffset);
        Assert.Equal(42u, row.GameId);
        Assert.Equal("披風", row.Text);
        Assert.Equal(Proof.FieldConfirmed, row.Status);
        Assert.Equal(0, result.Tail);
    }

    [Theory]
    [InlineData("Item.dat", 451)]
    [InlineData("Item.dat.bak_orig", 457)]
    [InlineData("Npc.dat", 148)]
    [InlineData("Skill.dat", 148)]
    [InlineData("Talk.dat", 292)]
    [InlineData("Mark.dat", 553)]
    public void AssumptionsNeverConfirmIds(string name, int width)
    {
        var bytes = new byte[width * 2 + 1];
        Encoding.UTF8.GetBytes("revive").CopyTo(bytes, width + 5);
        var report = PcEvidence.Parse(Main with { FileName = name }, bytes);
        Assert.Equal(width, report.Width);
        Assert.Equal(Proof.Conflict, report.Status);
        Assert.Equal(1, report.Tail);
        Assert.Null(report.Rows.Last().PhysicalIndex);
        Assert.Equal(Proof.Hypothesis, report.Rows[1].Status);
        Assert.Equal(width + 5, report.Rows[1].TextOffset);
        Assert.All(report.Rows, r => Assert.Null(r.GameId));
    }

    [Theory]
    [InlineData("eve.Emg")]
    [InlineData("eve.Emg.bak_warp4")]
    [InlineData("Formula.dat")]
    [InlineData("SceneData.Dat")]
    public void NoInventedMeaning(string file)
    {
        var row = Assert.Single(PcEvidence.Parse(Main with { FileName = file }, Sample()).Rows);
        Assert.Equal(Proof.Unknown, row.Status);
        Assert.Null(row.Text);
        Assert.Null(row.PhysicalIndex);
    }

    [Fact]
    public void EventCopiesCompareFullDigestWithoutInterpretation()
    {
        var a = Sample();
        var b = a.ToArray();
        var first = PcEvidence.Parse(Main with { FileName = "eve.Emg" }, a);
        var second = PcEvidence.Parse(Backup with { FileName = "eve.Emg.bak_warp4" }, b);
        var comparison = PcEvidence.Compare(first, a, second, b);
        Assert.True(comparison.SameHash);
        Assert.False(comparison.CanMatch);
        Assert.Empty(comparison.Pairs);
        b[^1]++;
        Assert.Throws<InvalidDataException>(() => PcEvidence.Compare(first, a, second, b));
    }

    [Fact]
    public void BadHeaderTruncationAndBounds()
    {
        var data = Sample();
        var layout = Layout(data, Main);
        foreach (var bad in new[]{layout with {HeaderHex="0000"},layout with {Width=0},
            layout with {TextOffset=int.MaxValue},layout with {IdOffset=-1},layout with {TextLength=13},
            layout with {IdOffset=4},layout with {IdEvidence=null},layout with {Encoding="unknown"}})
            Assert.Throws<InvalidDataException>(() => PcEvidence.Parse(Main, data, bad));
        Assert.Throws<InvalidDataException>(() => Parse(Main, data[..^1]));
        Assert.Throws<InvalidDataException>(() => PcEvidence.Parse(Main, [], null));
        Assert.Throws<InvalidDataException>(() => PcEvidence.Parse(Main, data, header: 34));
        Assert.Throws<InvalidDataException>(() => PcEvidence.Parse(Main with { FileName = "file.exe" }, data));
    }

    [Fact]
    public void BadEncodingAndPadding()
    {
        var data = Sample();
        data[15] = 5;
        Assert.Throws<InvalidDataException>(() => Parse(Main, data));
        data[15] = 0;
        data[6] = 0xff;
        Assert.Throws<DecoderFallbackException>(() => Parse(Main, data));
    }

    [Fact]
    public void Big5RoundTrip()
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        var data = Sample();
        Array.Clear(data, 6, 10); Array.Clear(data, 22, 10);
        Encoding.GetEncoding(950).GetBytes("測試").CopyTo(data, 6);
        var r = PcEvidence.Parse(Main, data, Layout(data, Main) with { Encoding = "Big5", IdOffset = null, IdEvidence = null });
        Assert.Equal(Proof.FileTextConfirmed, r.Rows[0].Status);
        Assert.Equal("測試", r.Rows[0].Text);
        Assert.Null(r.Rows[0].GameId);
    }

    [Fact]
    public void NoCrossSourceLayoutsOrDuplicateIds()
    {
        var data = Sample();
        Assert.Throws<InvalidDataException>(() => PcEvidence.Parse(Backup, data, Layout(data, Main)));
        Assert.Throws<InvalidDataException>(() => PcEvidence.Parse(Main, Sample(1), Layout(data, Main)));
        Assert.Throws<InvalidDataException>(() => PcEvidence.Compare(Parse(Main, data), data,
            Parse(Main with { FileName = "Npc.dat" }, data), data));
        data[18] = 42;
        Assert.Throws<InvalidDataException>(() => Parse(Main, data));
    }

    [Fact]
    public void MatchByIdDespiteReordering()
    {
        var a = Sample();
        var b = Sample(42);
        b = [.. b[..2], .. b[18..], .. b[2..18]];
        var diff = PcEvidence.Compare(Parse(Main, a), a, Parse(Backup, b), b);
        Assert.False(diff.SameHash);
        Assert.True(diff.CanMatch);
        Assert.Equal(1, diff.Pairs[0].RightIndex);
        Assert.Equal(15, Assert.Single(diff.Pairs[1].DifferentOffsets));
        Assert.Equal(2, diff.FirstDifference);
    }

    [Fact]
    public void NamesAndVersionsAreInsufficient()
    {
        var data = Sample();
        var a = Parse(Main, data);
        foreach (var src in new[]{Backup with {Version="UNKNOWN"},Backup with {Version="未知"},Backup with {VersionEvidence=null},
            Backup with {Version="TEST-B"},Backup with {Synthetic=false}})
        {
            var diff = PcEvidence.Compare(a, data, Parse(src, data), data);
            Assert.Empty(diff.Pairs);
            Assert.Contains("披風", diff.CandidateNames);
        }
        var textOnly = PcEvidence.Parse(Backup, data, Layout(data, Backup) with { IdOffset = null });
        Assert.Empty(PcEvidence.Compare(a, data, textOnly, data).Pairs);
    }

    [Fact]
    public void ReadOnlyIdempotentAndRetainsUnknownBytes()
    {
        var dir = Directory.CreateTempSubdirectory();
        try
        {
            var path = Path.Combine(dir.FullName, Main.FileName);
            var bytes = Sample();
            File.WriteAllBytes(path, bytes);
            var before = PcEvidence.Hash(File.ReadAllBytes(path));
            var store = new ResearchStore(dir.FullName);
            for (int i = 0; i < 2; i++) store.InspectFile(path, Main, Layout(bytes, Main));
            Assert.Equal(before, PcEvidence.Hash(File.ReadAllBytes(path)));
            var reopened = new ResearchStore(dir.FullName);
            var item = Assert.Single(reopened.EvidenceSources());
            var saved = reopened.Evidence(item.Key);
            Assert.Equal(bytes, saved.Bytes);
            Assert.Equal(99, saved.Bytes[saved.Report.Rows[1].Offset + 15]);
            Assert.Empty(reopened.Read());
            Assert.Throws<InvalidDataException>(() => store.InspectFile(path, Backup));
            Assert.Throws<InvalidDataException>(() => store.InspectFile(path, Main, Layout(bytes, Main) with { Count = 3 }));
            Assert.Single(store.EvidenceSources());
            store.InspectFile(path, Main with { SourceId = "S3" });
            Assert.Equal(2, store.EvidenceSources().Length);
        }
        finally { dir.Delete(true); }
    }

    [Theory]
    [InlineData("Talk.dat", 0)]
    [InlineData("Talk.dat.bak_copy", 0)]
    [InlineData("Item.dat", 1)]
    [InlineData("Item.dat.bak_orig", 2)]
    public void RejectKnownSyntheticEvenWhenRenamed(string name, int fixture)
    {
        var data = fixture == 0 ? new byte[292] : Sample()[..18];
        if (fixture == 0) Encoding.ASCII.GetBytes("revive").CopyTo(data, 0);
        else data[^1] = (byte)(fixture - 1);
        var source = Main with { FileName = name };
        var report = PcEvidence.Parse(source, data);
        var mislabeled = source with { Synthetic = false };
        Assert.Throws<InvalidDataException>(() => PcEvidence.Parse(mislabeled, data));
        Assert.Throws<InvalidDataException>(() => PcEvidence.Compare(report with { Source = mislabeled }, data, report, data));
        data[^1] ^= 0x40;
        Assert.False(PcEvidence.Misclassified(mislabeled, PcEvidence.Hash(data)));
    }

    [Fact]
    public void RejectedUploadDoesNotPersistAndSyntheticImportSurvivesRestart()
    {
        var directory = Directory.CreateTempSubdirectory();
        try
        {
            var store = new ResearchStore(directory.FullName);
            var sample = new byte[292];
            Encoding.ASCII.GetBytes("revive").CopyTo(sample, 0);
            var source = new PcSource("Talk.dat", "QA", "合成測試");
            Assert.Throws<InvalidDataException>(() => store.InspectUpload(sample, source, null, 0, null, "UTF-8"));
            Assert.Empty(store.EvidenceSources());
            var saved = store.InspectUpload(sample, source with { Synthetic = true }, null, 0, null, "UTF-8");
            var loaded = new ResearchStore(directory.FullName).Evidence(saved.Key);
            Assert.True(loaded.Report.Source.Synthetic);
            Assert.Equal(sample, loaded.Bytes);
            Assert.Null(Assert.Single(loaded.Report.Rows).GameId);
        }
        finally { directory.Delete(true); }
    }
}
