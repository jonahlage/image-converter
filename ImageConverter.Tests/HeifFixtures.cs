namespace ImageConverter.Tests;

internal static class HeifFixtures
{
    public static byte[] MarkedHeic() => Read("marked.heic");

    public static byte[] OrientedHeic() => Read("oriented.heic");

    public static byte[] WideHeic() => Read("wide.heic");

    public static byte[] PhotoHeif() => Read("photo.heif");

    private static byte[] Read(string name) =>
        File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Fixtures", name));
}
