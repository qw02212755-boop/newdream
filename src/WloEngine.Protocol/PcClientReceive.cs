using System.Buffers.Binary;
using System.Security.Cryptography;

namespace WloEngine.Protocol;

/// <summary>僅供重組後的伺服器至客戶端串流離線驗證。不得據此啟用登入。</summary>
public static class PcClientReceive
{
    private const byte Mask = 0xad;
    private const ushort Signature = 0x44f4;
    private const int HeaderBytes = 4;

    // 每次只取一個 frame，呼叫者用畢須清除回傳資料。逾時或錯誤後捨棄此串流。
    public static async ValueTask<byte[]?> ReadAsync(Stream input, CancellationToken cancellationToken)
    {
        var header = new byte[HeaderBytes];
        if (await input.ReadAsync(header.AsMemory(0, 1), cancellationToken) == 0) return null;
        await input.ReadExactlyAsync(header.AsMemory(1), cancellationToken);
        Decode(header);
        if (BinaryPrimitives.ReadUInt16LittleEndian(header) != Signature)
            throw new InvalidDataException("非目標接收標頭。");
        int length = BinaryPrimitives.ReadUInt16LittleEndian(header.AsSpan(2));
        if (length == 0) throw new InvalidDataException("未確認空訊息語意。");
        var payload = new byte[length];
        try
        {
            await input.ReadExactlyAsync(payload, cancellationToken);
            Decode(payload);
            return payload;
        }
        catch
        {
            CryptographicOperations.ZeroMemory(payload);
            throw;
        }
    }

    private static void Decode(byte[] bytes)
    {
        for (int i = 0; i < bytes.Length; i++) bytes[i] ^= Mask;
    }
}
