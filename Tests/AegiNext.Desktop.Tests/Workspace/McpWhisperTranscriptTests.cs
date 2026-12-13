using System.Text.Json;
using AegiNext.Core.Timing;
using AegiNext.Desktop.Automation;
using AegiNext.Mcp.Protocol;

namespace AegiNext.Desktop.Tests.Workspace;

public sealed class McpWhisperTranscriptTests
{
    [Fact]
    public async Task TokenOffsetsUseTheClipOriginAndExcludeWhisperControlTokens()
    {
        var transcript = await ReadAsync("""
            {"offsets":{"from":100,"to":2800},"text":" 第一段。 次の文 ",
             "tokens":[{"text":"[_BEG_]","p":0},
                       {"text":" 第一段。","offsets":{"from":20,"to":900},"p":0.5},
                       {"text":" 次の文 ","offsets":{"from":1200,"to":3100},"p":1},
                       {"text":"[_TT_280]","p":0}]}
            """);

        var segment = SegmentJson(transcript);
        Assert.Equal("第一段。 次の文", segment.GetProperty("text").GetString());
        Assert.Equal(Math.Log(0.5) / 2, segment.GetProperty("avgTokenLogprob").GetDouble(), 12);
        Assert.False(segment.GetProperty("needsReview").GetBoolean());
        Assert.Empty(segment.GetProperty("reviewReasons").EnumerateArray());
        var tokens = segment.GetProperty("tokens");
        Assert.Equal(2, tokens.GetArrayLength());
        Assert.Equal(" 第一段。", tokens[0].GetProperty("text").GetString());
        Assert.Equal(20_100_000, tokens[0].GetProperty("startTimeUs").GetInt64());
        Assert.Equal(20_900_000, tokens[0].GetProperty("endTimeUs").GetInt64());
        Assert.Equal(0.5, tokens[0].GetProperty("probability").GetDouble());
        Assert.Equal(" 次の文 ", tokens[1].GetProperty("text").GetString());
        Assert.Equal(21_200_000, tokens[1].GetProperty("startTimeUs").GetInt64());
        Assert.Equal(22_800_000, tokens[1].GetProperty("endTimeUs").GetInt64());
    }

    [Theory]
    [InlineData("0.1", "low_token_probability", true)]
    [InlineData("0", "low_token_probability", false)]
    [InlineData("null", "probability_unavailable", false)]
    [InlineData("1.2", "probability_unavailable", false)]
    public async Task ShortInputFlagsReviewSeparatelyFromProbability(string probability, string reason, bool hasAverage)
    {
        var transcript = await ReadAsync($$"""
            {"offsets":{"from":0,"to":1200},"text":"欢迎","tokens":[{"text":"欢","p":1},{"text":"迎","p":{{probability}}}]}
            """, new(12, 5));

        var segment = SegmentJson(transcript);
        Assert.True(segment.GetProperty("needsReview").GetBoolean());
        var reasons = segment.GetProperty("reviewReasons").EnumerateArray().Select(value => value.GetString()).ToArray();
        Assert.Equal(2, reasons.Length);
        Assert.Contains("short_context", reasons);
        Assert.Contains(reason, reasons);
        Assert.Equal(hasAverage, segment.TryGetProperty("avgTokenLogprob", out _));
        Assert.False(segment.GetProperty("tokens")[0].TryGetProperty("startTimeUs", out _));
    }

    [Theory]
    [InlineData(2_400_000, true)]
    [InlineData(3_000_000, false)]
    public async Task HighProbabilityCannotSuppressTheShortContextWarning(int durationUs, bool shortContext)
    {
        var transcript = await ReadAsync("""
            {"offsets":{"from":0,"to":1200},"text":"こんにちは","tokens":[{"text":"こんにちは","p":1}]}
            """, new(durationUs, 1_000_000));

        var segment = Assert.Single(transcript.Segments);
        Assert.Equal(0d, segment.AvgTokenLogprob);
        Assert.Equal(shortContext, segment.NeedsReview);
        Assert.Equal(shortContext ? ["short_context"] : Array.Empty<string>(), segment.ReviewReasons);
    }

