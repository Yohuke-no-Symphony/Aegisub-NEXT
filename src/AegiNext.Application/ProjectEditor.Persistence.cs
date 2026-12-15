using AegiNext.Core.Projects;

namespace AegiNext.Application;

public sealed partial class ProjectEditor
{
    /// <summary>Accept standardized snapshots saved in the same directory, retain historical and savepoint identities, and do not overwrite newer edits during the saving process.</summary>
    public void MarkSaved(ProjectDocument originalSnapshot, ProjectDocument persistedSnapshot)
    {
        ArgumentNullException.ThrowIfNull(originalSnapshot);
        ProjectValidator.Validate(persistedSnapshot);
        lock (gate)
        {
            EnsureNotEditing();
            if (!ReferenceEquals(originalSnapshot, persistedSnapshot))
            {
                if (ReferenceEquals(snapshot, originalSnapshot))
                {
                    snapshot = persistedSnapshot;
                }

                ReplaceHistorySnapshot(undo, originalSnapshot, persistedSnapshot);
                ReplaceHistorySnapshot(redo, originalSnapshot, persistedSnapshot);
            }

            saved = persistedSnapshot;
        }

        NotifyChanged(ProjectEditorChangeKind.SAVE_POINT);
    }

    /// <summary>The atomic save is stored across directories. The current content is relocated, while the old save points used for writing to disk are retained. The history of the old directory is no longer available.</summary>
    public void AcceptRelocatedSave(ProjectDocument expectedCurrent, ProjectDocument relocatedCurrent,
        ProjectDocument originalSaveSnapshot, ProjectDocument relocatedSaveSnapshot)
    {
        ArgumentNullException.ThrowIfNull(expectedCurrent);
        ArgumentNullException.ThrowIfNull(originalSaveSnapshot);
        ProjectValidator.Validate(relocatedCurrent);
        ProjectValidator.Validate(relocatedSaveSnapshot);
        lock (gate)
        {
            EnsureNotEditing();
            if (!ReferenceEquals(snapshot, expectedCurrent))
            {
                throw new InvalidOperationException("The project has changed during the resource relocation process.");
            }

            snapshot = ReferenceEquals(expectedCurrent, originalSaveSnapshot) || relocatedCurrent == relocatedSaveSnapshot
                ? relocatedSaveSnapshot : relocatedCurrent;
            saved = relocatedSaveSnapshot;
            undo.Clear();
            redo.Clear();
        }

        NotifyChanged(ProjectEditorChangeKind.RELOCATION);
    }

    private static void ReplaceHistorySnapshot(List<ProjectHistoryEntry> history, ProjectDocument originalSnapshot,
        ProjectDocument persistedSnapshot)
    {
        for (var index = 0; index < history.Count; index++)
        {
            var entry = history[index];
            var before = ReferenceEquals(entry.Before, originalSnapshot) ? persistedSnapshot : entry.Before;
            var after = ReferenceEquals(entry.After, originalSnapshot) ? persistedSnapshot : entry.After;
            if (!ReferenceEquals(before, entry.Before) || !ReferenceEquals(after, entry.After))
            {
                history[index] = entry with { Before = before, After = after };
            }
        }
    }
}
