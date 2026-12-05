using System.Net;
using System.Text;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Metadata.Profiles.Exif;
using SixLabors.ImageSharp.Metadata.Profiles.Iptc;

namespace ImageConverter.Tests;

public class MetadataTests : IClassFixture<ApiFactory>
{
    private readonly HttpClient _client;

    public MetadataTests(ApiFactory factory)
    {
        _client = factory.CreateClient();
    }

    [Fact]
    public async Task Source_jpeg_actually_contains_exif_iptc_xmp_and_icc()
    {
        var jpeg = SampleImages.TaggedJpeg(out var icc);
        using var image = Image.Load(jpeg);
        AssertHasSecrets(image, icc);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("true")]
    public async Task Default_strips_exif_iptc_and_xmp_but_keeps_icc(string? strip)
    {
        var jpeg = SampleImages.TaggedJpeg(out var icc);
        var query = strip is null
            ? "outputFormat=Jpeg&jpegQuality=95"
            : $"outputFormat=Jpeg&jpegQuality=95&stripMetadata={strip}";
        var response = await ApiClient.ConvertAsync(_client, jpeg, "tagged.jpg", query);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var bytes = await response.Content.ReadAsByteArrayAsync();
        using var image = Image.Load(bytes);
        Assert.Null(image.Metadata.ExifProfile);
        Assert.Null(image.Metadata.IptcProfile);
        Assert.Null(image.Metadata.XmpProfile);
        Assert.NotNull(image.Metadata.IccProfile);
        Assert.Equal(icc, image.Metadata.IccProfile!.ToByteArray());
        Assert.DoesNotContain(SampleImages.SecretSoftware, Encoding.ASCII.GetString(bytes), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Strip_metadata_false_keeps_exif_gps_iptc_and_xmp()
    {
        var jpeg = SampleImages.TaggedJpeg(out var icc);
        var response = await ApiClient.ConvertAsync(
            _client, jpeg, "tagged.jpg", "outputFormat=Jpeg&jpegQuality=95&stripMetadata=false");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var image = Image.Load(await response.Content.ReadAsByteArrayAsync());
        AssertHasSecrets(image, icc);
    }

    [Fact]
    public async Task Png_output_also_keeps_only_the_icc_profile()
    {
        var jpeg = SampleImages.TaggedJpeg(out var icc);
        var response = await ApiClient.ConvertAsync(
            _client, jpeg, "tagged.jpg", "outputFormat=Png");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var image = Image.Load(await response.Content.ReadAsByteArrayAsync());
        Assert.Null(image.Metadata.ExifProfile);
        Assert.Null(image.Metadata.IptcProfile);
        Assert.Null(image.Metadata.XmpProfile);
        Assert.NotNull(image.Metadata.IccProfile);
        Assert.Equal(icc, image.Metadata.IccProfile!.ToByteArray());
    }

    private static void AssertHasSecrets(Image image, byte[] icc)
    {
        var exif = image.Metadata.ExifProfile;
        Assert.NotNull(exif);
        Assert.True(exif!.TryGetValue(ExifTag.Software, out IExifValue<string>? software));
        Assert.Equal(SampleImages.SecretSoftware, software!.Value);
        Assert.True(exif.TryGetValue(ExifTag.GPSLatitudeRef, out IExifValue<string>? latitudeRef));
        Assert.Equal("N", latitudeRef!.Value);

        var captions = image.Metadata.IptcProfile?.GetValues(IptcTag.Caption);
        Assert.NotNull(captions);
        Assert.Contains(captions!, value => value.Value == SampleImages.SecretCaption);

        var xmp = image.Metadata.XmpProfile?.ToByteArray();
        Assert.NotNull(xmp);
        Assert.Contains(SampleImages.SecretTitle, Encoding.UTF8.GetString(xmp), StringComparison.Ordinal);

        Assert.NotNull(image.Metadata.IccProfile);
        Assert.Equal(icc, image.Metadata.IccProfile!.ToByteArray());
    }
}
