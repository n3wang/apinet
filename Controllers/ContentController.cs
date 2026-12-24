using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.StaticFiles;
using TodoApi.Services;

namespace TodoApi.Controllers;

/// Downloadable content packs for the IRL Quest app, served from a git
/// clone of the irl_quest_content repo (see <see cref="ContentPackStore"/>).
/// The app's default CONTENT_BASE_URL is <c>{api}/api/content</c>: it reads
/// <c>manifest.json</c>, then each pack file by the path the manifest gives.
///
/// Public and read-only. To publish, push to the content repo and run
/// <c>make deploy-main</c>.
[ApiController]
[Route("api/content")]
public class ContentController : ControllerBase
{
    private static readonly FileExtensionContentTypeProvider ContentTypes = new();

    private readonly ContentPackStore _store;

    public ContentController(ContentPackStore store)
    {
        _store = store;
    }

    /// <summary>The pack list the app reads first.</summary>
    [HttpGet("manifest.json")]
    public IActionResult Manifest()
    {
        Response.Headers.CacheControl = "no-cache";
        return Content(_store.Manifest().ToJsonString(), "application/json");
    }

    /// <summary>One file of a pack, e.g. packs/room_lab/audio/lab_1.MP3.</summary>
    [HttpGet("packs/{**path}")]
    public IActionResult PackFile(string path)
    {
        var full = _store.ResolveFile($"packs/{path}");
        if (full == null) return NotFound();
        if (!ContentTypes.TryGetContentType(full, out var type))
        {
            type = "application/octet-stream";
        }
        // A changed pack gets a new version and its files new hashes; caching
        // a day is fine since the app checks hashes on download.
        Response.Headers.CacheControl = "public, max-age=86400";
        return PhysicalFile(full, type, enableRangeProcessing: true);
    }
}
