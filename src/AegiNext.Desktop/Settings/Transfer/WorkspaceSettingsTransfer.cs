using System.Text.Json;
using System.Text.Json.Nodes;
using System.Security.Cryptography;
using System.Text;
using AegiNext.Desktop.Layouts;

namespace AegiNext.Desktop.Settings.Transfer;

internal static class WorkspaceSettingsTransfer
{
    private static readonly string[] localPreferenceFields =
    [
        nameof(WorkbenchPreferences.TimelineHeaderWidth), nameof(WorkbenchPreferences.TimelineClassicTimingEnabled),
        nameof(WorkbenchPreferences.TimelineSnapEnabled), nameof(WorkbenchPreferences.TimelineStepEnabled),
        nameof(WorkbenchPreferences.TimelineAutoSeekEnabled), nameof(WorkbenchPreferences.TimelineSpectrumVisible),
        nameof(WorkbenchPreferences.TimelineWaveformVisible), nameof(WorkbenchPreferences.MaskSnapEnabled),
        nameof(WorkbenchPreferences.SubtitleListHideTimes), nameof(WorkbenchPreferences.SubtitleListHideDuration),
        nameof(WorkbenchPreferences.CollapsedEffectCategories), nameof(WorkbenchPreferences.AssetBrowser)
    ];

    internal static bool IsLocalPreference(string field) => localPreferenceFields.Contains(field, StringComparer.Ordinal);

    internal static byte[] ExportPreferences(byte[] preferences)
    {
        var portable = JsonNode.Parse(preferences)!.AsObject();
        foreach (var field in localPreferenceFields)
        {
            portable.Remove(field);
        }

        portable[nameof(WorkbenchPreferences.Koumori)]!.AsObject().Remove("SnapEnabled");
        return JsonSerializer.SerializeToUtf8Bytes(portable);
    }

    internal static byte[] RestorePreferences(byte[] preferences, WorkbenchPreferences local)
    {
        var restored = JsonNode.Parse(preferences)!.AsObject();
        var previous = JsonNode.Parse(WorkbenchPreferencesStore.Serialize(local))!.AsObject();
        foreach (var field in localPreferenceFields)
        {
            restored[field] = previous[field]?.DeepClone();
        }

        var koumori = nameof(WorkbenchPreferences.Koumori);
        restored[koumori]!["SnapEnabled"] = previous[koumori]!["SnapEnabled"]?.DeepClone();
        return JsonSerializer.SerializeToUtf8Bytes(restored);
    }

    internal static byte[] ExportLayouts(WorkspaceLayoutFile file)
    {
        var validated = JsonNode.Parse(WorkspaceLayoutStore.Serialize(file))!.AsObject();
        validated.Remove(nameof(WorkspaceLayoutFile.Current));
        validated.Remove(nameof(WorkspaceLayoutFile.CurrentPresetId));
        return JsonSerializer.SerializeToUtf8Bytes(validated);
    }

    internal static WorkspaceLayoutFile ReadLayouts(byte[] bytes)
    {
        try
        {
            if (JsonNode.Parse(bytes, documentOptions: new() { AllowDuplicateProperties = false }) is not JsonObject portable ||
                portable.Count != 2 || !portable.ContainsKey(nameof(WorkspaceLayoutFile.Version)) ||
                !portable.ContainsKey(nameof(WorkspaceLayoutFile.Presets)))
            {
                throw new InvalidDataException("Invalid portable layout presets.");
            }

            var defaultLayout = JsonNode.Parse(WorkspaceLayoutStore.Serialize(new()))!;
            portable[nameof(WorkspaceLayoutFile.Current)] = defaultLayout[nameof(WorkspaceLayoutFile.Current)]!.DeepClone();
            portable[nameof(WorkspaceLayoutFile.CurrentPresetId)] =
                defaultLayout[nameof(WorkspaceLayoutFile.CurrentPresetId)]!.DeepClone();
            return WorkspaceLayoutStore.Deserialize(JsonSerializer.SerializeToUtf8Bytes(portable));
        }
        catch (JsonException error)
        {
            throw new InvalidDataException("Invalid portable layout presets.", error);
        }
    }

    internal static WorkspaceLayoutFile MergeLayouts(WorkspaceLayoutFile local, WorkspaceLayoutFile imported)
    {
        var presets = local.Presets.ToList();
        foreach (var preset in imported.Presets)
        {
            var fingerprint = WorkspaceLayoutStore.Fingerprint(preset.Layout);
            if (presets.Any(value => (value.Id == preset.Id ||
                    StringComparer.OrdinalIgnoreCase.Equals(value.Name, preset.Name)) &&
                WorkspaceLayoutStore.Fingerprint(value.Layout) == fingerprint))
            {
                continue;
            }

            var id = preset.Id;
            if (presets.Any(value => value.Id == id))
            {
                var identity = SHA256.HashData(Encoding.UTF8.GetBytes(id + "\0" + fingerprint));
                id = Convert.ToHexStringLower(identity.AsSpan(0, 16));
                if (presets.Any(value => value.Id == id && WorkspaceLayoutStore.Fingerprint(value.Layout) == fingerprint))
                {
                    continue;
                }
            }

            var name = preset.Name;
            for (var counter = 2; presets.Any(value => StringComparer.OrdinalIgnoreCase.Equals(value.Name, name)); counter++)
            {
                var suffix = $" ({counter})";
                name = preset.Name[..Math.Min(80 - suffix.Length, preset.Name.Length)] + suffix;
            }

            presets.Add(preset with { Id = id, Name = name });
        }

        return local with { Presets = presets };
    }
}
