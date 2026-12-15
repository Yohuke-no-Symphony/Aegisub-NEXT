using System.Collections.Immutable;

namespace AegiNext.Application.Presets;

/// <summary>Bind to the repository and commit the revised preview. Keep the same read-input for confirmation before committing it.</summary>
public sealed class EffectLibraryImportPlan
{
    internal EffectLibraryImportPlan(EffectLibraryRepository owner, Guid expectedRevision,
        ImmutableArray<EffectLibraryImportRow> rows, ImmutableArray<EffectLibraryImportEntry> entries)
    {
        Owner = owner;
        ExpectedRevision = expectedRevision;
        Rows = rows;
        Entries = entries;
    }

    public Guid ExpectedRevision { get; }
    public ImmutableArray<EffectLibraryImportRow> Rows { get; }
    internal EffectLibraryRepository Owner { get; }
    internal ImmutableArray<EffectLibraryImportEntry> Entries { get; }
}
