using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Logging.Abstractions;
using TodoApi.Services;
using Xunit;

namespace TodoApi.Tests;

public class ContentPackStoreTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "cps-" + Guid.NewGuid().ToString("N"));
    private readonly ContentPackStore _store;

    public ContentPackStoreTests()
    {
        Directory.CreateDirectory(_root);
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["Content:Root"] = _root })
            .Build();
        _store = new ContentPackStore(config, new FakeEnv(), NullLogger<ContentPackStore>.Instance);
    }

    public void Dispose()
    {
        try { Directory.Delete(_root, recursive: true); } catch { }
    }

    private void Write(string rel, string text)
    {
        var path = Path.Combine(_root, rel);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
    }

    private void WriteRepo(int version = 1)
    {
        Write("packs/room_lab/audio/lab_1.MP3", "audio");
        Write("packs/room_lab/images/lab_1.gif", "gif");
        Write("packs/room_lab/pack.json", "{}");
        Write("packs/room_lab/audio/unlisted.MP3", "secret");
        Write(".git/config", "[remote]");
        Write("tools/build_manifest.py", "print()");
        Write("manifest.json", $$"""
            {"schema":1,"generated":"2026-12-24T00:00:00+00:00","packs":[
              {"id":"room_lab","version":{{version}},"title":"Lab","files":[
                {"path":"packs/room_lab/audio/lab_1.MP3","size":5,"sha256":"x"},
                {"path":"packs/room_lab/images/lab_1.gif","size":3,"sha256":"y"}],
               "tracks":[],"images":[]}]}
            """);
    }

    [Fact]
    public void Manifest_IsPassedThrough()
    {
        WriteRepo();
        var pack = _store.Manifest()["packs"]!.AsArray().Single()!;
        Assert.Equal("room_lab", pack["id"]!.GetValue<string>());
        Assert.Equal(1, pack["version"]!.GetValue<int>());
    }

    [Fact]
    public void Manifest_IsReReadAfterAPull()
    {
        WriteRepo(version: 1);
        Assert.Equal(1, _store.Manifest()["packs"]![0]!["version"]!.GetValue<int>());

        WriteRepo(version: 2);
        File.SetLastWriteTimeUtc(Path.Combine(_root, "manifest.json"), DateTime.UtcNow.AddMinutes(1));
        Assert.Equal(2, _store.Manifest()["packs"]![0]!["version"]!.GetValue<int>());
    }

    [Fact]
    public void Manifest_MissingOrBroken_IsEmpty()
    {
        Assert.Empty(_store.Manifest()["packs"]!.AsArray());
        Write("manifest.json", "not json");
        Assert.Empty(_store.Manifest()["packs"]!.AsArray());
    }

    [Fact]
    public void ResolveFile_ServesListedFiles()
    {
        WriteRepo();
        Assert.NotNull(_store.ResolveFile("packs/room_lab/audio/lab_1.MP3"));
        Assert.NotNull(_store.ResolveFile("packs/room_lab/images/lab_1.gif"));
    }

    [Theory]
    [InlineData(".git/config")]
    [InlineData("tools/build_manifest.py")]
    [InlineData("manifest.json")]
    [InlineData("packs/room_lab/pack.json")]
    [InlineData("packs/room_lab/audio/unlisted.MP3")]
    [InlineData("packs/room_lab/audio/../../../.git/config")]
    [InlineData("packs/room_lab/audio/LAB_1.mp3")]
    public void ResolveFile_RefusesEverythingElse(string path)
    {
        WriteRepo();
        Assert.Null(_store.ResolveFile(path));
    }

    [Fact]
    public void ResolveFile_ListedButMissingOnDisk_IsNull()
    {
        WriteRepo();
        File.Delete(Path.Combine(_root, "packs/room_lab/images/lab_1.gif"));
        Assert.Null(_store.ResolveFile("packs/room_lab/images/lab_1.gif"));
    }

    private sealed class FakeEnv : IWebHostEnvironment
    {
        public string WebRootPath { get; set; } = Path.GetTempPath();
        public IFileProvider WebRootFileProvider { get; set; } = new NullFileProvider();
        public string ApplicationName { get; set; } = "tests";
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
        public string ContentRootPath { get; set; } = Path.GetTempPath();
        public string EnvironmentName { get; set; } = "Test";
    }
}
