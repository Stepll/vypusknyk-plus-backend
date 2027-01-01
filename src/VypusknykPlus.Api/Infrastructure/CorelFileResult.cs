using Microsoft.AspNetCore.Mvc;

namespace VypusknykPlus.Api.Infrastructure;

/// <summary>A CorelDRAW file. The browser saves it under a name that the admin panel gives</summary>
public class CorelFileResult(byte[] content) : FileContentResult(content, "application/vnd.corel-draw");
