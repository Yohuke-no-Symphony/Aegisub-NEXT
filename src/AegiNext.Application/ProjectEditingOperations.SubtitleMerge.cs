using AegiNext.Core.Projects;

namespace AegiNext.Application;

public static partial class ProjectEditingOperations
{
    /// <summary>Prepare atomic entries in chronological order. Combine multiple sentences together, preserving the identity and style of the first sentence. Also, continue to use the lossless merging mechanism.</summary>
    public static ProjectDocument MergeSubtitles(ProjectDocument document, IEnumerable<Guid> subtitleIds, string separator = "\n")
    {
        ProjectValidator.Validate(document);
        ArgumentNullException.ThrowIfNull(subtitleIds);
        var ids = subtitleIds.ToArray();
        if (ids.Length < 2 || ids.Distinct().Count() != ids.Length)
        {
            throw new ArgumentException("To merge subtitles, you must select at least two different subtitles.", nameof(subtitleIds));
        }

        var lines = ids.Select(id => document.Subtitles[SubtitleIndex(document, id)]).OrderBy(line => line.Start).ToArray();
        var prepared = document;
        foreach (var line in lines.Skip(1))
        {
            prepared = MergeSubtitles(prepared, lines[0].Id, line.Id, separator);
        }

        return prepared;
    }
}
