using System.Text.Json.Nodes;
using TodoApi.Solo;
using Xunit;

namespace TodoApi.Tests;

/// Multi-device merge rules (d005 phase 0): per-field stamps, unknown-field
/// preservation, generic collections, no-op detection, delta responses.
public class SoloSyncMergeRulesTests
{
    private static JsonObject Obj(string json) => JsonNode.Parse(json)!.AsObject();

    [Fact]
    public void Settings_DifferentFieldsChangedOnTwoDevices_BothSurvive()
    {
        // Phone changed theme at 10:00, laptop changed work minutes at 11:00.
        var stored = Obj("""
            {"settings":{"theme":"dark","defaultWorkMinutes":25,
              "fieldUpdatedAt":{"theme":"2026-12-01T10:00:00Z","defaultWorkMinutes":"2026-01-01T00:00:00Z"}}}
            """);
        var laptop = Obj("""
            {"settings":{"theme":"light","defaultWorkMinutes":50,
              "fieldUpdatedAt":{"theme":"2026-01-01T00:00:00Z","defaultWorkMinutes":"2026-12-01T11:00:00Z"}}}
            """);

        var merged = SoloSnapshotMerger.Merge(stored, laptop);
        var settings = merged["settings"]!.AsObject();

        Assert.Equal("dark", (string?)settings["theme"]);
        Assert.Equal(50, (int?)settings["defaultWorkMinutes"]);
        Assert.Equal("2026-12-01T10:00:00.0000000Z", (string?)settings["fieldUpdatedAt"]!["theme"]);
    }

    [Fact]
    public void Settings_StaleDeviceSyncingLater_DoesNotRevertNewerField()
    {
        var stored = Obj("""
            {"settings":{"theme":"dark","fieldUpdatedAt":{"theme":"2026-12-01T10:00:00Z"}}}
            """);
        var stale = Obj("""
            {"settings":{"theme":"light","fieldUpdatedAt":{"theme":"1970-01-01T00:00:00Z"}}}
            """);

        var merged = SoloSnapshotMerger.Merge(stored, stale);

        Assert.Equal("dark", (string?)merged["settings"]!["theme"]);
    }

    [Fact]
    public void FieldStamps_FallBackToLegacyUpdatedAt()
    {
        // Stored by an old app version: no per-field stamps, doc-level updatedAt only.
        var stored = Obj("""{"settings":{"theme":"dark","updatedAt":"2026-12-01T10:00:00Z"}}""");
        var older = Obj("""
            {"settings":{"theme":"light","fieldUpdatedAt":{"theme":"2026-11-01T00:00:00Z"}}}
            """);
        var newer = Obj("""
            {"settings":{"theme":"light","fieldUpdatedAt":{"theme":"2026-12-02T00:00:00Z"}}}
            """);

        Assert.Equal("dark", (string?)SoloSnapshotMerger.Merge(stored, older)["settings"]!["theme"]);
        Assert.Equal("light", (string?)SoloSnapshotMerger.Merge(stored, newer)["settings"]!["theme"]);
    }

    [Fact]
    public void Projects_FieldLevel_RenameAndRecolorBothKept()
    {
        var stored = Obj("""
            {"projects":[{"clientId":"p1","name":"Read","color":"#111",
              "fieldUpdatedAt":{"name":"2026-12-01T10:00:00Z","color":"2026-01-01T00:00:00Z"}}]}
            """);
        var other = Obj("""
            {"projects":[{"clientId":"p1","name":"Old","color":"#f00",
              "fieldUpdatedAt":{"name":"2026-01-01T00:00:00Z","color":"2026-12-01T11:00:00Z"}}]}
            """);

        var project = SoloSnapshotMerger.Merge(stored, other)["projects"]!.AsArray().Single()!;

        Assert.Equal("Read", (string?)project["name"]);
        Assert.Equal("#f00", (string?)project["color"]);
    }

