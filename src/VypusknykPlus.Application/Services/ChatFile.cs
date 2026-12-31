namespace VypusknykPlus.Application.Services;

/// <summary>A file on its way into the chat, with the name its sender gave.</summary>
public record ChatUpload(Stream Content, string? Name, long Size);
public record StoredChatFile(string Key, string Name, long Size, string? PictureType);

/// <summary>What may be sent in the chat: pictures, documents, drawings for printing and archives with them.</summary>
public static class ChatFile
{
    public const int MaxSize = 10 * 1024 * 1024;
    /// <summary>The file with the fields around it.</summary>
    public const int RequestSize = MaxSize + 64 * 1024;
    /// <summary>For one conversation: nobody may fill the disk of the server.</summary>
    public const long MaxTotal = 300L * 1024 * 1024;
    private const int MaxName = 120;

    private static readonly HashSet<string> Allowed =
    [
        ".jpg", ".jpeg", ".png", ".webp", ".heic", ".heif", ".gif", ".tif", ".tiff",
        ".pdf", ".doc", ".docx", ".xls", ".xlsx", ".csv", ".txt", ".rtf", ".odt", ".ods", ".ppt", ".pptx",
        ".cdr", ".ai", ".eps", ".svg", ".psd", ".zip", ".rar", ".7z",
    ];

    /// <summary>The name without folders and invisible characters. Refuses kinds of files that are not in the list.</summary>
    public static string CleanName(string? name)
    {
        // Characters of direction can show "exe.pdf" instead of "fdp.exe"
        name = new string((name ?? "").Split('/', '\\')[^1]
            .Where(c => !char.IsControl(c) && char.GetUnicodeCategory(c) != System.Globalization.UnicodeCategory.Format).ToArray()).Trim();
        var extension = Path.GetExtension(name);
        if (!Allowed.Contains(extension.ToLowerInvariant()))
            throw new ArgumentException("Такий файл надіслати не можна. Підійдуть фото, PDF, Word, Excel, файли для друку або архів ZIP");
        var title = Path.GetFileNameWithoutExtension(name);
        if (title.Length == 0) title = "файл";
        return (title.Length > MaxName ? title[..MaxName] : title) + extension;
    }

    public static void CheckSize(long size)
    {
        if (size <= 0) throw new ArgumentException("Файл порожній");
        if (size > MaxSize) throw new ArgumentException($"Файл завеликий: можна до {MaxSize / 1024 / 1024} МБ");
    }
}
