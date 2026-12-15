using AegiNext.Core.Projects;
using AegiNext.SubtitleFormats;

namespace AegiNext.Application;

public sealed partial class ProjectEditor
{
    /// <summary>Import the ASS clip and mask animation as a single undoable operation.</summary>
    public void ImportSubtitleLines(AssImportResult imported, string name)
    {
        Apply("Import subtitle format", document => ProjectEditingOperations.ImportSubtitleLines(document, imported, name));
    }

    /// <summary>Import subtitle, individual tracks, and composite layers as a single reversible transaction.</summary>
    public void ImportSubtitleLines(IEnumerable<SubtitleLine> lines, string name)
    {
        Apply("Import subtitle format", document => ProjectEditingOperations.ImportSubtitleLines(document, lines, name));
    }
}
