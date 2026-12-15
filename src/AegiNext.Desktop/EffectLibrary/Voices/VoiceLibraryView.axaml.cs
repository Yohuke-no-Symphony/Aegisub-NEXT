using System.Windows.Input;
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
