using ImageConverter.API;

namespace ImageConverter.Tests;

public class ListenAddressTests
{
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void WithoutPort_keeps_the_host_urls(string? port)
    {
        Assert.Null(ListenAddress.FromPort(port));
    }

    [Theory]
    [InlineData("5000", "http://0.0.0.0:5000")]
    [InlineData("8080", "http://0.0.0.0:8080")]
    [InlineData(" 9090 ", "http://0.0.0.0:9090")]
    public void WithPort_binds_all_interfaces(string port, string expected)
    {
        Assert.Equal(expected, ListenAddress.FromPort(port));
    }

    [Theory]
    [InlineData("0")]
    [InlineData("65536")]
    [InlineData("-1")]
    [InlineData("abc")]
    [InlineData("8080abc")]
    public void InvalidPort_throws(string port)
    {
        var ex = Assert.Throws<InvalidOperationException>(() => ListenAddress.FromPort(port));
        Assert.Contains("PORT", ex.Message, StringComparison.Ordinal);
    }
}