    [Fact]
    public async Task UnreliableTimestampsAreOmittedWithoutInventingBoundaries()
    {
        var transcript = await ReadAsync("""
            {"offsets":{"from":100,"to":900},"text":"你好",
             "tokens":[{"text":"你","p":0.8,"offsets":{"from":120,"to":120}},
                       {"text":"好","p":0.9,"offsets":{"from":700,"to":200}}]}
            """);

        var segment = SegmentJson(transcript);
        Assert.False(segment.GetProperty("needsReview").GetBoolean());
        Assert.All(segment.GetProperty("tokens").EnumerateArray(), token =>
        {
            Assert.False(token.TryGetProperty("startTimeUs", out _));
            Assert.False(token.TryGetProperty("endTimeUs", out _));
        });
    }

    [Fact]
    public async Task InlinePreviewUsesSerializedByteCountAndKeepsWholeSegmentsAcrossInputBuffers()
    {
        var text = new string('字', 2500);
        var item = $$"""
            {"offsets":{"from":0,"to":1000},"text":"{{text}}","tokens":[{"text":"{{text}}","p":0.9}]}
            """;
        var transcript = await ReadAsync(string.Join(',', Enumerable.Repeat(item, 12)));
        Assert.Equal(12, transcript.Segments.Count);

        var detailed = transcript.TakeInlineSegments(true);
        var summary = transcript.TakeInlineSegments(false);
        Assert.NotEmpty(detailed);
        Assert.True(detailed.Count < summary.Count);
        Assert.All(summary, segment => Assert.Null(segment.Tokens));
        Assert.All(transcript.Segments, segment => Assert.Equal(text, Assert.Single(segment.Tokens!).Text));
        foreach (var preview in new[] { detailed, summary })
        {
            var actual = JsonSerializer.SerializeToUtf8Bytes(preview, McpJson.Options);
            Assert.True(actual.Length <= 128 * 1024);
            Assert.True(JsonSerializer.SerializeToUtf8Bytes(preview.Append(preview[0]), McpJson.Options).Length > 128 * 1024);
        }
    }

    [Fact]
    public async Task MismatchedTokensDoNotAttachConfidenceOrTimesToDifferentText()
    {
        var transcript = await ReadAsync("""
            {"offsets":{"from":0,"to":200},"text":"好","tokens":[{"text":"坏","p":1,"offsets":{"from":0,"to":200}}]}
            """);

        var segment = SegmentJson(transcript);
        Assert.Equal("好", segment.GetProperty("text").GetString());
        Assert.Empty(segment.GetProperty("tokens").EnumerateArray());
        Assert.False(segment.TryGetProperty("avgTokenLogprob", out _));
        Assert.Equal("probability_unavailable", Assert.Single(segment.GetProperty("reviewReasons").EnumerateArray()).GetString());
    }

    [Theory]
    [InlineData("{")]
    [InlineData("""{"result":{"language":"zh"},"transcription":[null]}""")]
    [InlineData("""{"result":{"language":"zh"},"transcription":[{"text":"缺少时间"}]}""")]
    [InlineData("""{"transcription":[]}""")]
    public async Task MalformedWhisperOutputIsReportedAsAnInvalidSpeechResult(string json)
    {
        var error = await Assert.ThrowsAsync<McpOperationException>(() => ParseAsync(json, new(3)));
        Assert.Equal("speech_result_invalid", error.Code);
    }

    private static JsonElement SegmentJson(McpSpeechTranscript transcript) =>
        JsonSerializer.SerializeToElement(Assert.Single(transcript.Segments), McpJson.Options);

    private static Task<McpSpeechTranscript> ReadAsync(string segment, MediaTime? duration = null) =>
        ParseAsync($$"""{"result":{"language":"zh"},"transcription":[{{segment}}]}""", duration ?? new(3));

    private static async Task<McpSpeechTranscript> ParseAsync(string json, MediaTime duration)
    {
        using var temporary = new TemporaryWorkbenchDirectory();
        var path = Path.Combine(temporary.Path, "whisper.json");
        await File.WriteAllTextAsync(path, json);
        var start = new MediaTime(20);
        return await McpWhisperOutput.ReadAsync(path, new(start, start + duration), CancellationToken.None);
    }
}
