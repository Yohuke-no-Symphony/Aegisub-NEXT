using AegiNext.Desktop.I18n;
using AegiNext.Desktop.Styling;
using AegiNext.Desktop.Workspace;
using Avalonia.Controls;
using CommunityToolkit.Mvvm.Input;

namespace AegiNext.Desktop.Panels;

internal static class SubtitleSpeakerMenu
{
    internal static void Populate(WorkbenchSession session, MenuItem menu, Guid? id, bool preview)
    {
        menu.Header = Localization.Get("SpeechAnalysis.ChangeSpeaker");
        menu.Icon ??= WorkbenchIcon.Create("OPEN_VOICE_LIBRARY");
        menu.Items.Clear();
        menu.IsVisible = id.HasValue;
        if (id is not { } target)
        {
            return;
        }
        var document = session.DocumentSnapshot;
        var analysis = session.SpeakerPreview;
        var choices = document.Speakers.Concat(analysis?.Speakers ?? []).Concat(session.SpeakerProfiles)
            .Where(speaker => speaker.Id != Guid.Empty).DistinctBy(speaker => speaker.Id);
        foreach (var choice in choices)
        {
            var role = choice.Id;
            var item = new MenuItem { Header = choice.Name };
            item.Command = new AsyncRelayCommand(() => session.RunCommandAsync(() =>
            {
                if (preview)
                {
                    if (analysis is not null && ReferenceEquals(analysis, session.SpeakerPreview) &&
                        ReferenceEquals(document, session.DocumentSnapshot))
                    {
                        session.AssignSpeakerTurn(analysis.ResultId, target, role);
                    }
                }
                else if (ReferenceEquals(document, session.DocumentSnapshot))
                {
                    session.AssignSubtitleSpeaker(target, role);
                }
                return Task.CompletedTask;
            }));
            menu.Items.Add(item);
        }
        menu.IsEnabled = menu.Items.Count > 0;
    }
}
