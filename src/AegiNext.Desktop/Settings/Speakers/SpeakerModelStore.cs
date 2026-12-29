using AegiNext.Desktop.I18n;

namespace AegiNext.Desktop.Settings.Speakers;

internal sealed class SpeakerModelStore(string preferencesDirectory, HttpClient? client = null,
    IReadOnlyList<SpeakerModelPackage>? catalog = null, string? applicationModelsDirectory = null)
    : AegiNext.Speech.SpeakerModelStore(preferencesDirectory, client, catalog, key => Localization.Get(key), applicationModelsDirectory);
