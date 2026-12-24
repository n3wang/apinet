using System.Text.Json.Nodes;

namespace TodoApi.Services;

/// Read-only view of the IRL Quest content packs: a git clone of the
/// irl_quest_content repo at <c>Content:Root</c>, updated by
/// <c>make deploy-main</c> (git pull).
///
/// The repo's committed <c>manifest.json</c> (built by its
/// tools/build_manifest.py) lists every pack file with its size and
/// SHA-256. apinet serves that manifest as-is and only the files it lists,
/// so <c>.git/</c>, tools and anything unlisted stay private.
public class ContentPackStore
{
    public const int ManifestSchema = 1;

    private readonly ILogger<ContentPackStore> _logger;
    private readonly object _cacheLock = new();
    private DateTime _cachedAt;
    private JsonObject? _manifest;
    private HashSet<string> _files = new(StringComparer.Ordinal);

    public ContentPackStore(IConfiguration config, IWebHostEnvironment env, ILogger<ContentPackStore> logger)
    {
        _logger = logger;
        var configured = config["Content:Root"];
        Root = Path.GetFullPath(string.IsNullOrWhiteSpace(configured)
            ? Path.Combine(env.ContentRootPath, "content_data")
            : configured);
    }

    public string Root { get; }
    private string ManifestPath => Path.Combine(Root, "manifest.json");

    /// The folder's manifest.json, or an empty pack list when it's missing
    /// or unreadable. Re-read whenever the file changes (after a pull).
    public JsonObject Manifest()
    {
        Refresh();
        lock (_cacheLock)
        {
            return (JsonObject)(_manifest ?? EmptyManifest()).DeepClone();
        }
    }

    /// Full path of a file the manifest lists (e.g.
    /// <c>packs/room_lab/audio/lab_1.MP3</c>), or null for anything else.
    public string? ResolveFile(string relativePath)
    {
        Refresh();
        lock (_cacheLock)
        {
            if (!_files.Contains(relativePath)) return null;
        }
        var full = Path.GetFullPath(Path.Combine(Root, relativePath));
        if (!full.StartsWith(Root + Path.DirectorySeparatorChar, StringComparison.Ordinal)) return null;
        return File.Exists(full) ? full : null;
    }

    private static JsonObject EmptyManifest() => new()
    {
        ["schema"] = ManifestSchema,
        ["generated"] = DateTime.UnixEpoch.ToString("yyyy-MM-ddTHH:mm:ssZ"),
        ["packs"] = new JsonArray(),
    };

    private void Refresh()
    {
        var stamp = File.Exists(ManifestPath) ? File.GetLastWriteTimeUtc(ManifestPath) : DateTime.MinValue;
        lock (_cacheLock)
        {
            if (stamp == _cachedAt && (_manifest != null || stamp == DateTime.MinValue)) return;
            _cachedAt = stamp;
            _manifest = null;
            _files = new HashSet<string>(StringComparer.Ordinal);
            if (stamp == DateTime.MinValue) return;
            try
            {
                if (JsonNode.Parse(File.ReadAllText(ManifestPath)) is not JsonObject manifest) return;
                _manifest = manifest;
                foreach (var pack in manifest["packs"] as JsonArray ?? [])
                {
                    foreach (var file in pack?["files"] as JsonArray ?? [])
                    {
                        if (file?["path"]?.GetValue<string>() is { } path) _files.Add(path);
                    }
                }
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Could not read content manifest {Path}", ManifestPath);
            }
        }
    }
}
