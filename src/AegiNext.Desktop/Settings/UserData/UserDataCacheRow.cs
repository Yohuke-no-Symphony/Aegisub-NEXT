using CommunityToolkit.Mvvm.Input;

namespace AegiNext.Desktop.Settings.UserData;

/// <summary>One rebuildable cache with its localized size, item count and scoped cleanup command.</summary>
public sealed record UserDataCacheRow(string Name, string Size, string Count, string ClearLabel, RelayCommand ClearCommand);