    [Fact]
    public void OldClient_NewerRecordWithoutNewField_KeepsTheField()
    {
        var stored = Obj("""
            {"journalEntries":[{"clientId":"j1","text":"hi","mood":"happy","updatedAt":"2026-12-01T10:00:00Z"}]}
            """);
        var oldApp = Obj("""
            {"journalEntries":[{"clientId":"j1","text":"hi!","updatedAt":"2026-12-01T12:00:00Z"}]}
            """);

        var entry = SoloSnapshotMerger.Merge(stored, oldApp)["journalEntries"]!.AsArray().Single()!;

        Assert.Equal("hi!", (string?)entry["text"]);
        Assert.Equal("happy", (string?)entry["mood"]);
    }

    [Fact]
    public void UnknownCollection_OfObjectsWithIds_MergesById()
    {
        var stored = Obj("""{"routines":[{"id":"r1","name":"Push"}]}""");
        var incoming = Obj("""{"routines":[{"id":"r2","name":"Pull"}]}""");

        var routines = SoloSnapshotMerger.Merge(stored, incoming)["routines"]!.AsArray();

        Assert.Equal(2, routines.Count);
    }

    [Fact]
    public void PartialSnapshot_LeavesOtherCollectionsAlone()
    {
        var stored = Obj("""
            {"settings":{"theme":"dark"},"pomodoros":[{"clientId":"a","startTime":"2026-12-01T10:00:00Z","durationMinutes":25}]}
            """);
        var delta = Obj("""
            {"pomodoros":[{"clientId":"b","startTime":"2026-12-01T11:00:00Z","durationMinutes":25}]}
            """);

        var merged = SoloSnapshotMerger.Merge(stored, delta);

        Assert.Equal("dark", (string?)merged["settings"]!["theme"]);
        Assert.Equal(2, merged["pomodoros"]!.AsArray().Count);
    }

    [Fact]
    public void SchemaVersion_NeverGoesBackwards()
    {
        var merged = SoloSnapshotMerger.Merge(Obj("""{"schemaVersion":2}"""), Obj("""{"schemaVersion":1}"""));
        Assert.Equal(2, (int?)merged["schemaVersion"]);
    }

    [Fact]
    public void SameContent_IgnoresEnvelopeNoise()
    {
        var stored = SoloSnapshotMerger.Merge(null, Obj("""{"settings":{"theme":"dark"},"installId":"phone"}"""));
        var resynced = SoloSnapshotMerger.Merge(stored, Obj("""{"installId":"laptop"}"""));

        Assert.True(SoloSnapshotMerger.SameContent(stored, resynced));
        Assert.False(SoloSnapshotMerger.SameContent(
            stored, SoloSnapshotMerger.Merge(stored, Obj("""{"settings":{"theme":"light"}}"""))));
    }

    [Fact]
    public void Corrections_OnlyContainWhatServerResolvedDifferently()
    {
        var stored = Obj("""
            {"journalEntries":[{"clientId":"j1","text":"newer","updatedAt":"2026-12-02T00:00:00Z"}]}
            """);
        var device = Obj("""
            {"journalEntries":[
              {"clientId":"j1","text":"older","updatedAt":"2026-12-01T00:00:00Z"},
              {"clientId":"j2","text":"new entry","updatedAt":"2026-12-03T00:00:00Z"}
            ]}
            """);

        var merged = SoloSnapshotMerger.Merge(stored, device);
        var corrections = SoloSnapshotMerger.Corrections(merged, device);

        var fixedEntries = corrections["journalEntries"]!.AsArray();
        Assert.Single(fixedEntries);
        Assert.Equal("newer", (string?)fixedEntries[0]!["text"]);
    }

    [Fact]
    public void Corrections_EmptyWhenDeviceWonEverything()
    {
        var device = Obj("""
            {"journalEntries":[{"clientId":"j1","text":"mine","updatedAt":"2026-12-03T00:00:00Z"}]}
            """);

        var merged = SoloSnapshotMerger.Merge(Obj("{}"), device);

        Assert.Empty(SoloSnapshotMerger.Corrections(merged, device));
    }
}
