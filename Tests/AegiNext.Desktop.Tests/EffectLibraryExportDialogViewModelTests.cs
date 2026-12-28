using AegiNext.Application.EffectDesigns;
using AegiNext.Core.Effects;
using AegiNext.Desktop.EffectLibrary.Transfer;
using AegiNext.Export.Presets;

namespace AegiNext.Desktop.Tests;

/// <summary>Verify the selection of trees for saving snapshots, search capabilities, and retry limits for exports.</summary>
[Collection("Workspace session")]
public sealed class EffectLibraryExportDialogViewModelTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task FontExportChoiceIsFrozenAndPreservedThroughSearchAndRetries(bool excludeFonts)
    {
        var finish = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        EffectLibraryExportRequest? captured = null;
        await using var model = new EffectLibraryExportDialogViewModel(EffectLibraryExportDialogTestData.Snapshot(), (request, _) =>
        {
            captured = request;
            return finish.Task;
        });
        Assert.False(model.ExcludeFonts);
        Assert.False(model.CanChangeFontExport);
        model.StyleRoot.Children[0].IsChecked = true;
        Assert.True(model.CanChangeFontExport);
        model.ExcludeFonts = excludeFonts;
        model.SearchText = "no matching styles";
        Assert.True(model.CanChangeFontExport);
        var operation = model.ExportSelectedCommand.ExecuteAsync(null);
        try
        {
            Assert.False(model.CanChangeFontExport);
            model.ExcludeFonts = !excludeFonts;
            Assert.Equal(!excludeFonts, captured!.IncludeFonts);
            Assert.Equal(excludeFonts, model.ExcludeFonts);
        }
        finally
        {
            finish.TrySetResult(false);
            await operation;
        }
        Assert.True(model.CanChangeFontExport);
        Assert.Equal(excludeFonts, model.ExcludeFonts);
        using var reopened = new EffectLibraryExportDialogViewModel(EffectLibraryExportDialogTestData.Snapshot(), (_, _) => Task.FromResult(false));
        Assert.False(reopened.ExcludeFonts);
    }

    /// <summary>Every time you open it, no materials are selected by default, and the package format is used. The tree structure is expanded, and only the snapshot personal materials are included.</summary>
    [Fact]
    public void NewDialogStartsWithNoSelectionAndFourExpandedPersonalRoots()
    {
        var snapshot = EffectLibraryExportDialogTestData.Snapshot();
        using var model = new EffectLibraryExportDialogViewModel(snapshot, (_, _) => Task.FromResult(false));
        Assert.Equal(4, model.Roots.Count);
        Assert.All(model.Roots, root => Assert.True(root.IsExpanded));
        Assert.Equal(4, model.TotalCount);
        Assert.Equal(4, model.VisibleCount);
        Assert.Equal(0, model.SelectedCount);
        Assert.False(model.ExportSelectedCommand.CanExecute(null));
        Assert.True(model.SelectAllCommand.CanExecute(null));
        Assert.False(model.ClearSelectionCommand.CanExecute(null));
        Assert.False(model.ClearSearchCommand.CanExecute(null));
        Assert.Equal(EffectLibraryExportFormat.PACKAGE, model.SelectedFormat);
        Assert.Contains(model.ExportFormats, choice => choice.Format == EffectLibraryExportFormat.SOURCE);
        Assert.All(model.Roots.SelectMany(root => root.Children), node => Assert.False(node.IsChecked));
        Assert.Equal(snapshot.Styles.Presets.Select(preset => preset.Id), model.StyleRoot.Children.Select(node => node.Style!.Id));
        Assert.Equal(snapshot.Effects.Presets.Select(preset => preset.Id), model.EffectRoot.Children.Select(node => node.Effect!.Id));
        model.StyleRoot.IsChecked = true;
        using var reopened = new EffectLibraryExportDialogViewModel(snapshot, (_, _) => Task.FromResult(false));
        Assert.Equal(0, reopened.SelectedCount);
    }

    [Fact]
    public async Task EncapsulatedBlocksCanBeSelectedIndividuallyOrWithTheEntireLibrary()
    {
        var block = new EffectBlock { Name = "Opacity", Nodes = [new() { Kind = "at", Text = "at 0 opacity base" }] };
        var snapshot = EffectLibraryExportDialogTestData.Snapshot() with { Blocks = [block] };
        EffectLibraryExportRequest? exported = null;
        await using var model = new EffectLibraryExportDialogViewModel(snapshot, (request, _) =>
        {
            exported = request;
            return Task.FromResult(false);
        });
        model.SearchText = block.Name;
        var node = Assert.Single(model.Roots.SelectMany(root => root.Children), item => item.Block is not null);
        Assert.Equal(block.Name, node.Name);
        node.IsChecked = true;
        Assert.DoesNotContain(model.ExportFormats, choice => choice.Format == EffectLibraryExportFormat.SOURCE);
        model.SelectedFormat = EffectLibraryExportFormat.INDEPENDENT;
        await model.ExportSelectedCommand.ExecuteAsync(null);
        Assert.Equal(1, exported!.Count);
        Assert.Equal(block, Assert.Single(exported.Blocks));

        model.ClearSearchCommand.Execute(null);
        model.SelectedFormat = EffectLibraryExportFormat.PACKAGE;
        model.SelectAllCommand.Execute(null);
        await model.ExportSelectedCommand.ExecuteAsync(null);
        Assert.Equal(model.TotalCount, exported.Count);
        Assert.Equal(block, Assert.Single(exported.Blocks));
        Assert.NotEmpty(exported.Effects);
    }

    [Fact]
    public async Task EncodingPresetsRemainIndependentOfOtherKindsAndExportInSnapshotOrderAcrossSearches()
    {
        var snapshot = EffectLibraryExportDialogTestData.Snapshot();
        var first = new VideoExportPreset(snapshot.Styles.Presets[0].Id, "Zulu", new());
        var second = new VideoExportPreset(Guid.NewGuid(), "Alpha", new() { Quality = 18 });
        snapshot = snapshot with { ExportPresets = new() { Presets = [first, second] } };
        EffectLibraryExportRequest? exported = null;
        await using var model = new EffectLibraryExportDialogViewModel(snapshot, (request, _) =>
        {
            exported = request;
            return Task.FromResult(false);
        });

        model.EffectRoot.Children[0].IsChecked = true;
        model.SelectedFormat = EffectLibraryExportFormat.SOURCE;
        model.SearchText = "alpha";
        model.SelectedFormat = EffectLibraryExportFormat.PACKAGE;
        var presets = model.Roots[^1];
        Assert.Same(second, Assert.Single(presets.Children).ExportPreset);
        presets.IsChecked = true;
        Assert.Equal(EffectLibraryExportFormat.PACKAGE, model.SelectedFormat);
        model.SearchText = "zulu";
        presets.IsChecked = true;
        Assert.Equal(2, model.HiddenSelectedCount);
        Assert.False(model.CanChangeFontExport);
        await model.ExportSelectedCommand.ExecuteAsync(null);

        Assert.Empty(exported!.Styles);
        Assert.Single(exported.Effects);
        Assert.Equal(new[] { first, second }, exported.ExportPresets.ToArray());
        model.ClearSelectionCommand.Execute(null);
        model.SelectAllCommand.Execute(null);
        Assert.Equal(6, model.SelectedCount);
    }

    /// <summary>When styles and effects are shared through the Guid, they still represent different categories of choices. The search results do not match the original source code text.</summary>
    [Fact]
    public async Task StyleAndEffectWithTheSameGuidRemainIndependentAndSourceBodyIsNotSearched()
    {
        var snapshot = EffectLibraryExportDialogTestData.Snapshot();
        snapshot = snapshot with
        {
            Effects = snapshot.Effects with
            {
                Presets = snapshot.Effects.Presets.SetItem(0, snapshot.Effects.Presets[0] with { Id = snapshot.Styles.Presets[0].Id })
            }
        };
        EffectLibraryExportRequest? exported = null;
        await using var model = new EffectLibraryExportDialogViewModel(snapshot, (request, _) =>
        {
            exported = request;
            return Task.FromResult(false);
        });
        var style = model.StyleRoot.Children[0];
        var effect = model.EffectRoot.Children[0];
        style.IsChecked = true;
        Assert.False(effect.IsChecked);
        effect.IsChecked = true;
        Assert.Equal(2, model.SelectedCount);
        style.IsChecked = false;
        Assert.True(effect.IsChecked);
        model.SelectedFormat = EffectLibraryExportFormat.SOURCE;
        model.SearchText = "opacity";
        Assert.Equal(0, model.VisibleCount);
        Assert.Equal(1, model.HiddenSelectedCount);
        await model.ExportSelectedCommand.ExecuteAsync(null);
        Assert.Empty(exported!.Styles);
        Assert.Same(snapshot.Effects.Presets[0], Assert.Single(exported.Effects));
        Assert.Equal(EffectLibraryExportFormat.SOURCE, exported.Format);
    }

    /// <summary>Search for items that match both the display name and the DSL identity. The hidden selections are still counted in the total and exported.</summary>
    [Fact]
    public async Task CaseInsensitiveNameAndDslSearchRetainHiddenSelectionAndExportIt()
    {
        var snapshot = EffectLibraryExportDialogTestData.Snapshot();
        EffectLibraryExportRequest? exported = null;
        await using var model = new EffectLibraryExportDialogViewModel(snapshot, (request, _) =>
        {
            exported = request;
            return Task.FromResult(false);
        });
        model.StyleRoot.Children[0].IsChecked = true;
        model.SearchText = "GLOW-SCRIPT";
        var effect = Assert.Single(model.EffectRoot.Children);
        Assert.Empty(model.StyleRoot.Children);
        Assert.Equal("glow-script", effect.DslId);
        Assert.Equal(1, model.HiddenSelectedCount);
        effect.IsChecked = true;
        Assert.Equal(2, model.SelectedCount);
        Assert.Equal(1, model.HiddenSelectedCount);
        await model.ExportSelectedCommand.ExecuteAsync(null);
        Assert.Same(snapshot.Styles.Presets[0], Assert.Single(exported!.Styles));
        Assert.Same(snapshot.Effects.Presets[0], Assert.Single(exported.Effects));
        Assert.Equal(EffectLibraryExportFormat.PACKAGE, exported.Format);
        Assert.Equal(2, model.SelectedCount);
        model.SearchText = "sOfT";
        Assert.Equal(snapshot.Effects.Presets[1].Id, Assert.Single(model.EffectRoot.Children).Effect!.Id);
        Assert.Equal(2, model.HiddenSelectedCount);
        model.SearchText = "字幕";
        Assert.Single(model.StyleRoot.Children);
        Assert.Empty(model.EffectRoot.Children);
        Assert.Equal(1, model.HiddenSelectedCount);
    }

    /// <summary>Grouping only operates on the items that are currently visible. Clicking "Partial" will select all visible items. Selecting "Global" will clear both visible and hidden items.</summary>
    [Fact]
    public void GroupCheckStateIsDerivedFromVisibleLeavesAndPartialClickSelectsAllMatches()
    {
        using var model = new EffectLibraryExportDialogViewModel(EffectLibraryExportDialogTestData.Snapshot(), (_, _) => Task.FromResult(false));
        model.StyleRoot.Children[0].IsChecked = true;
        Assert.Null(model.StyleRoot.IsChecked);
        model.StyleRoot.IsChecked = false;
        Assert.True(model.StyleRoot.IsChecked);
        Assert.Equal(2, model.SelectedCount);
        model.SearchText = "compact";
        model.StyleRoot.IsChecked = false;
        Assert.False(model.StyleRoot.IsChecked);
        Assert.Equal(1, model.SelectedCount);
        Assert.Equal(1, model.HiddenSelectedCount);
        model.StyleRoot.IsChecked = true;
        Assert.Equal(2, model.SelectedCount);
        Assert.Equal(1, model.HiddenSelectedCount);
        model.SearchText = "missing";
        Assert.False(model.StyleRoot.CanSelect);
        Assert.False(model.EffectRoot.CanSelect);
        Assert.True(model.SelectAllCommand.CanExecute(null));
        Assert.True(model.ExportSelectedCommand.CanExecute(null));
        model.ClearSelectionCommand.Execute(null);
        Assert.Equal(0, model.SelectedCount);
        Assert.Equal(0, model.HiddenSelectedCount);
        Assert.False(model.ExportSelectedCommand.CanExecute(null));
    }

    /// <summary>Script source is available before selection. A selected style prevents source export even when hidden by search.</summary>
    [Fact]
    public void SourceFormatDependsOnAllSelectionsIncludingHiddenStyles()
    {
        using var model = new EffectLibraryExportDialogViewModel(EffectLibraryExportDialogTestData.Snapshot(), (_, _) => Task.FromResult(false));
        model.EffectRoot.Children[0].IsChecked = true;
        model.SelectedFormat = EffectLibraryExportFormat.SOURCE;
        model.SearchText = "glow-script";
        Assert.Equal(EffectLibraryExportFormat.SOURCE, model.SelectedFormat);
        model.SearchText = string.Empty;
        model.StyleRoot.Children[0].IsChecked = true;
        model.SearchText = "glow-script";
        Assert.Equal(EffectLibraryExportFormat.PACKAGE, model.SelectedFormat);
        Assert.DoesNotContain(model.ExportFormats, choice => choice.Format == EffectLibraryExportFormat.SOURCE);
        Assert.Throws<ArgumentException>(() => model.SelectedFormat = EffectLibraryExportFormat.SOURCE);
        model.ClearSelectionCommand.Execute(null);
        Assert.Contains(model.ExportFormats, choice => choice.Format == EffectLibraryExportFormat.SOURCE);
    }

    /// <summary>Select all the materials included in the search, and export them in the current format to fully preserve the snapshot.</summary>
    [Theory]
    [InlineData(EffectLibraryExportFormat.PACKAGE)]
    [InlineData(EffectLibraryExportFormat.INDEPENDENT)]
    public async Task SelectAllIncludesHiddenMaterialsAndExportsTheSavedSnapshotInTheCurrentFormat(EffectLibraryExportFormat format)
    {
        var snapshot = EffectLibraryExportDialogTestData.Snapshot();
        EffectLibraryExportRequest? exported = null;
        await using var model = new EffectLibraryExportDialogViewModel(snapshot, (request, _) =>
        {
            exported = request;
            return Task.FromResult(false);
        });
        model.EffectRoot.Children[0].IsChecked = true;
        model.SelectedFormat = format;
        model.SearchText = "does not match";
        model.SelectAllCommand.Execute(null);
        Assert.Equal(4, model.SelectedCount);
        Assert.Equal(4, model.HiddenSelectedCount);
        Assert.False(model.SelectAllCommand.CanExecute(null));
        Assert.Equal(format, model.SelectedFormat);
        await model.ExportSelectedCommand.ExecuteAsync(null);
        Assert.Equal(snapshot.Styles.Presets.ToArray(), exported!.Styles.ToArray());
        Assert.Equal(snapshot.Effects.Presets.ToArray(), exported.Effects.ToArray());
        Assert.Equal(format, exported.Format);
        Assert.Equal(format, model.SelectedFormat);
        model.ClearSelectionCommand.Execute(null);
        Assert.Equal(0, model.SelectedCount);
        Assert.Equal(0, model.HiddenSelectedCount);
        Assert.False(model.ExportSelectedCommand.CanExecute(null));
        Assert.True(model.SelectAllCommand.CanExecute(null));
    }

    [Theory]
    [InlineData(EffectLibraryExportFormat.PACKAGE)]
    [InlineData(EffectLibraryExportFormat.INDEPENDENT)]
    public async Task SwitchingFromSourceKeepsPersonalScriptsAndExcludesBuiltins(EffectLibraryExportFormat format)
    {
        var snapshot = EffectLibraryExportDialogTestData.Snapshot();
        EffectLibraryExportRequest? exported = null;
        await using var model = new EffectLibraryExportDialogViewModel(snapshot, (request, _) =>
        {
            exported = request;
            return Task.FromResult(false);
        });

        model.SelectedFormat = EffectLibraryExportFormat.SOURCE;
        model.SelectAllCommand.Execute(null);
        await model.ExportSelectedCommand.ExecuteAsync(null);
        Assert.Equal(EffectLibraryExportFormat.SOURCE, exported!.Format);
        Assert.Empty(exported.Styles);
        Assert.Equal(snapshot.Effects.Presets.Length + BuiltinEffectScripts.Templates.Length, exported.Effects.Length);

        model.SelectedFormat = format;
        Assert.Equal(snapshot.Effects.Presets.Length, model.SelectedCount);
        await model.ExportSelectedCommand.ExecuteAsync(null);
        Assert.Equal(format, exported.Format);
        Assert.Equal(snapshot.Effects.Presets.ToArray(), exported.Effects.ToArray());
        model.SelectedFormat = EffectLibraryExportFormat.SOURCE;
        Assert.Equal(snapshot.Effects.Presets.Length, model.SelectedCount);
    }

    /// <summary>Clearing the search only restores the complete tree structure. The hidden scripts, source code formats, and expanded states are retained.</summary>
    [Fact]
    public void ClearingSearchPreservesSelectionFormatAndExpansion()
    {
        using var model = new EffectLibraryExportDialogViewModel(EffectLibraryExportDialogTestData.Snapshot(), (_, _) => Task.FromResult(false));
        var effect = model.EffectRoot.Children[0];
        effect.IsChecked = true;
        model.SelectedFormat = EffectLibraryExportFormat.SOURCE;
        model.StyleRoot.IsExpanded = false;
        model.SearchText = "missing";
        Assert.Equal(0, model.VisibleCount);
        Assert.True(model.ClearSearchCommand.CanExecute(null));
        model.ClearSearchCommand.Execute(null);
        Assert.Equal(string.Empty, model.SearchText);
        Assert.False(model.HasSearchText);
        Assert.False(model.ClearSearchCommand.CanExecute(null));
        Assert.Equal(model.TotalCount, model.VisibleCount);
        Assert.True(effect.IsChecked);
        Assert.Equal(1, model.SelectedCount);
        Assert.Equal(0, model.HiddenSelectedCount);
        Assert.Equal(EffectLibraryExportFormat.SOURCE, model.SelectedFormat);
        Assert.False(model.StyleRoot.IsExpanded);
    }

    /// <summary>The selection of files was cancelled, and the selected files were not cleared. However, after an exception occurs locally, the same request can be retried and will succeed.</summary>
    [Fact]
    public async Task PickerCancellationAndExceptionsPreserveSelectionAndAllowRetry()
    {
        var attempts = 0;
        var completed = 0;
        await using var model = new EffectLibraryExportDialogViewModel(EffectLibraryExportDialogTestData.Snapshot(), (_, _) =>
        {
            attempts++;
            return attempts switch
            {
                1 => Task.FromResult(false),
                2 => Task.FromException<bool>(new IOException("Destination unavailable")),
                _ => Task.FromResult(true)
            };
        });
        model.Exported += (_, _) => completed++;
        model.StyleRoot.Children[0].IsChecked = true;
        await model.ExportSelectedCommand.ExecuteAsync(null);
        Assert.False(model.HasError);
        Assert.Equal(0, completed);
        await model.ExportSelectedCommand.ExecuteAsync(null);
        Assert.Contains("Destination unavailable", model.Error, StringComparison.Ordinal);
        Assert.Equal(1, model.SelectedCount);
        Assert.Equal(0, completed);
        Assert.True(model.ExportSelectedCommand.CanExecute(null));
        await model.ExportSelectedCommand.ExecuteAsync(null);
        Assert.Equal(3, attempts);
        Assert.Equal(1, completed);
        Assert.False(model.HasError);
        Assert.True(model.WasExported);
    }

    /// <summary>During the operation, input and commands are locked. Cancel the operation and wait for the late callback to clean up the situation. The operation is not considered successful yet.</summary>
    [Fact]
    public async Task ClosingCancelsAndWaitsForTheInFlightExportWithoutAcceptingALateSuccess()
    {
        var result = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var exported = 0;
        CancellationToken observed = default;
        await using var model = new EffectLibraryExportDialogViewModel(EffectLibraryExportDialogTestData.Snapshot(), (_, token) =>
        {
            observed = token;
            entered.TrySetResult();
            return result.Task;
        });
        model.Exported += (_, _) => exported++;
        try
        {
            var leaf = model.StyleRoot.Children[0];
            leaf.IsChecked = true;
            var operation = model.ExportSelectedCommand.ExecuteAsync(null);
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.True(model.IsBusy);
            Assert.False(model.CanInteract);
            Assert.False(model.SelectAllCommand.CanExecute(null));
            Assert.False(model.ClearSelectionCommand.CanExecute(null));
            Assert.False(model.ClearSearchCommand.CanExecute(null));
            model.SearchText = "changed";
            leaf.IsChecked = false;
            Assert.Equal(string.Empty, model.SearchText);
            Assert.True(leaf.IsChecked);
            var completion = model.Completion;
            model.Dispose();
            var disposal = model.DisposalCompletion;
            Assert.True(observed.IsCancellationRequested);
            Assert.False(completion.IsCompleted);
            Assert.False(disposal.IsCompleted);
            result.TrySetResult(true);
            await Task.WhenAll(operation, completion, disposal).WaitAsync(TimeSpan.FromSeconds(5));
            Assert.Equal(0, exported);
            Assert.False(model.WasExported);
            Assert.False(model.HasError);
            model.Dispose();
            Assert.Same(disposal, model.DisposalCompletion);
        }
        finally
        {
            result.TrySetResult(false);
        }
    }

    /// <summary>Empty libraries and pre-canceled requests cannot initiate export. Language updates do not affect selection, search, or formatting.</summary>
    [Fact]
    public void EmptyOrCancelledModelsDisableExportAndLanguageRefreshKeepsBusinessState()
    {
        using var empty = new EffectLibraryExportDialogViewModel(new(), (_, _) => Task.FromResult(true));
        Assert.False(empty.ExportSelectedCommand.CanExecute(null));
        Assert.False(empty.SelectAllCommand.CanExecute(null));
        Assert.True(empty.IsEmpty);
        empty.SelectedFormat = EffectLibraryExportFormat.SOURCE;
        Assert.False(empty.IsEmpty);
        Assert.Equal(BuiltinEffectScripts.Templates.Length, empty.TotalCount);
        Assert.True(empty.SelectAllCommand.CanExecute(null));
        Assert.False(empty.ExportSelectedCommand.CanExecute(null));
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();
        using var inactive = new EffectLibraryExportDialogViewModel(EffectLibraryExportDialogTestData.Snapshot(), (_, _) => Task.FromResult(true), cancelled.Token);
        Assert.False(inactive.CanInteract);
        Assert.False(inactive.SelectAllCommand.CanExecute(null));
        using var model = new EffectLibraryExportDialogViewModel(EffectLibraryExportDialogTestData.Snapshot(), (_, _) => Task.FromResult(false));
        model.EffectRoot.Children[0].IsChecked = true;
        model.SelectedFormat = EffectLibraryExportFormat.SOURCE;
        model.SearchText = "glow-script";
        var selected = Assert.Single(model.EffectRoot.Children);
        model.RefreshLanguage();
        Assert.Same(selected, Assert.Single(model.EffectRoot.Children));
        Assert.True(selected.IsChecked);
        Assert.Equal("glow-script", model.SearchText);
        Assert.Equal(EffectLibraryExportFormat.SOURCE, model.SelectedFormat);
    }
}
