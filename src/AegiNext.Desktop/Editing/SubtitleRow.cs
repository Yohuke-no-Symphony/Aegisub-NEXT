using System.ComponentModel;
using System.Globalization;
using System.Runtime.CompilerServices;
using AegiNext.Core.Projects;
using AegiNext.Core.Timing;
using AegiNext.Desktop.I18n;

namespace AegiNext.Desktop.Editing;

internal sealed class SubtitleRow : INotifyPropertyChanged
{
    private string startText;
    private string endText;
    private string text;
    private SubtitleLine original;
    private string originalStartText;
    private string originalEndText;
    private int displayNumber;

    internal SubtitleRow(SubtitleLine line, int number)
    {
        Id = line.Id;
        original = line;
        Number = number;
        startText = originalStartText = TimelineTimeText.Format(line.Start);
        endText = originalEndText = TimelineTimeText.Format(line.End);
        text = line.Text;
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public Guid Id { get; }

    public int Number { get; }

    public int DisplayNumber
    {
        get => displayNumber;
        internal set
        {
            if (displayNumber == value)
            {
                return;
            }

            displayNumber = value;
            PropertyChanged?.Invoke(this, new(nameof(DisplayNumber)));
        }
    }

    public Guid? ColorTagId => original.ColorTagId;

    public string ContentType => Localization.Get("Workbench.SubtitleType." + original.ContentKind);

    public string Duration => ((double)(original.End - original.Start).Numerator / (original.End - original.Start).Denominator).ToString("0.000", CultureInfo.InvariantCulture);

    internal SubtitleLine Original => original;

    internal bool IsDirty => Text != original.Text || StartText != originalStartText || EndText != originalEndText;

    internal void Accept(SubtitleLine line)
    {
        if (ReferenceEquals(original, line) && !IsDirty)
        {
            return;
        }

        var durationChanged = original.End - original.Start != line.End - line.Start;
        var contentTypeChanged = original.ContentKind != line.ContentKind;
        var colorTagChanged = original.ColorTagId != line.ColorTagId;
        original = line;
        originalStartText = TimelineTimeText.Format(line.Start);
        originalEndText = TimelineTimeText.Format(line.End);
        StartText = originalStartText;
        EndText = originalEndText;
        Text = line.Text;
        if (durationChanged)
        {
            PropertyChanged?.Invoke(this, new(nameof(Duration)));
        }
        if (contentTypeChanged)
        {
            PropertyChanged?.Invoke(this, new(nameof(ContentType)));
        }
        if (colorTagChanged)
        {
            PropertyChanged?.Invoke(this, new(nameof(ColorTagId)));
        }
    }

    public string StartText
    {
        get => startText;
        set => Set(ref startText, value);
    }

    public string EndText
    {
        get => endText;
        set => Set(ref endText, value);
    }

    public string Text
    {
        get => text;
        set => Set(ref text, value);
    }

    internal void RestoreTime(bool start)
    {
        if (start)
        {
            StartText = originalStartText;
        }
        else
        {
            EndText = originalEndText;
        }
    }

    private (MediaTime Start, MediaTime End) ReadTimes(SubtitleLine line) =>
        (StartText == TimelineTimeText.Format(line.Start) ? line.Start : TimelineTimeText.Parse(StartText),
         EndText == TimelineTimeText.Format(line.End) ? line.End : TimelineTimeText.Parse(EndText));

    internal bool HasValidTimes(ProjectClipIndex index)
    {
        MediaTime start, end;
        try
        {
            (start, end) = ReadTimes(original);
        }
        catch (Exception error) when (error is FormatException or ArgumentException)
        {
            return false;
        }
        return start < end && !index.GetTrackClips(index.GetSubtitleTrackId(Id)).Any(clip =>
            clip.SubtitleId != Id && start < clip.End && clip.Start < end);
    }

    internal SubtitleLine CreateEditedLine(SubtitleLine original, ProjectDocument? document = null)
    {
        ArgumentNullException.ThrowIfNull(original);
        if (original.Id != Id)
        {
            throw new ArgumentException("The subtitle draft does not match the original line.", nameof(original));
        }

        var (start, end) = ReadTimes(original);
        if (start >= end)
        {
            throw new InvalidDataException(Localization.Get("Workbench.SubtitleEndMustFollowStart"));
        }

        if (Text == original.Text)
        {
            return start == original.Start && end == original.End ? original : original with { Start = start, End = end };
        }

        var source = document ?? new ProjectDocument
        {
            Subtitles = [original], Layers = [new() { Kind = LayerKind.SUBTITLE, SubtitleId = original.Id,
                Start = original.Start, End = original.End }]
        };
        var edited = SubtitleTextDifference.Apply(source, original, Text).Subtitles.Single(line => line.Id == original.Id);
        return edited with { Start = start, End = end };
    }

    internal void RefreshLanguage() => PropertyChanged?.Invoke(this, new(nameof(ContentType)));

    private void Set(ref string field, string value, [CallerMemberName] string? propertyName = null)
    {
        if (field == value)
        {
            return;
        }

        field = value;
        PropertyChanged?.Invoke(this, new(propertyName));
    }
}
