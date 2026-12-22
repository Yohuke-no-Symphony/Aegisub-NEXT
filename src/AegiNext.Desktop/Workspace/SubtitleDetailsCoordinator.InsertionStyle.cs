using AegiNext.Core.Editing;
using AegiNext.Core.Projects;

namespace AegiNext.Desktop.Workspace;

internal sealed partial class SubtitleDetailsCoordinator
{
    private SubtitleInsertionStyle insertionStyle = new();
    private KaraokeHighlightStyle? activeInsertionPreset;
    private KaraokeHighlightStyle? inactiveInsertionPreset;

    internal SubtitleInsertionStyle? InsertionStyle => styleSelectionLength == 0 ? insertionStyle : null;
    internal KaraokeHighlightStyle? InsertionPreset => VisualState == KaraokeVisualState.ACTIVE
        ? activeInsertionPreset : inactiveInsertionPreset;

    private int StyleSourceOffset => Math.Min(styleSelectionStart, Math.Max(0, (draft?.Text.Length ?? 0) - 1));

    private SubtitleInlineStyleOverride BodyOverride()
    {
        if (InsertionStyle?.Body is { } body)
        {
            return body;
        }
        var offset = StyleSourceOffset;
        return draft?.InlineSpans.FirstOrDefault(span => span.Utf16Start <= offset &&
            offset < span.Utf16Start + span.Utf16Length)?.Style ?? new();
    }

    internal KaraokeVisualStyleOverride? VisualOverride(KaraokeVisualState state)
    {
        var pending = state == KaraokeVisualState.ACTIVE ? InsertionStyle?.Active : InsertionStyle?.Inactive;
        return pending ?? (draft is null ? null : KaraokeVisualStyleResolver.RangeStyleAt(draft, StyleSourceOffset, state));
    }

    private void ResetInsertionStyle()
    {
        insertionStyle = new();
        activeInsertionPreset = inactiveInsertionPreset = null;
    }

    internal void DiscardInsertionStyle()
    {
        if (insertionStyle is { Body: null, Active: null, Inactive: null })
        {
            return;
        }
        ResetInsertionStyle();
        LoadSelectionStyle();
        LoadHighlightStyle();
        Changed?.Invoke(this, EventArgs.Empty);
    }

    private void SetInsertionVisual(KaraokeVisualStyleOverride value, KaraokeHighlightStyle? preset = null)
    {
        if (VisualState == KaraokeVisualState.ACTIVE)
        {
            insertionStyle = insertionStyle with { Active = value };
            activeInsertionPreset = preset;
        }
        else
        {
            insertionStyle = insertionStyle with { Inactive = value };
            inactiveInsertionPreset = preset;
        }
    }

    private void MergeInsertionFields(SubtitleInlineStyleOverride? body, KaraokeVisualStyleEdit? highlight)
    {
        if (body is { HasOverrides: true })
        {
            insertionStyle = insertionStyle with { Body = BodyOverride().Merge(body) };
        }
        if (highlight is { HasChanges: true } && VisualState is { } state)
        {
            var visual = VisualOverride(state) ?? new();
            SetInsertionVisual(visual.Merge(highlight.ToOverride(AsSubtitleStyle(HighlightStyle()))));
        }
    }

    internal bool TryCommitStyleFields()
    {
        if (styleSelectionLength > 0 || HasTimingDrafts)
        {
            return TryCommit();
        }
        if (!StyleDraft.IsDirty && !HighlightDraft.IsDirty)
        {
            return true;
        }
        if (!TryAcceptInsertionFields())
        {
            return false;
        }
        Changed?.Invoke(this, EventArgs.Empty);
        return true;
    }

    private bool TryAcceptInsertionFields()
    {
        if (!StyleDraft.IsDirty && !HighlightDraft.IsDirty)
        {
            return true;
        }
        try
        {
            var body = StyleDraft.IsDirty ? StyleDraft.Read(SelectionStyle()) : null;
            var highlight = HighlightDraft.IsDirty ? HighlightDraft.ReadOverride(AsSubtitleStyle(HighlightStyle())) : null;
            MergeInsertionFields(body, highlight);
            LoadSelectionStyle();
            LoadHighlightStyle();
            Error = null;
            return true;
        }
        catch (Exception error) when (error is InvalidDataException or ArgumentException or FormatException or OverflowException)
        {
            InvalidFieldKey = StyleDraft.InvalidField is { } field ? "Selection." + field :
                "Highlight." + (HighlightDraft.InvalidField ?? "Fill");
            Error = error.Message;
            Changed?.Invoke(this, EventArgs.Empty);
            return false;
        }
    }

    private void FormatInsertion(Func<SubtitleStyle, SubtitleInlineStyleOverride>? createEdit)
    {
        if (draft is null || committing || styleSelectionLength != 0 || !TryAcceptInsertionFields())
        {
            return;
        }
        var body = createEdit is null ? new SubtitleInlineStyleOverride() : BodyOverride().Merge(createEdit(SelectionStyle()));
        insertionStyle = insertionStyle with { Body = body };
        LoadSelectionStyle();
        LoadHighlightStyle();
        Changed?.Invoke(this, EventArgs.Empty);
    }
}
