using ImageConverter.Service;

namespace ImageConverter.Tests;

public class OutputFileNameTests
{
    [Theory]
    [InlineData("photo.png", ".jpg", "photo.jpg")]
    [InlineData("report.final.tiff", ".png", "report_final.png")]
    [InlineData("../../etc/passwd.png", ".png", "passwd.png")]
    [InlineData("..\\..\\evil.png", ".webp", "evil.webp")]
    [InlineData("evil\"\r\n.png", ".png", "evil.png")]
    [InlineData("", ".png", "converted.png")]
    [InlineData("....png", ".bmp", "converted.bmp")]
    [InlineData("my file.png", ".jpg", "my_file.jpg")]
    public void Keeps_a_single_safe_segment(string uploaded, string extension, string expected)
    {
        Assert.Equal(expected, OutputFileName.Create(uploaded, extension));
    }

    [Fact]
    public void Truncates_long_names()
    {
        var uploaded = new string('a', 200) + ".png";
        var name = OutputFileName.Create(uploaded, ".png");
        Assert.Equal(OutputFileName.MaxBaseLength + ".png".Length, name.Length);
        Assert.EndsWith(".png", name, StringComparison.Ordinal);
        Assert.DoesNotContain(".", name[..^4], StringComparison.Ordinal);
    }
}
