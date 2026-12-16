using System.Windows.Input;
using AegiNext.Application.Speakers;
using Avalonia.Controls.Primitives;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Markup.Xaml;
using Avalonia.Threading;

namespace AegiNext.Desktop.EffectLibrary.Voices;

/// <summary>Maintains the roles and recordings in the effect library.</summary>
public sealed partial class VoiceLibraryView : UserControl
{
    private readonly TextBox roleNameInput;

    public VoiceLibraryView()
    {
        SetValue(DataContextProperty, null, Avalonia.Data.BindingPriority.Style);
        AvaloniaXamlLoader.Load(this);
        roleNameInput = this.FindControl<TextBox>("VoiceRoleNameInput")!;
        roleNameInput.PropertyChanged += OnRoleNameVisibilityChanged;
    }

    private async void OnWaveformTapped(object? sender, TappedEventArgs args)
    {
        if (sender is Border { DataContext: VoiceSampleRow row, Bounds.Width: > 0 } wave &&
            DataContext is VoiceLibraryViewModel model)
        {
            args.Handled = true;
            await model.AuditionAtAsync(row, args.GetPosition(wave).X / wave.Bounds.Width);
        }
    }

    private async void OnRoleSelectionChanged(object? sender, SelectionChangedEventArgs args)
    {
        if (sender is not ListBox { SelectedItem: SpeakerVoiceProfile role } list ||
            DataContext is not VoiceLibraryViewModel model || model.SelectedRole == role)
        {
            return;
        }

        model.SelectedRole = role;
        await model.SelectionCompletion;
        if (ReferenceEquals(DataContext, model) && !Equals(list.SelectedItem, model.SelectedRole))
        {
            list.SetCurrentValue(SelectingItemsControl.SelectedItemProperty, model.SelectedRole);
        }
    }

    private void OnRoleNameVisibilityChanged(object? sender, AvaloniaPropertyChangedEventArgs args)
    {
        if (args.Property == IsVisibleProperty && roleNameInput.IsVisible)
        {
            Dispatcher.UIThread.Post(() =>
            {
                if (roleNameInput.IsEffectivelyVisible)
                {
                    roleNameInput.Focus();
                    roleNameInput.SelectAll();
                }
            }, DispatcherPriority.Input);
        }
    }

    private void OnRoleNameKeyDown(object? sender, KeyEventArgs args)
    {
        if (DataContext is not VoiceLibraryViewModel { IsRenaming: true } model)
        {
            return;
        }
        ICommand? command = args.Key switch
        {
            Key.Enter => model.SaveRoleNameCommand,
            Key.Escape => model.CancelRenameCommand,
            _ => null
        };
        if (command is not null)
        {
            args.Handled = true;
            if (command.CanExecute(null))
            {
                command.Execute(null);
            }
        }
    }
}
