using System.Collections.Immutable;
using System.Windows.Input;
using AegiNext.Desktop.I18n;
using AegiNext.Desktop.Shortcuts;
using AegiNext.Desktop.Styling;
using AegiNext.Desktop.Workspace;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using CommunityToolkit.Mvvm.Input;

namespace AegiNext.Desktop.Controls.Common;

internal sealed class SubtitleAuditionMenu : IDisposable
{
    private static readonly WorkbenchCommand[] auditionCommands =
    [
        WorkbenchCommand.AUDITION_BEFORE_SUBTITLE,
        WorkbenchCommand.AUDITION_AFTER_SUBTITLE,
        WorkbenchCommand.AUDITION_SUBTITLE_BEGIN,
        WorkbenchCommand.AUDITION_SUBTITLE,
        WorkbenchCommand.AUDITION_SUBTITLE_END
    ];

    private readonly WorkbenchSession session;
    private readonly ICommand auditionAvailability;
    private readonly IDisposable titleBinding;
    private readonly List<IDisposable> labelBindings = [];
    private readonly List<(WorkbenchCommand Id, MenuItem Item, AsyncRelayCommand Command)> entries = [];
    private ImmutableArray<ShortcutBinding> displayedBindings;
    private Guid projectId;
    private Guid? clipId;

    internal SubtitleAuditionMenu(WorkbenchSession session, string name)
    {
        this.session = session;
        Item = new() { Name = name, IsEnabled = false, Icon = WorkbenchIcon.Create("SubtitleActions") };
        titleBinding = Item.Bind(HeaderedSelectingItemsControl.HeaderProperty,
            Localization.Observe("Workbench.SubtitleActions").ToBinding());
        foreach (var id in auditionCommands)
        {
            var command = new AsyncRelayCommand(() => clipId is { } target
                ? session.AuditionSubtitleClipAsync(id, projectId, target) : Task.CompletedTask,
                CanAudition, AsyncRelayCommandOptions.AllowConcurrentExecutions);
            var item = new MenuItem { Command = command, Icon = WorkbenchIcon.Create(id.ToString()) };
            entries.Add((id, item, command));
            Item.Items.Add(item);
        }
        RefreshShortcuts();

        auditionAvailability = session.ViewModel.GetCommand(WorkbenchCommand.AUDITION_SUBTITLE);
        auditionAvailability.CanExecuteChanged += OnAuditionAvailabilityChanged;
    }

    internal MenuItem Item { get; }

    internal void Refresh(Guid? layerId)
    {
        clipId = layerId;
        projectId = session.DocumentSnapshot.Id;
        RefreshShortcuts();
        RefreshAvailability();
    }

    private bool CanAudition() => clipId is { } id && session.CanAuditionSubtitleClip(projectId, id);

    private void OnAuditionAvailabilityChanged(object? sender, EventArgs e) => RefreshAvailability();

    private void RefreshAvailability()
    {
        Item.IsEnabled = CanAudition();
        foreach (var entry in entries)
        {
            entry.Command.NotifyCanExecuteChanged();
        }
    }

    private void RefreshShortcuts()
    {
        var bindings = session.Preferences.ShortcutBindings;
        if (bindings == displayedBindings)
        {
            return;
        }

        ReleaseLabelBindings();
        displayedBindings = bindings;
        foreach (var entry in entries)
        {
            var gesture = bindings.Single(binding => binding.Command == entry.Id).Gesture;
            var input = ShortcutConfiguration.ParseBinding(gesture, OperatingSystem.IsMacOS());
            entry.Item.InputGesture = input?.ToKeyGesture();
            var key = "Settings." + entry.Id;
            var label = input is { IsModifierPair: true }
                ? Localization.Observe(() => $"{Localization.Get(key)}    {ShortcutGestureFormatter.Format(gesture)}")
                : Localization.Observe(key);
            labelBindings.Add(entry.Item.Bind(HeaderedSelectingItemsControl.HeaderProperty, label.ToBinding()));
        }
    }

    private void ReleaseLabelBindings()
    {
        foreach (var binding in labelBindings)
        {
            binding.Dispose();
        }
        labelBindings.Clear();
    }

    public void Dispose()
    {
        clipId = null;
        auditionAvailability.CanExecuteChanged -= OnAuditionAvailabilityChanged;
        titleBinding.Dispose();
        ReleaseLabelBindings();
    }
}
