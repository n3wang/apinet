using System.Text.Json.Nodes;
using TodoApi.Solo;
using Xunit;

namespace TodoApi.Tests;

public class SoloSnapshotMergerTests
{
    [Fact]
    public void UnionsEarnedCardIds()
    {
        var existing = JsonNode.Parse("""{"earnedCardIds":["a","b"]}""")!;
        var incoming = JsonNode.Parse("""{"earnedCardIds":["b","c"]}""")!;
        var merged = SoloSnapshotMerger.Merge(existing, incoming);
        var ids = merged["earnedCardIds"]!.AsArray().Select(n => n!.GetValue<string>()).ToList();
        Assert.Equal(new[] { "a", "b", "c" }, ids);
    }

    [Fact]
    public void UpsertsByClientIdAndKeepsNewerUpdatedAt()
    {
        var existing = JsonNode.Parse("""
            {"pomodoros":[{"clientId":"1","minutes":10,"updatedAt":"2026-01-01T00:00:00Z"}]}
            """)!;
        var incoming = JsonNode.Parse("""
            {"pomodoros":[
              {"clientId":"1","minutes":20,"updatedAt":"2026-02-01T00:00:00Z"},
              {"clientId":"2","minutes":5,"updatedAt":"2026-02-01T00:00:00Z"}
            ]}
            """)!;
        var merged = SoloSnapshotMerger.Merge(existing, incoming);
        var list = merged["pomodoros"]!.AsArray();
        Assert.Equal(2, list.Count);
        var first = list.First(n => n!["clientId"]!.GetValue<string>() == "1")!.AsObject();
        Assert.Equal(20, first["minutes"]!.GetValue<int>());
    }

    [Fact]
    public void ExtraJsonKeysSurvive()
    {
        var existing = JsonNode.Parse("""{"futureField":1,"settings":{"theme":"dark"}}""")!;
        var incoming = JsonNode.Parse("""{"settings":{"theme":"light","updatedAt":"2026-03-01T00:00:00Z"},"brandNew":true}""")!;
        var merged = SoloSnapshotMerger.Merge(existing, incoming);
        Assert.Equal(1, merged["futureField"]!.GetValue<int>());
        Assert.True(merged["brandNew"]!.GetValue<bool>());
        Assert.Equal("light", merged["settings"]!["theme"]!.GetValue<string>());
    }

    [Fact]
    public void TwoDevicesEachAddOnePomodoro_CountsBothAndSumsToday()
    {
        var phone = JsonNode.Parse("""
            {
              "progress": {"totalPomodoroSessions":1,"dailySessionCount":{"2026-08-22":1},"totalPointsEarned":25,"availablePoints":25},
              "pomodoros":[{"clientId":"phone-1","startTime":"2026-08-22T12:00:00Z","durationMinutes":25}]
            }
            """)!;
        var laptop = JsonNode.Parse("""
            {
              "progress": {"totalPomodoroSessions":1,"dailySessionCount":{"2026-08-22":1},"totalPointsEarned":25,"availablePoints":25},
              "pomodoros":[{"clientId":"laptop-1","startTime":"2026-08-22T13:00:00Z","durationMinutes":25}]
            }
            """)!;
        var merged = SoloSnapshotMerger.Merge(phone, laptop);
        var list = merged["pomodoros"]!.AsArray();
        Assert.Equal(2, list.Count);
        Assert.Equal(2, merged["progress"]!["totalPomodoroSessions"]!.GetValue<int>());
        Assert.Equal(2, merged["progress"]!["dailySessionCount"]!["2026-08-22"]!.GetValue<int>());
        Assert.Equal(50, merged["progress"]!["totalPointsEarned"]!.GetValue<int>());
        Assert.Equal(50, merged["progress"]!["availablePoints"]!.GetValue<int>());
    }

    [Fact]
    public void UpsertsJournalEntriesByClientIdAndKeepsNewerUpdatedAt()
    {
        var existing = JsonNode.Parse("""
            {"journalEntries":[{"clientId":"j1","text":"first draft","updatedAt":"2026-01-01T00:00:00Z"}]}
            """)!;
        var incoming = JsonNode.Parse("""
            {"journalEntries":[
              {"clientId":"j1","text":"edited","updatedAt":"2026-02-01T00:00:00Z"},
              {"clientId":"j2","text":"new entry","updatedAt":"2026-02-01T00:00:00Z"}
            ]}
            """)!;
        var merged = SoloSnapshotMerger.Merge(existing, incoming);
        var list = merged["journalEntries"]!.AsArray();
        Assert.Equal(2, list.Count);
        var first = list.First(n => n!["clientId"]!.GetValue<string>() == "j1")!.AsObject();
        Assert.Equal("edited", first["text"]!.GetValue<string>());
    }

    [Fact]
    public void SequentialMergesKeepBothDevices()
    {
        var empty = new JsonObject();
        var afterPhone = SoloSnapshotMerger.Merge(empty, JsonNode.Parse("""
            {"pomodoros":[{"clientId":"phone-1","startTime":"2026-08-22T12:00:00Z","durationMinutes":15}]}
            """)!);
        var afterLaptop = SoloSnapshotMerger.Merge(afterPhone, JsonNode.Parse("""
            {"pomodoros":[{"clientId":"laptop-1","startTime":"2026-08-22T13:00:00Z","durationMinutes":25}]}
            """)!);
        Assert.Equal(2, afterLaptop["pomodoros"]!.AsArray().Count);
        Assert.Equal(2, afterLaptop["progress"]!["totalPomodoroSessions"]!.GetValue<int>());
        Assert.Equal(2, afterLaptop["progress"]!["dailySessionCount"]!["2026-08-22"]!.GetValue<int>());
    }
}
