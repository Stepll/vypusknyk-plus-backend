namespace VypusknykPlus.Application.Services;

/// <summary>The real type of an uploaded picture by its first bytes: the declared type is whatever the sender wrote.</summary>
public static class ImageFile
{
    /// <summary>"image/jpeg", "image/png", "image/webp" or null. Leaves the stream at the start.</summary>
    public static async Task<string?> DetectAsync(Stream stream)
    {
        var head = new byte[12];
        var read = await stream.ReadAtLeastAsync(head, head.Length, throwOnEndOfStream: false);
        stream.Position = 0;
        return read < head.Length ? null : Detect(head);
    }

    public static string? Detect(ReadOnlySpan<byte> head) =>
        head.StartsWith((ReadOnlySpan<byte>)[0xFF, 0xD8, 0xFF]) ? "image/jpeg"
        : head.StartsWith((ReadOnlySpan<byte>)[0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]) ? "image/png"
        : head.StartsWith("RIFF"u8) && head[8..].StartsWith("WEBP"u8) ? "image/webp"
        : null;
}
