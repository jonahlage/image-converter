using System.Net.Http.Headers;

namespace ImageConverter.Tests;

internal static class ApiClient
{
    public static async Task<HttpResponseMessage> ConvertAsync(
        HttpClient client,
        byte[] bytes,
        string fileName,
        string? query = null)
    {
        using var content = new MultipartFormDataContent();
        var file = new ByteArrayContent(bytes);
        file.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
        content.Add(file, "file", fileName);
        var path = string.IsNullOrEmpty(query)
            ? "/image-converter/local/convert"
            : "/image-converter/local/convert?" + query;
        return await client.PostAsync(path, content);
    }

    public static async Task<HttpResponseMessage> ConvertBatchAsync(
        HttpClient client,
        IEnumerable<(byte[] Bytes, string FileName)> files,
        string? query = null)
    {
        using var content = new MultipartFormDataContent();
        foreach (var (bytes, fileName) in files)
        {
            var file = new ByteArrayContent(bytes);
            file.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
            content.Add(file, "files", fileName);
        }

        var path = string.IsNullOrEmpty(query)
            ? "/image-converter/local/convert/batch"
            : "/image-converter/local/convert/batch?" + query;
        return await client.PostAsync(path, content);
    }

    public static async Task<string?> AllowOriginAsync(HttpClient client, string origin)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, "/health");
        request.Headers.TryAddWithoutValidation("Origin", origin);
        var response = await client.SendAsync(request);
        response.EnsureSuccessStatusCode();
        return response.Headers.TryGetValues("Access-Control-Allow-Origin", out var values)
            ? values.Single()
            : null;
    }
}
