using System.Buffers.Binary;
using System.Text;
using WloEngine.Application;
using Xunit;

namespace WloEngine.Tests;

public class Pc16Tests
{
    static readonly PcSource Source = new("Item.dat", "測試", "自行產生", Synthetic: true);

    [Fact]
    public void WlroRequiresExactFileIdentity()
    {
        const string hash = "c7e63508fa49c331018fdcdc4f317fb97bb9c33a62856d3c3b43784133c7a9f1";
        Assert.True(PcEvidence.IsWlro("Npc.Dat", 680340, hash));
        Assert.False(PcEvidence.IsWlro("Npc.Dat", 680341, hash));
        Assert.False(PcEvidence.IsWlro("Npc.Dat", 680340, hash[..63] + "0"));
        Assert.False(PcEvidence.IsWlro("Npc.Dat.bak", 680340, hash));
    }

    [Theory]
    [InlineData(131, 0, 4, 2, 23)]
    [InlineData(138, 38, 12, 0, 11)]
    [InlineData(457, 120, 9, 0, 21)]
    [InlineData(451, 114, 9, 146, 401)]
    [InlineData(292, 0, 3, 2, 257)]
    [InlineData(148, 21, 11, 66, 97)]
    [InlineData(148, 48, 12, 0, 21)]
    [InlineData(553, 258, 4, 261, 516)]
    public void ReverseWithinSlotAndPreservePhysicalIndex(int width, int marker, byte value, int start, int end)
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        var field = Encoding.GetEncoding(950).GetBytes("測試A");
        var data = new byte[width * 2];
        data[marker] = value;
        data[width + start] = (byte)field.Length;
        field.Reverse().ToArray().CopyTo(data, width + end - field.Length);
        var format = new PcEvidence.Format(width, marker, value, new PcEvidence.Slot("樣本", start, end));
        EvidenceReport Read(byte[] b) => PcEvidence.ReadStrings(Source, b, PcEvidence.Hash(b), format);
        var row = Assert.Single(Read(data).Rows);
        Assert.Equal("測試A", row.Text);
        Assert.Equal(width, row.Offset);
        Assert.Equal(width + end - field.Length, row.TextOffset);
        Assert.Equal(1, row.PhysicalIndex);
        Assert.Null(row.GameId);
        Assert.Equal(Proof.FileTextConfirmed, row.Status);
        Assert.Throws<InvalidDataException>(() => Read(data[..^1]));
        data[width + start + 1] = 1;
        Assert.Throws<InvalidDataException>(() => Read(data));
        data[width + start + 1] = 0;
        data[width + start] = 255;
        Assert.Throws<InvalidDataException>(() => Read(data));
    }

    [Fact]
    public void IncompleteCharacterDoesNotHideOtherSlot()
    {
        byte[] bytes = [1, 0, 0, 0, 0, 0, 0, 0, 1, 0, 0, 0xa4, 2, 0, 66, 65];
        var format = new PcEvidence.Format(8, 0, 1, new PcEvidence.Slot("甲", 0, 4), new PcEvidence.Slot("乙", 4, 8));
        var report = PcEvidence.ReadStrings(Source, bytes, PcEvidence.Hash(bytes), format);
        Assert.Equal(Proof.Conflict, report.Rows[0].Status);
        Assert.Null(report.Rows[0].Text);
        Assert.Equal("AB", report.Rows[1].Text);
        Assert.All(report.Rows, r => Assert.Null(r.GameId));
        // 相同檔名不啟用本批配置。
        Assert.Null(PcEvidence.Parse(Source with { Synthetic = false }, bytes).Rows[0].Text);
    }

    [Fact]
    public void EventDirectoryChecksBothEndsAndRepeatedMarker()
    {
        byte[] data = new byte[22 + 5 + 2 + 24];
        data[8] = 1;
        data[12] = 2;
        data[14] = data[22] = 5;
        data[16] = 22;
        data[20] = 5;
        data[27] = 1;
        EvidenceReport Read(byte[] b) => PcEvidence.ReadBlocks(Source with { FileName = "eve.Emg" }, b, PcEvidence.Hash(b));
        var report = Read(data);
        Assert.Equal(22, report.Rows[0].Offset);
        Assert.Equal(27, report.Rows[1].Offset);
        Assert.Null(report.Rows[1].PhysicalIndex);
        Assert.All(report.Rows, r => Assert.Null(r.GameId));
        Assert.DoesNotContain(report.Rows, r => r.Status == Proof.EventReferenceConfirmed);
        foreach (int at in new[] { 8, 14, 16, 20, 27 })
        {
            var bad = data.ToArray();
            bad[at]++;
            Assert.Throws<InvalidDataException>(() => Read(bad));
        }
        Assert.Throws<InvalidDataException>(() => Read(data[..^1]));
        BinaryPrimitives.WriteInt32LittleEndian(data.AsSpan(16), int.MaxValue);
        Assert.Throws<InvalidDataException>(() => Read(data));
    }
}
