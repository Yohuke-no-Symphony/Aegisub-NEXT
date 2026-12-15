using System.Collections.Immutable;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using AegiNext.Desktop.Layouts;
using AegiNext.Desktop.Settings;
using AegiNext.Desktop.Settings.Media;
using AegiNext.Desktop.Shortcuts;

namespace AegiNext.Desktop.Tests.Settings.Transfer;

/// <summary>The complete configuration includes preferences for the usage of memory interfaces, cross-platform paths, and mechanisms for read operations that cause no side effects.</summary>
[Collection("Workspace session")]
public sealed class UserSettingsPortablePreferencesTests
{
    /// <summary>It retains personal shortcuts, project settings, and device configurations for both outgoing and incoming trips. Derived delay-related attributes are ignored.</summary>
    [Fact]
    public void CompletePreferencesRoundTripPreservesAllSavedValuesAndCalibration()
    {
        var expected = CreatePreferences();

        var bytes = WorkbenchPreferencesStore.Serialize(expected);
        var actual = WorkbenchPreferencesStore.Deserialize(bytes);

        Assert.Equal(expected, actual);
        Assert.Equal(expected.ShortcutBindings.ToArray(), actual.ShortcutBindings.ToArray());
        Assert.Equal(expected.AudioCalibrations.ToArray(), actual.AudioCalibrations.ToArray());
        using var document = JsonDocument.Parse(bytes);
        Assert.False(document.RootElement.GetProperty("AudioCalibrations")[0].TryGetProperty("Delay", out _));
    }

    [Fact]
    public void OptionalDisplaySettingsRoundTripAndOlderPreferencesUseDefaults()
    {
        var expected = new WorkbenchPreferences
        {
            AudioAnalysis = new() { ShowAudioOnSeparateTracks = true },
            LightPalette = InterfacePalette.Light with { Foreground = "#172433" },
            DarkPalette = InterfacePalette.Dark with { Error = "#FE9595" }
        };
        var saved = WorkbenchPreferencesStore.Serialize(expected);
        Assert.Equal(expected, WorkbenchPreferencesStore.Deserialize(saved));

        var older = JsonNode.Parse(saved)!.AsObject();
        Assert.True(older.Remove("LightPalette"));
        Assert.True(older.Remove("DarkPalette"));
        Assert.True(older["AudioAnalysis"]!.AsObject().Remove("ShowAudioOnSeparateTracks"));
        var restored = WorkbenchPreferencesStore.Deserialize(Encoding.UTF8.GetBytes(older.ToJsonString()));
        Assert.Equal(new WorkbenchPreferences(), restored);
    }

    /// <summary>It prefers to reject fields that are missing, unknown, or duplicate. It also avoids using illegal versions, enumeration data, and nested calibration data.</summary>
    [Theory]
    [InlineData("missing")]
    [InlineData("unknown")]
    [InlineData("duplicate")]
    [InlineData("nested-missing")]
    [InlineData("nested-unknown")]
    [InlineData("nested-duplicate")]
    [InlineData("version")]
    [InlineData("enum")]
    [InlineData("null-projects")]
    [InlineData("calibration-missing")]
    [InlineData("calibration-invalid")]
    public void InvalidPreferencesDocumentsFailBeforeReturningDefaults(string corruption)
    {
        var json = JsonNode.Parse(WorkbenchPreferencesStore.Serialize(CreatePreferences()))!.AsObject();
        switch (corruption)
        {
            case "missing":
                json.Remove("Volume");
                break;
            case "unknown":
                json["Unexpected"] = true;
                break;
            case "nested-missing":
                json["Projects"]!.AsObject().Remove("AutoSaveEnabled");
                break;
            case "nested-unknown":
                json["Projects"]!.AsObject()["Unexpected"] = true;
                break;
            case "version":
                json["Version"] = 99;
                break;
            case "enum":
                json["Theme"] = 99;
                break;
            case "null-projects":
                json["Projects"] = null;
                break;
            case "calibration-missing":
                json["AudioCalibrations"]![0]!.AsObject().Remove("Backend");
                break;
            case "calibration-invalid":
                json["AudioCalibrations"]![0]!["SampleRate"] = 1;
                break;
        }
        var text = json.ToJsonString();
        text = corruption switch
        {
            "duplicate" => "{\"Version\":1," + text[1..],
            "nested-duplicate" => text.Replace("\"AutoSaveEnabled\":", "\"AutoSaveEnabled\":true,\"AutoSaveEnabled\":", StringComparison.Ordinal),
            _ => text
        };

        Assert.Throws<InvalidDataException>(() => WorkbenchPreferencesStore.Deserialize(Encoding.UTF8.GetBytes(text)));
    }

