using System.Buffers.Binary;

namespace ReviewOgiri.Api.Sharing;

/// <summary>登録可能なPNG・JPEG・WebPのヘッダーから、加工せず実寸を取得する。</summary>
internal static class ImageDimensions
{
    internal static (string Type, int Width, int Height)? Read(byte[] bytes)
    {
        var data = bytes.AsSpan();
        if (data.Length >= 24 && data[..8].SequenceEqual(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 }))
            return Valid("image/png", BinaryPrimitives.ReadInt32BigEndian(data[16..]), BinaryPrimitives.ReadInt32BigEndian(data[20..]));
        if (data.Length >= 30 && data[..4].SequenceEqual("RIFF"u8) && data.Slice(8, 4).SequenceEqual("WEBP"u8))
        {
            int UInt24(int offset) => bytes[offset] | bytes[offset + 1] << 8 | bytes[offset + 2] << 16;
            if (data.Slice(12, 4).SequenceEqual("VP8X"u8))
                return Valid("image/webp", UInt24(24) + 1, UInt24(27) + 1);
            if (data.Slice(12, 4).SequenceEqual("VP8 "u8) && data.Slice(23, 3).SequenceEqual(new byte[] { 157, 1, 42 }))
                return Valid("image/webp", BinaryPrimitives.ReadUInt16LittleEndian(data[26..]) & 0x3fff,
                    BinaryPrimitives.ReadUInt16LittleEndian(data[28..]) & 0x3fff);
            if (data.Slice(12, 4).SequenceEqual("VP8L"u8) && data[20] == 0x2f)
                return Valid("image/webp", 1 + (data[21] | (data[22] & 0x3f) << 8),
                    1 + ((data[22] >> 6) | data[23] << 2 | (data[24] & 0x0f) << 10));
        }
        if (data.Length >= 4 && data[0] == 0xff && data[1] == 0xd8)
        {
            var offset = 2;
            while (offset + 4 <= data.Length)
            {
                if (data[offset++] != 0xff) break;
                while (offset < data.Length && data[offset] == 0xff) offset++;
                if (offset >= data.Length) break;
                var marker = data[offset++];
                if (marker is 0xd9 or 0xda) break;
                if (marker is 0x01 or >= 0xd0 and <= 0xd7) continue;
                if (offset + 2 > data.Length) break;
                var length = BinaryPrimitives.ReadUInt16BigEndian(data[offset..]);
                if (length < 2 || offset + length > data.Length) break;
                if (length >= 7 && marker is 0xc0 or 0xc1 or 0xc2 or 0xc3 or 0xc5 or 0xc6 or 0xc7 or 0xc9 or 0xca or 0xcb or 0xcd or 0xce or 0xcf)
                    return Valid("image/jpeg", BinaryPrimitives.ReadUInt16BigEndian(data[(offset + 5)..]),
                        BinaryPrimitives.ReadUInt16BigEndian(data[(offset + 3)..]));
                offset += length;
            }
        }
        return null;
    }

    private static (string, int, int)? Valid(string type, int width, int height) =>
        width > 0 && height > 0 ? (type, width, height) : null;
}
