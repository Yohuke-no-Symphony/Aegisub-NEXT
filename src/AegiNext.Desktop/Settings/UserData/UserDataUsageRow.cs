namespace AegiNext.Desktop.Settings.UserData;

/// <summary>Localized text and unrounded chart weight for one profile storage category.</summary>
public sealed record UserDataUsageRow(string Name, long Bytes, string Size, string Percentage, UserDataCategory Category);
