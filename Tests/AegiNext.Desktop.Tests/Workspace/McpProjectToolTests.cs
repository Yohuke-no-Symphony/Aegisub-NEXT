using System.Globalization;
using System.Text.Json;
using AegiNext.Core.Projects;
using AegiNext.Desktop.Automation;
using AegiNext.Mcp.Protocol;

namespace AegiNext.Desktop.Tests.Workspace;

[Collection("Workspace session")]
public sealed class McpProjectToolTests
{
    private const string SOURCE = """
        effect "mcp-test" version 3
        short-clip compress
        var amount = 0.5
        scope clip current
            segment hold flex 1
                at 0 opacity factor(amount)
                at 1 opacity factor(amount)
            end
        end
        """;

    [Theory]
    [InlineData("placement", "anchor")]
    [InlineData("placement", "pivot")]
    [InlineData("placement", "offset")]
    [InlineData("referenceFrame", "origin")]
    [InlineData("referenceFrame", "size")]
    [InlineData("transform", "position")]
    [InlineData("transform", "scale")]
    public void ClipMaskInputSchemaDescribesVectorCoordinates(string groupName, string pointName)
    {
        var schema = Assert.Single(McpProjectTools.Definitions, tool => tool.Name == "set_clip_mask").InputSchema;
        var variants = schema.GetProperty("properties").GetProperty("mask").GetProperty("anyOf");
        var vector = Assert.Single(variants.EnumerateArray(), variant =>
            variant.GetProperty("properties").GetProperty("kind").GetProperty("const").GetString() == "VECTOR");
        var point = vector.GetProperty("properties").GetProperty(groupName).GetProperty("properties").GetProperty(pointName);
        if (point.TryGetProperty("$ref", out var reference))
        {
            var pointer = reference.GetString()!;
            Assert.StartsWith("#/", pointer, StringComparison.Ordinal);
            point = schema;
            foreach (var token in pointer[2..].Split('/'))
            {
                point = point.ValueKind == JsonValueKind.Array
                    ? point[int.Parse(token, CultureInfo.InvariantCulture)]
                    : point.GetProperty(token);
            }
        }

        var coordinates = point.GetProperty("properties");
        Assert.Equal("number", coordinates.GetProperty("x").GetProperty("type").GetString());
        Assert.Equal("number", coordinates.GetProperty("y").GetProperty("type").GetString());
    }

    [Fact]
    public async Task CascadingTrackDeletionRequiresAnExplicitFlagAndUpdatesAllProjections()
    {
        var line = new SubtitleLine { Text = "Kept until confirmed" };
        var source = CreateDocument(line);
        await using var context = new WorkspaceSessionTestContext(source);
        await context.InitializeAsync();
        var tools = new McpProjectTools();
        var trackId = ProjectTrack.DEFAULT_TRACK_ID;

        var confirmation = await Assert.ThrowsAsync<McpOperationException>(() =>
            InvokeAsync(tools, context, "delete_track", new { trackId, requestId = Guid.NewGuid() }));
        Assert.Equal("confirmation_required", confirmation.Code);
        Assert.Same(source, context.Editor.Snapshot);
        Assert.False(context.Editor.CanUndo);

        var result = await InvokeAsync(tools, context, "delete_track", new { trackId, deleteClips = true });

        Assert.Equal(1, result.Data.GetProperty("deletedClips").GetInt32());
        Assert.Empty(context.Session.ViewModel.Subtitles.Rows);
        Assert.Empty(context.Session.ViewModel.Timeline.Document!.Tracks);
        Assert.True(context.Editor.Undo());
        Assert.Same(source, context.Editor.Snapshot);
        Assert.Equal(line.Id, Assert.Single(context.Session.ViewModel.Subtitles.Rows).Id);
        Assert.False(context.Editor.CanUndo);
    }

    [Fact]
    public async Task PendingManualDraftBlocksAutomationWithoutCommittingTheDraft()
    {
        var line = new SubtitleLine { Text = "Original" };
        await using var context = new WorkspaceSessionTestContext(CreateDocument(line));
        await context.InitializeAsync();
        var row = Assert.Single(context.Session.ViewModel.Subtitles.Rows);
        row.Text = "Unfinished draft";

        var error = await Assert.ThrowsAsync<McpOperationException>(() =>
            InvokeAsync(new(), context, "add_track", new { name = "Automation" }));

        Assert.Equal("pending_draft", error.Code);
        Assert.Equal("Unfinished draft", row.Text);
        Assert.Equal("Original", Assert.Single(context.Editor.Snapshot.Subtitles).Text);
        Assert.False(context.Editor.CanUndo);
    }

    [Fact]
    public async Task AttachingInvalidEffectToOneTargetRejectsWholeEditAndValidEffectUpdatesTheTimeline()
    {
        var line = new SubtitleLine { Text = "Effect target" };
        var source = CreateDocument(line);
        await using var context = new WorkspaceSessionTestContext(source);
        await context.InitializeAsync();
        var tools = new McpProjectTools();

        await Assert.ThrowsAsync<McpOperationException>(() => InvokeAsync(tools, context, "add_effect",
            new { clipIds = new[] { line.Id, Guid.NewGuid() }, source = SOURCE }));
        Assert.Same(source, context.Editor.Snapshot);
        Assert.False(context.Editor.CanUndo);

        var added = await InvokeAsync(tools, context, "add_effect",
            new { clipIds = new[] { line.Id }, source = SOURCE, parameters = new { amount = "0.75" } });

        var effect = Assert.Single(Assert.Single(context.Session.ViewModel.Timeline.Document!.Layers).Effects);
        Assert.Equal(effect.Id, added.Data.GetProperty("effects")[0].GetProperty("effectId").GetGuid());
        Assert.Equal(0.75m, effect.Parameters["amount"].Number);
        Assert.True(context.Editor.Undo());
        Assert.Same(source, context.Editor.Snapshot);
        Assert.False(context.Editor.CanUndo);
    }

