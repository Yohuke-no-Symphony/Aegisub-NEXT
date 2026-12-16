namespace AegiNext.Desktop.Layouts;

internal static class WorkspaceLayoutMigration
{
    internal static WorkspaceLayoutSnapshot StandardForVersion(int version)
    {
        return version == WorkspaceLayoutSnapshot.CURRENT_VERSION
            ? WorkspaceLayoutPresets.Standard
            : WorkspaceLayoutPresetHistory.Find(WorkspaceLayoutPresets.STANDARD, version, PanelIdsForVersion(version))
                ?? throw new InvalidDataException($"Unsupported layout version: {version}.");
    }

    private static string[] PanelIdsForVersion(int version)
    {
        return WorkbenchPanelIds.All.Where(id => (version >= 10 || id != WorkbenchPanelIds.SPEECH_ANALYSIS) &&
            (version >= 9 || id != WorkbenchPanelIds.VIDEO_INFO) &&
            (version >= 8 || id != WorkbenchPanelIds.EFFECT_PRESETS) &&
            (version >= 6 || id != WorkbenchPanelIds.DRAWING_TOOLS) &&
            (version >= 5 || id != WorkbenchPanelIds.ASSETS) &&
            (version >= 4 || id != WorkbenchPanelIds.MASKS) &&
            (version >= 3 || id != WorkbenchPanelIds.SUBTITLE_DETAILS) &&
            (version != 1 || id != WorkbenchPanelIds.LOG)).ToArray();
    }

    internal static WorkspaceLayoutFile Upgrade(WorkspaceLayoutFile file)
    {
        if (file.Version is < 1 or >= WorkspaceLayoutSnapshot.CURRENT_VERSION)
        {
            return file;
        }
        var previousIds = PanelIdsForVersion(file.Version);
        WorkspaceLayoutSnapshot UpgradeSnapshot(WorkspaceLayoutSnapshot layout)
        {
            WorkspaceLayoutValidator.ValidateLegacy(layout, previousIds, file.Version);
            var additions = WorkbenchPanelIds.All.Where(id => !previousIds.Contains(id));
            return layout with
            {
                Version = WorkspaceLayoutSnapshot.CURRENT_VERSION,
                HiddenPanelIds = layout.HiddenPanelIds.Concat(additions).ToArray()
            };
        }
        var current = UpgradeSnapshot(file.Current);
        var presets = file.Presets.Select(preset => preset with { Layout = UpgradeSnapshot(preset.Layout) }).ToArray();
        var builtIn = WorkspaceLayoutPresets.BuiltIn.FirstOrDefault(preset => preset.Id == file.CurrentPresetId);
        if (builtIn is not null)
        {
            var legacy = WorkspaceLayoutPresetHistory.Find(builtIn.Id, file.Version, previousIds);
            if (legacy is not null && WorkspaceLayoutStore.Fingerprint(file.Current) == WorkspaceLayoutStore.Fingerprint(legacy))
            {
                current = builtIn.Layout;
            }
        }
        return file with
        {
            Version = WorkspaceLayoutSnapshot.CURRENT_VERSION,
            Current = current,
            Presets = presets
        };
    }
}