    /// <summary>Invalid JSON roots and illegal UTF-8 failed to be read from memory, and thus did not revert to the default preference.</summary>
    [Theory]
    [InlineData("{}")]
    [InlineData("null")]
    [InlineData("[]")]
    [InlineData("{broken")]
    public void InvalidPreferencesRootsAreRejected(string text)
    {
        Assert.Throws<InvalidDataException>(() => WorkbenchPreferencesStore.Deserialize(Encoding.UTF8.GetBytes(text)));
    }

    /// <summary>UTF-8 validation covers the text values within valid documents. It is not allowed to replace invalid bytes before proceeding with the import process.</summary>
    [Fact]
    public void PreferencesRejectInvalidUtf8InsideAnOtherwiseValidTextValue()
    {
        var expected = CreatePreferences() with
        {
            AudioCalibrations = [new("UTF8MARKER", "backend", 48000, 2, 75)]
        };
        var bytes = WorkbenchPreferencesStore.Serialize(expected);
        var marker = Encoding.UTF8.GetBytes("UTF8MARKER");
        var index = bytes.AsSpan().IndexOf(marker);
        Assert.True(index >= 0);
        bytes[index] = 0xFF;

        Assert.Throws<InvalidDataException>(() => WorkbenchPreferencesStore.Deserialize(bytes));
    }

    /// <summary>The preference byte budget allows only valid documents of exactly 64 KiB in size. Any document that exceeds one byte will be rejected entirely.</summary>
    [Fact]
    public void PreferencesEnforceExactMaximumDocumentSize()
    {
        var expected = CreatePreferences();
        var bytes = PadDocument(WorkbenchPreferencesStore.Serialize(expected), WorkbenchPreferencesStore.MAXIMUM_FILE_BYTES);

        Assert.Equal(expected, WorkbenchPreferencesStore.Deserialize(bytes));
        Assert.Throws<InvalidDataException>(() => WorkbenchPreferencesStore.Deserialize([.. bytes, (byte)' ']));
        Assert.Throws<InvalidDataException>(() => WorkbenchPreferencesStore.Serialize(expected with { Volume = float.NaN }));
    }

    /// <summary>In portable mode, the original Windows drive, UNC, and POSIX workspace settings are retained. However, for general reading purposes, verification will still be performed on the target platform.</summary>
    [Theory]
    [InlineData("C:\\Users\\source\\AegiNext\\Workspace")]
    [InlineData("\\\\source-server\\share\\Workspace")]
    [InlineData("/home/source/AegiNext/Workspace")]
    public void PortablePreferencesPreserveSourceWorkspaceWithoutCreatingDirectories(string workspace)
    {
        var expected = CreatePreferences() with { Projects = new() { WorkspaceRoot = workspace } };

        var bytes = WorkbenchPreferencesStore.Serialize(expected, allowForeignWorkspace: true);
        var actual = WorkbenchPreferencesStore.Deserialize(bytes, allowForeignWorkspace: true);

        Assert.Equal(expected, actual);
        Assert.Equal(workspace, actual.Projects.WorkspaceRoot);
        if (Path.IsPathFullyQualified(workspace))
        {
            Assert.Equal(expected, WorkbenchPreferencesStore.Deserialize(bytes));
        }
        else
        {
            Assert.Throws<InvalidDataException>(() => WorkbenchPreferencesStore.Deserialize(bytes));
            Assert.Throws<InvalidDataException>(() => WorkbenchPreferencesStore.Serialize(expected));
        }
    }

    /// <summary>In the portable mode, relative paths or drive-related paths cannot be considered as absolute working spaces on external platforms.</summary>
    [Theory]
    [InlineData("relative/Workspace")]
    [InlineData("../Workspace")]
    [InlineData("C:Workspace")]
    [InlineData("")]
    public void PortablePreferencesRejectRelativeWorkspacePaths(string workspace)
    {
        var value = CreatePreferences() with { Projects = new() { WorkspaceRoot = workspace } };
        var bytes = JsonSerializer.SerializeToUtf8Bytes(value);

        Assert.Throws<InvalidDataException>(() => WorkbenchPreferencesStore.Serialize(value, allowForeignWorkspace: true));
        Assert.Throws<InvalidDataException>(() => WorkbenchPreferencesStore.Deserialize(bytes, allowForeignWorkspace: true));
    }

    /// <summary>Allowing external platform paths does not bypass the full verification process that is required for other preference settings and project protection strategies.</summary>
    [Fact]
    public void ForeignWorkspaceAllowanceDoesNotBypassOtherPreferenceValidation()
    {
        var workspace = OperatingSystem.IsWindows() ? "/home/source/Workspace" : "C:\\Users\\source\\Workspace";
        var value = CreatePreferences() with
        {
            Projects = new() { WorkspaceRoot = workspace, MaximumBackupCount = 0 }
        };

        Assert.Throws<InvalidDataException>(() => WorkbenchPreferencesStore.Serialize(value, allowForeignWorkspace: true));
        Assert.Throws<InvalidDataException>(() => WorkbenchPreferencesStore.Deserialize(JsonSerializer.SerializeToUtf8Bytes(value), allowForeignWorkspace: true));
    }

