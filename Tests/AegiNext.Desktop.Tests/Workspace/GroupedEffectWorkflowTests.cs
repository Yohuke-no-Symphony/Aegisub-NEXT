using System.Collections.Immutable;
using AegiNext.Core.Effects;
using AegiNext.Core.Projects;

namespace AegiNext.Desktop.Tests.Workspace;

/// <summary>Verify the batch transactions and failure atomicity when applying scripts for asynchronous applications on the workbench.</summary>
[Collection("Workspace session")]
public sealed class GroupedEffectWorkflowTests
{
    /// <summary>Batch generate the range and commit it to the track. Then, restore the snapshot before applying the change.</summary>
    [Fact]
    public async Task WorkbenchBatchApplicationCommitsAllGeneratedRangesAndTracksWithOneUndo()
    {
        var document = Document("AB", "CD", "Unselected");
        await using var context = new WorkspaceSessionTestContext(document);
        await context.InitializeAsync();
        var session = context.Session;
        Assert.True(session.SelectSubtitleRows(document.Subtitles[0].Id, document.Subtitles.Take(2).Select(line => line.Id)));

        await session.EffectScripts.ApplyAsync(Source("current", "grapheme"));

        var applied = context.Editor.Snapshot;
        Assert.Null(session.LastError);
        Assert.False(session.IsProjectBusy);
        for (var index = 0; index < 2; index++)
        {
            var line = applied.Subtitles[index];
            Assert.Empty(line.AnimationRanges);
            Assert.Empty(applied.Layers[index].Tracks);
            var instance = Assert.Single(applied.Layers[index].Effects);
            var plan = EffectScriptCompiler.CompileInstance(EffectScriptParser.Parse(instance.Source), instance, applied.Layers[index], line);
            Assert.Equal(2, plan.Ranges.Length);
        }
        Assert.Same(document.Subtitles[2], applied.Subtitles[2]);
        Assert.Same(document.Layers[2], applied.Layers[2]);
        Assert.Equal("Add effect instances", context.Editor.UndoLabel);
        Assert.True(context.Editor.Undo());
        Assert.Same(document, context.Editor.Snapshot);
        Assert.False(context.Editor.CanUndo);
        Assert.True(context.Editor.Redo());
        Assert.Same(applied, context.Editor.Snapshot);
    }

    /// <summary>When the subsequent target range exceeds the limit, the areas or tracks prepared for the previous targets will not be committed.</summary>
    [Fact]
    public async Task LaterTargetFailureLeavesNoGeneratedRangesTracksOrUndoEntry()
    {
        var document = Document("ABCD", "A");
        await using var context = new WorkspaceSessionTestContext(document);
        await context.InitializeAsync();
        var session = context.Session;
        Assert.True(session.SelectSubtitleRows(document.Subtitles[0].Id, document.Subtitles.Select(line => line.Id)));

        await Assert.ThrowsAsync<EffectScriptException>(() => session.EffectScripts.ApplyAsync(Source("range(2, 2)", "grapheme")));

        Assert.Same(document, context.Editor.Snapshot);
        Assert.False(context.Editor.CanUndo);
        Assert.False(session.IsProjectBusy);
        Assert.All(context.Editor.Snapshot.Subtitles, line => Assert.Empty(line.AnimationRanges));
        Assert.All(context.Editor.Snapshot.Layers, layer => Assert.Empty(layer.Tracks));
    }

    private static string Source(string target, string unit)
    {
        return $$"""
            effect "grouped-workflow" version 3
            short-clip compress
            scope letters {{target}}
                unit {{unit}}
                stagger 50ms
                segment pulse fixed 100ms pingpong
                    at 0 scale base power(2)
                    at 1 scale factor(1.25, 1.25)
                end
                segment rest flex 1
                end
            end
            """;
    }

    private static ProjectDocument Document(params string[] texts)
    {
        var lines = texts.Select((text, index) => new SubtitleLine
        {
            Text = text, Start = new(index * 3), End = new(index * 3 + 2)
        }).ToImmutableArray();
        return new()
        {
            Subtitles = lines,
            Layers = lines.Select(line => new ProjectLayer { SubtitleId = line.Id, Start = line.Start, End = line.End }).ToImmutableArray()
        };
    }
}
