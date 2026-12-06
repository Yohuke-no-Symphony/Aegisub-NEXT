using System.IO.Compression;
using AegiNext.Desktop.Editing;
using AegiNext.Desktop.Settings.AudioAnalysis;
using AegiNext.Desktop.Settings.Transfer;

namespace AegiNext.Desktop.Tests;

[Collection("Workspace session")]
public sealed class TimelineAudioTrackHeightStoreTests
{
    [Fact]
    public async Task ClosingFlushesTheLatestHeightsAndSettingsRestoreLeavesThemIntact()
    {
        using var directory = new TemporaryWorkbenchDirectory();
        using (var store = new TimelineAudioTrackHeightStore(directory.Path))
        {
            Assert.Equal(new TimelineAudioTrackHeights(), store.Current);
            store.SetHeight(TimelineAudioTrack.WAVEFORM, 112);
            store.SetHeight(TimelineAudioTrack.SPECTROGRAM, 80);
            store.SetHeight(TimelineAudioTrack.SPECTROGRAM, 84);
        }

        var bundle = new UserSettingsBundle();
        using var package = new ZipArchive(new MemoryStream(UserSettingsBundleStore.Serialize(bundle)));
        Assert.DoesNotContain(package.Entries, entry => entry.FullName == "timeline-audio-track-heights.json");
        using (var reader = new StreamReader(package.GetEntry("preferences.json")!.Open()))
        {
            Assert.DoesNotContain("TrackHeight", await reader.ReadToEndAsync());
        }
        using var restore = new UserSettingsRestoreService(directory.Path);
        await restore.StageAsync(bundle);
        restore.ApplyPending();
        using var reopened = new TimelineAudioTrackHeightStore(directory.Path);
        Assert.Equal(new TimelineAudioTrackHeights { Waveform = 112, Spectrogram = 84 }, reopened.Current);
    }
}