    /// <summary>The layout retains the current space and individual presets; copying the built-in topology of personal records still involves user data.</summary>
    [Fact]
    public void LayoutRoundTripPreservesCurrentTopologyAndPersonalCopyOfBuiltInLayout()
    {
        var expected = CreateLayout();

        var bytes = WorkspaceLayoutStore.Serialize(expected);
        var actual = WorkspaceLayoutStore.Deserialize(bytes);

        Assert.Equal(bytes, WorkspaceLayoutStore.Serialize(actual));
        Assert.Equal(expected.CurrentPresetId, actual.CurrentPresetId);
        Assert.Equal(WorkspaceLayoutStore.Fingerprint(expected.Current), WorkspaceLayoutStore.Fingerprint(actual.Current));
        var personal = Assert.Single(actual.Presets);
        Assert.False(personal.IsReadOnly);
        Assert.Equal("user-standard-copy", personal.Id);
        Assert.Equal(WorkspaceLayoutStore.Fingerprint(WorkspaceLayoutPresets.Standard), WorkspaceLayoutStore.Fingerprint(personal.Layout));
    }

    /// <summary>The system strictly prevents the reading of fields that are missing, unknown, duplicate, occupied by built-in identities, read-only items, or violate legal topology rules.</summary>
    [Theory]
    [InlineData("missing")]
    [InlineData("unknown")]
    [InlineData("duplicate")]
    [InlineData("nested-missing")]
    [InlineData("nested-unknown")]
    [InlineData("version")]
    [InlineData("null-current")]
    [InlineData("null-presets")]
    [InlineData("reserved-id")]
    [InlineData("readonly")]
    [InlineData("unknown-selection")]
    [InlineData("unknown-focus")]
    [InlineData("incomplete-topology")]
    public void InvalidLayoutDocumentsAreRejected(string corruption)
    {
        var json = JsonNode.Parse(WorkspaceLayoutStore.Serialize(CreateLayout()))!.AsObject();
        switch (corruption)
        {
            case "missing":
                json.Remove("Current");
                break;
            case "unknown":
                json["Unexpected"] = true;
                break;
            case "nested-missing":
                json["Current"]!.AsObject().Remove("HiddenPanelIds");
                break;
            case "nested-unknown":
                json["Current"]!.AsObject()["Unexpected"] = true;
                break;
            case "version":
                json["Version"] = 99;
                break;
            case "null-current":
                json["Current"] = null;
                break;
            case "null-presets":
                json["Presets"] = null;
                break;
            case "reserved-id":
                json["Presets"]![0]!["Id"] = WorkspaceLayoutPresets.STANDARD;
                break;
            case "readonly":
                json["Presets"]![0]!["IsReadOnly"] = true;
                break;
            case "unknown-selection":
                json["CurrentPresetId"] = "user-missing";
                break;
            case "unknown-focus":
                json["Current"]!["FocusedPanelId"] = "unknown-panel";
                break;
            case "incomplete-topology":
                json["Current"]!["Main"] = JsonSerializer.SerializeToNode(new LayoutNodeSnapshot
                {
                    Kind = "panel", PanelId = WorkbenchPanelIds.PREVIEW
                });
                json["Current"]!["HiddenPanelIds"] = new JsonArray();
                break;
        }
        var text = json.ToJsonString();
        if (corruption == "duplicate")
        {
            text = "{\"Version\":" + WorkspaceLayoutSnapshot.CURRENT_VERSION + "," + text[1..];
        }

        Assert.Throws<InvalidDataException>(() => WorkspaceLayoutStore.Deserialize(Encoding.UTF8.GetBytes(text)));
    }

    /// <summary>The layout document strictly checks the UTF - 8 and 4 MiB bytes of the budget. Even if it exactly meets the budget requirements, it can still be read.</summary>
    [Fact]
    public void LayoutEnforcesUtf8AndExactMaximumDocumentSize()
    {
        var expected = CreateLayout();
        var bytes = PadDocument(WorkspaceLayoutStore.Serialize(expected), WorkspaceLayoutStore.MAXIMUM_FILE_BYTES);

        Assert.Equal(WorkspaceLayoutStore.Serialize(expected), WorkspaceLayoutStore.Serialize(WorkspaceLayoutStore.Deserialize(bytes)));
        Assert.Throws<InvalidDataException>(() => WorkspaceLayoutStore.Deserialize([.. bytes, (byte)' ']));
        var invalidUtf8 = WorkspaceLayoutStore.Serialize(expected);
        var marker = Encoding.UTF8.GetBytes("My standard copy");
        var index = invalidUtf8.AsSpan().IndexOf(marker);
        Assert.True(index >= 0);
        invalidUtf8[index] = 0xFF;
        Assert.Throws<InvalidDataException>(() => WorkspaceLayoutStore.Deserialize(invalidUtf8));
    }

