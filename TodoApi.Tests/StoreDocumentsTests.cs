using System.Text.Json.Nodes;
using TodoApi.Models;
using TodoApi.Services;
using Xunit;

namespace TodoApi.Tests;

public class StoreDocumentsTests
{
    [Theory]
    [InlineData("notes", true)]
    [InlineData("my_notes-2", true)]
    [InlineData("设置", true)]
    [InlineData("", false)]
    [InlineData("has space", false)]
    [InlineData("a/b", false)]
    [InlineData("../etc", false)]
    public void CollectionNames(string name, bool valid)
    {
        Assert.Equal(valid, StoreDocuments.IsValidCollection(name));
    }

    [Fact]
    public void CollectionName_TooLong_IsRejected()
    {
        Assert.True(StoreDocuments.IsValidCollection(new string('a', 100)));
        Assert.False(StoreDocuments.IsValidCollection(new string('a', 101)));
    }

    [Fact]
    public void Sanitize_StripsReservedKeys_KeepsNestedValues()
    {
        var body = JsonNode.Parse("""
            {"_id":"spoof","_createdAt":"x","_updatedAt":"y",
             "title":"hi","tags":["a",null],"meta":{"n":1,"ok":true},"empty":null}
            """);

        var clean = StoreDocuments.Sanitize(body)!;

        Assert.False(clean.ContainsKey("_id"));
        Assert.False(clean.ContainsKey("_createdAt"));
        Assert.False(clean.ContainsKey("_updatedAt"));
        Assert.Equal("hi", (string?)clean["title"]);
        Assert.Equal(2, clean["tags"]!.AsArray().Count);
        Assert.Equal(1, (int?)clean["meta"]!["n"]);
        Assert.True(clean.ContainsKey("empty"));
    }

    [Theory]
    [InlineData("[1,2]")]
    [InlineData("\"text\"")]
    [InlineData("42")]
    public void Sanitize_RejectsNonObjects(string json)
    {
        Assert.Null(StoreDocuments.Sanitize(JsonNode.Parse(json)));
    }

    [Fact]
    public void Sanitize_RejectsMissingBody()
    {
        Assert.Null(StoreDocuments.Sanitize(null));
    }

    [Fact]
    public void Merge_ReplacesTopLevelKeys_KeepsOthers()
    {
        var existing = (JsonObject)JsonNode.Parse("""{"a":1,"b":{"x":1}}""")!;
        var patch = (JsonObject)JsonNode.Parse("""{"b":{"y":2},"c":3}""")!;

        var merged = StoreDocuments.Merge(existing, patch);

        Assert.Equal(1, (int?)merged["a"]);
        Assert.Null(merged["b"]!["x"]);
        Assert.Equal(2, (int?)merged["b"]!["y"]);
        Assert.Equal(3, (int?)merged["c"]);
        Assert.Equal(1, (int?)existing["b"]!["x"]); // input untouched
    }

    [Fact]
    public void ToResponse_AddsMetaFields_OverStoredSpoofs()
    {
        var doc = new StoreDocument
        {
            Id = Guid.Parse("11111111-2222-3333-4444-555555555555"),
            Collection = "notes",
            Data = """{"title":"hi","_id":"spoof"}""",
            CreatedAt = new DateTime(2026, 12, 11, 10, 0, 0, DateTimeKind.Utc),
            UpdatedAt = new DateTime(2026, 12, 11, 11, 30, 0, DateTimeKind.Utc),
        };

        var response = StoreDocuments.ToResponse(doc);

        Assert.Equal("hi", (string?)response["title"]);
        Assert.Equal("11111111-2222-3333-4444-555555555555", (string?)response["_id"]);
        Assert.Equal("2026-12-11T10:00:00.000Z", (string?)response["_createdAt"]);
        Assert.Equal("2026-12-11T11:30:00.000Z", (string?)response["_updatedAt"]);
    }
}
