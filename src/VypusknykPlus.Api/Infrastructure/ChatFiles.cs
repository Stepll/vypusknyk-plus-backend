using Microsoft.AspNetCore.Mvc;
using Microsoft.Net.Http.Headers;
using VypusknykPlus.Application.Services;

namespace VypusknykPlus.Api.Infrastructure;

public class ChatFileForm
{
    public IFormFile? File { get; set; }
    public string? Text { get; set; }
    /// <summary>From the bot: the same file as Telegram knows it, "photo" or "document".</summary>
    public string? FileId { get; set; }
    public string? Kind { get; set; }

    public ChatUpload Upload() => File is null ? throw new ArgumentException("Виберіть файл") : new(File.OpenReadStream(), File.FileName, File.Length);
}

/// <summary>Gives out a file of the chat. The caller has already checked that the person belongs to the conversation.</summary>
public class ChatFileResult(StoredChatFile file) : IActionResult
{
    public async Task ExecuteResultAsync(ActionContext context)
    {
        var response = context.HttpContext.Response;
        var disposition = new ContentDispositionHeaderValue(file.PictureType is null ? "attachment" : "inline");
        disposition.SetHttpFileName(file.Name);
        response.Headers.ContentDisposition = disposition.ToString();
        // Somebody else's file must never run as a page of our address
        response.ContentType = file.PictureType ?? "application/octet-stream";
        response.Headers.XContentTypeOptions = "nosniff";
        response.Headers.CacheControl = "private, max-age=86400";
        response.ContentLength = file.Size;
        try { await context.HttpContext.RequestServices.GetRequiredService<IPrivateFiles>().CopyToAsync(file.Key, response.Body, context.HttpContext.RequestAborted); }
        catch when (!response.HasStarted)
        {
            response.Clear(); // the answer about the error is not a file
            throw;
        }
    }
}