    /// <summary>In the case of a missing layout, only an empty personal library is returned. No directories or diagnostic files are created.</summary>
    [Fact]
    public void MissingLayoutStrictReadHasNoFilesystemSideEffects()
    {
        using var directory = new TemporaryWorkbenchDirectory();
        var missing = Path.Combine(directory.Path, "missing");
        var store = new WorkspaceLayoutStore(missing);

        var loaded = store.LoadStrict();

        Assert.Empty(loaded.Presets);
        Assert.Equal(WorkspaceLayoutPresets.STANDARD, loaded.CurrentPresetId);
        Assert.False(Directory.Exists(missing));
        Assert.Null(store.DiagnosticPath);
        Assert.Null(store.LoadError);
    }

    /// <summary>For strictly file reading operations, if there is any damage to the content, a failure will be reported, and the original file will be retained. No diagnostic replication will be performed during normal startup processes.</summary>
    [Fact]
    public void CorruptLayoutStrictReadDoesNotFallbackOrCreateDiagnostics()
    {
        using var directory = new TemporaryWorkbenchDirectory();
        var path = Path.Combine(directory.Path, "layouts.json");
        File.WriteAllText(path, "{broken");
        var store = new WorkspaceLayoutStore(directory.Path);

        Assert.Throws<InvalidDataException>(store.LoadStrict);

        Assert.Equal("{broken", File.ReadAllText(path));
        Assert.Single(Directory.GetFiles(directory.Path));
        Assert.Null(store.DiagnosticPath);
        Assert.Null(store.LoadError);
    }

    /// <summary>The budget-constrained layout file is rejected during the strict reading process. Neither the original file is shortened nor a recovery diagnosis is generated.</summary>
    [Fact]
    public void OversizedLayoutStrictReadPreservesFileAndCreatesNoDiagnostics()
    {
        using var directory = new TemporaryWorkbenchDirectory();
        var path = Path.Combine(directory.Path, "layouts.json");
        using (var stream = File.Create(path))
        {
            stream.SetLength(WorkspaceLayoutStore.MAXIMUM_FILE_BYTES + 1L);
        }
        var store = new WorkspaceLayoutStore(directory.Path);

        Assert.Throws<InvalidDataException>(store.LoadStrict);

        Assert.Equal(WorkspaceLayoutStore.MAXIMUM_FILE_BYTES + 1L, new FileInfo(path).Length);
        Assert.Single(Directory.GetFiles(directory.Path));
        Assert.Null(store.DiagnosticPath);
        Assert.Null(store.LoadError);
    }

    private static WorkbenchPreferences CreatePreferences()
    {
        return new()
        {
            Language = "fr-FR",
            Theme = WorkbenchTheme.DARK,
            AccentColor = "#5273E8",
            Volume = 0.375f,
            WindowMenuOnMac = true,
            TimelineClassicTimingEnabled = true,
            TimelineSnapEnabled = false,
            TimelineStepEnabled = true,
            TimelineSpectrumVisible = false,
            TimelineWaveformVisible = false,
            ShortcutBindings = ShortcutDefaults.CreateBindings().Select(binding =>
                binding.Command == WorkbenchCommand.NEW_PROJECT ? binding with { Gesture = "F24" } : binding).ToImmutableArray(),
            Projects = new()
            {
                WorkspaceRoot = Path.Combine(Path.GetTempPath(), "AegiNext-portable-tests-workspace"),
                AutoSaveEnabled = false,
                AutoSaveIntervalMinutes = 11,
                BackupEnabled = true,
                BackupIntervalMinutes = 17,
                MaximumBackupCount = 29
            },
            AudioCalibrations = [new AudioDeviceCalibration("source-device", "source-backend", 48000, 2, 75)]
        };
    }

    private static WorkspaceLayoutFile CreateLayout()
    {
        var personal = new WorkspaceLayoutPreset("user-standard-copy", "My standard copy", false, WorkspaceLayoutPresets.Standard);
        return new()
        {
            Current = WorkspaceLayoutPresets.BuiltIn.Single(preset => preset.Id == WorkspaceLayoutPresets.EFFECTS).Layout,
            CurrentPresetId = personal.Id,
            Presets = [personal]
        };
    }

    private static byte[] PadDocument(byte[] bytes, int length)
    {
        Assert.True(bytes.Length < length);
        var result = new byte[length];
        result.AsSpan().Fill((byte)' ');
        bytes.CopyTo(result, 0);
        return result;
    }
}
