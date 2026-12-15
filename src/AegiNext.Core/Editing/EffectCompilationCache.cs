using System.Globalization;
using AegiNext.Core.Effects;
using AegiNext.Core.Projects;

namespace AegiNext.Core.Editing;

/// <summary>The bounded execution plan is stored in the cache owned by the scene preparation service; upstream manual animation values are not included in the compilation process.</summary>
public sealed class EffectCompilationCache
{
    private const int MAXIMUM_ENTRIES = 256;
    private readonly Lock gate = new();
    private readonly Dictionary<EffectPlanCacheKey, CompiledEffectScript> plans = [];
    private readonly Queue<EffectPlanCacheKey> order = [];
    private readonly Dictionary<string, (EffectScript Script, bool ReadsKaraokeState)> scripts = new(StringComparer.Ordinal);

    public long CompilationCount { get; private set; }

    internal CompiledEffectScript GetOrCompile(EffectInstance instance, ProjectLayer layer, SubtitleLine? subtitle,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var range = instance.TargetContext?.TextRangeId is { } id
            ? subtitle?.AnimationRanges.FirstOrDefault(value => value.Id == id) : null;
        var topology = layer.Mask is VectorClipMask mask
            ? string.Join(';', mask.Contours.Select(contour => contour.Id.ToString("D") + ":" +
                string.Join(',', contour.Nodes.Select(node => node.Id))))
            : layer.Mask?.GetType().Name ?? string.Empty;
        var parameters = string.Concat(instance.Parameters.OrderBy(pair => pair.Key, StringComparer.Ordinal)
            .Select(pair => EncodePart(pair.Key) + EncodePart(pair.Value.ToSource())));
        lock (gate)
        {
            if (!scripts.TryGetValue(instance.Source, out var cached))
            {
                var script = EffectScriptParser.Parse(instance.Source);
                cached = (script, script.Statements.Any(statement => statement.ReadsKaraokeState));
                if (scripts.Count >= MAXIMUM_ENTRIES)
                {
                    scripts.Clear();
                }
                scripts.Add(instance.Source, cached);
            }
            var timing = default(EffectKaraokeTimingKey);
            if (subtitle?.Karaoke.IsDefaultOrEmpty == false)
            {
                timing = cached.Script.UsesKaraokeUnit(instance.Parameters)
                    ? new(true, subtitle.Karaoke)
                    : new(cached.ReadsKaraokeState, default);
            }
            var key = new EffectPlanCacheKey(layer.Id, instance.Id, instance.Source, parameters,
                instance.Start, instance.End, layer.End - layer.Start, layer.AnimationOffset, layer.Kind,
                subtitle?.Id, subtitle?.Text ?? string.Empty, instance.TargetContext,
                range?.Utf16Start ?? 0, range?.Utf16Length ?? 0, topology, timing);
            if (plans.TryGetValue(key, out var existing))
            {
                return existing;
            }
            var plan = EffectScriptCompiler.CompileInstance(cached.Script, instance, layer, subtitle, cancellationToken);
            if (plans.Count >= MAXIMUM_ENTRIES)
            {
                plans.Remove(order.Dequeue());
            }
            plans.Add(key, plan);
            order.Enqueue(key);
            CompilationCount++;
            return plan;
        }
    }

    private static string EncodePart(string value) => value.Length.ToString(CultureInfo.InvariantCulture) + ":" + value;
}
