using ReviewOgiri.Api.Sharing;

namespace ReviewOgiri.Api.Tests;

public class ImageDimensionsTests
{
    [Fact]
    public void JpegAndWebpHeaders_ReturnActualDimensions()
    {
        // JPEGはAPPセグメントの後にSOFがある場合も寸法を読み取れる。
        Assert.Equal(("image/jpeg", 1600, 900), ImageDimensions.Read(
            [0xff, 0xd8, 0xff, 0xe0, 0, 4, 1, 2, 0xff, 0xc2, 0, 7, 8, 3, 132, 6, 64]));
        var extended = Webp("VP8X");
        extended[24] = 63; extended[25] = 6; extended[27] = 131; extended[28] = 3;
        Assert.Equal(("image/webp", 1600, 900), ImageDimensions.Read(extended));
        var lossy = Webp("VP8 ");
        lossy[23] = 157; lossy[24] = 1; lossy[25] = 42;
        lossy[26] = 64; lossy[27] = 6; lossy[28] = 132; lossy[29] = 3;
        Assert.Equal(("image/webp", 1600, 900), ImageDimensions.Read(lossy));
        var lossless = Webp("VP8L");
        lossless[20] = 47; lossless[21] = 63; lossless[22] = 198; lossless[23] = 224;
        Assert.Equal(("image/webp", 1600, 900), ImageDimensions.Read(lossless));
    }

    [Fact]
    public void MissingOrTruncatedHeaders_AreRejected()
    {
        Assert.Null(ImageDimensions.Read([]));
        Assert.Null(ImageDimensions.Read([0xff, 0xd8, 0xff, 0xe0, 0xff, 0xff]));
        Assert.Null(ImageDimensions.Read(Webp("????")));
    }

    private static byte[] Webp(string kind)
    {
        var bytes = new byte[30];
        "RIFF"u8.CopyTo(bytes);
        "WEBP"u8.CopyTo(bytes.AsSpan(8));
        System.Text.Encoding.ASCII.GetBytes(kind).CopyTo(bytes, 12);
        return bytes;
    }
}