    [Fact]
    public async Task EditingBaseStylePreservesInlineOverrides()
    {
        var line = new SubtitleLine
        {
            Text = "AB", InlineSpans = [new(0, 1, new() { Bold = true })],
            Style = new() { FontFamily = "Test family", FontSize = 60 }
        };
        await using var context = new WorkspaceSessionTestContext(CreateDocument(line));
        await context.InitializeAsync();

        await InvokeAsync(new(), context, "edit_subtitle_style", new { subtitleId = line.Id, style = new { fontSize = 86 } });

        var updated = Assert.Single(context.Editor.Snapshot.Subtitles);
        Assert.Equal(86, updated.Style.FontSize);
        Assert.Equal(line.Style.FontFamily, updated.Style.FontFamily);
        Assert.Equal(line.InlineSpans, updated.InlineSpans);
        Assert.True(context.Editor.CanUndo);
    }

    [Fact]
    public async Task LibraryMutationChecksSeparateRevisionAndPublishesNewPreset()
    {
        await using var context = new WorkspaceSessionTestContext();
        await context.InitializeAsync();
        var tools = new McpProjectTools();
        var listing = await InvokeAsync(tools, context, "list_style_presets", new { });
        var initialRevision = listing.Data.GetProperty("libraryRevision").GetGuid();

        var created = await InvokeAsync(tools, context, "save_style_preset",
            new { expectedLibraryRevision = initialRevision, name = "Automation style", style = new { fontSize = 72 } });

        var presetId = created.Data.GetProperty("presetId").GetGuid();
        var preset = Assert.Single(context.Session.StyleLibrary.Snapshot.Presets);
        Assert.Equal(preset.Id, presetId);
        Assert.Equal(72, preset.Style.FontSize);
        Assert.NotEqual(initialRevision, created.Data.GetProperty("libraryRevision").GetGuid());
        Assert.False(context.Editor.CanUndo);
        var stale = await Assert.ThrowsAsync<McpOperationException>(() => InvokeAsync(tools, context, "delete_style_preset",
            new { expectedLibraryRevision = initialRevision, presetId }));
        Assert.Equal("library_changed", stale.Code);
        Assert.Same(preset, Assert.Single(context.Session.StyleLibrary.Snapshot.Presets));
    }

    [Fact]
    public async Task SubtitleImportAndExportUseExplicitConversionPolicyAndNeverOverwriteOutput()
    {
        await using var context = new WorkspaceSessionTestContext();
        await context.InitializeAsync();
        var tools = new McpProjectTools();
        var input = Path.Combine(context.DirectoryPath, "input.ass");
        var output = Path.Combine(context.DirectoryPath, "output.srt");
        await File.WriteAllTextAsync(input, "[Script Info]\nPlayResX: 1920\nPlayResY: 1080\n[Events]\n" +
            "Format: Layer, Start, End, Style, Name, MarginL, MarginR, MarginV, Effect, Text\n" +
            "Dialogue: 0,0:00:01.00,0:00:02.00,Default,,0,0,0,,{\\fax30}Imported cue\n");

        var confirmation = await Assert.ThrowsAsync<McpOperationException>(() => InvokeAsync(tools, context, "import_subtitles",
            new { path = input, format = "ass" }));
        Assert.Equal("conversion_confirmation_required", confirmation.Code);
        Assert.Contains("fax", confirmation.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Empty(context.Editor.Snapshot.Subtitles);

        await InvokeAsync(tools, context, "import_subtitles", new { path = input, format = "ass", acceptConversionLosses = true });
        Assert.Equal("Imported cue", Assert.Single(context.Editor.Snapshot.Subtitles).Text);

        await InvokeAsync(tools, context, "export_subtitles", new { path = output, format = "srt", acceptConversionLosses = true });
        Assert.Contains("Imported cue", await File.ReadAllTextAsync(output), StringComparison.Ordinal);
        var existing = await Assert.ThrowsAsync<McpOperationException>(() => InvokeAsync(tools, context, "export_subtitles",
            new { path = output, format = "srt", acceptConversionLosses = true }));
        Assert.Equal("output_exists", existing.Code);
    }

    private static ProjectDocument CreateDocument(SubtitleLine line) => new()
    {
        Subtitles = [line],
        Layers = [new() { Id = line.Id, SubtitleId = line.Id, Start = line.Start, End = line.End }]
    };

    private static Task<McpToolResult> InvokeAsync<T>(McpProjectTools tools, WorkspaceSessionTestContext context, string name, T arguments) =>
        tools.ExecuteAsync(context.Session, name, JsonSerializer.SerializeToElement(arguments, McpJson.Options), CancellationToken.None);
}
