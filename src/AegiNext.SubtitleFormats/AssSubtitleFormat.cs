using System.Collections.Immutable;
using System.Globalization;
using System.Text;
using AegiNext.Core.Editing;
using AegiNext.Core.Projects;
using AegiNext.Core.Timing;

namespace AegiNext.SubtitleFormats;

/// <summary>ASS v4+ Exchange; effects that are not supported will be counted as losses. Illegal structures and timing will be rejected.</summary>
public static partial class AssSubtitleFormat
{
    /// <summary>Resample the static subtitle layout on the target canvas, maintaining the stable order of dialogue sources.</summary>
    public static AssImportResult Parse(string source, int targetWidth = 1920, int targetHeight = 1080,
        IAssFontWeightResolver? fontWeightResolver = null, ISubtitlePlacementMeasurer? placementMeasurer = null,
        ISubtitleMaskGeometryCombiner? maskGeometryCombiner = null, IAssFontSizeResolver? fontSizeResolver = null)
    {
        return ParseCore(source, targetWidth, targetHeight, fontWeightResolver, placementMeasurer, maskGeometryCombiner,
            fontSizeResolver).Result;
    }

    /// <summary>Import according to the source PlayRes. Do not resample the declared axes; for missing dimensions, use 1920 in width and 1080 in height. Report any issues for diagnosis.</summary>
    public static AssSourceImportResult ParseAtSourceResolution(string source, IAssFontWeightResolver? fontWeightResolver = null,
        ISubtitlePlacementMeasurer? placementMeasurer = null, ISubtitleMaskGeometryCombiner? maskGeometryCombiner = null,
        IAssFontSizeResolver? fontSizeResolver = null)
    {
        return ParseCore(source, null, null, fontWeightResolver, placementMeasurer, maskGeometryCombiner, fontSizeResolver);
    }

    private static AssSourceImportResult ParseCore(string source, int? requestedWidth, int? requestedHeight,
        IAssFontWeightResolver? fontWeightResolver, ISubtitlePlacementMeasurer? placementMeasurer,
        ISubtitleMaskGeometryCombiner? maskGeometryCombiner, IAssFontSizeResolver? fontSizeResolver)
    {
        AssFormatValues.CheckText(source);
        var targetWidth = requestedWidth ?? 1920;
        var targetHeight = requestedHeight ?? 1080;
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(targetWidth);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(targetHeight);
        var rows = source.TrimStart('\uFEFF').Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n').Split('\n');
        var info = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var styleRows = new List<Dictionary<string, string>>();
        var events = new List<Dictionary<string, string>>();
        var section = string.Empty;
        string[]? styleFormat = null;
        string[]? eventFormat = null;
        var sawInfo = false;
        var sawEvents = false;
        var attachments = false;
        foreach (var row in rows)
        {
            var trimmed = row.Trim();
            if (trimmed.Length == 0 || trimmed.StartsWith(';'))
            {
                continue;
            }
            if (trimmed.StartsWith('[') && trimmed.EndsWith(']'))
            {
                section = trimmed;
                sawInfo |= section.Equals("[Script Info]", StringComparison.OrdinalIgnoreCase);
                sawEvents |= section.Equals("[Events]", StringComparison.OrdinalIgnoreCase);
                attachments |= section.Equals("[Fonts]", StringComparison.OrdinalIgnoreCase) || section.Equals("[Graphics]", StringComparison.OrdinalIgnoreCase);
                continue;
            }
            if (!section.Equals("[Script Info]", StringComparison.OrdinalIgnoreCase) && !section.Equals("[V4+ Styles]", StringComparison.OrdinalIgnoreCase) && !section.Equals("[Events]", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }
            var content = row.TrimStart();
            var colon = content.IndexOf(':');
            if (colon < 0)
            {
                throw new InvalidDataException("An ASS line is missing a field separator.");
            }
            var key = content[..colon].Trim();
            var value = content[(colon + 1)..].TrimStart();
            if (section.Equals("[Script Info]", StringComparison.OrdinalIgnoreCase))
            {
                info[key] = value;
            }
            else if (section.Equals("[V4+ Styles]", StringComparison.OrdinalIgnoreCase))
            {
                if (key.Equals("Format", StringComparison.OrdinalIgnoreCase))
                {
                    styleFormat = ParseFormat(value);
                }
                else if (key.Equals("Style", StringComparison.OrdinalIgnoreCase))
                {
                    styleRows.Add(ParseFields(value, styleFormat ?? throw new InvalidDataException("ASS styles are missing a Format declaration.")));
                }
            }
            else if (section.Equals("[Events]", StringComparison.OrdinalIgnoreCase))
            {
                if (key.Equals("Format", StringComparison.OrdinalIgnoreCase))
                {
                    eventFormat = ParseFormat(value);
                    if (!eventFormat[^1].Equals("Text", StringComparison.OrdinalIgnoreCase))
                    {
                        throw new InvalidDataException("ASS Text must be the last dialogue field.");
                    }
                }
                else if (key.Equals("Dialogue", StringComparison.OrdinalIgnoreCase))
                {
                    if (events.Count >= 100000)
                    {
                        throw new InvalidDataException("The ASS dialogue count exceeds the budget.");
                    }
                    events.Add(ParseFields(value, eventFormat ?? throw new InvalidDataException("ASS dialogue is missing a Format declaration.")));
                }
            }
        }
        if (!sawInfo || !sawEvents || info.TryGetValue("ScriptType", out var scriptType) && !scriptType.Equals("v4.00+", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidDataException("Only ASS v4+ files with Script Info and Events sections are supported.");
        }
        var diagnostics = ImmutableArray.CreateBuilder<SubtitleFormatDiagnostic>();
        var script = ReadScriptInfo(info, requestedWidth, requestedHeight, diagnostics);
        var width = script.Width;
        var height = script.Height;
        if (requestedWidth is null)
        {
            ProjectValidator.Validate(new ProjectDocument { Width = width, Height = height });
        }
        targetWidth = script.TargetWidth;
        targetHeight = script.TargetHeight;
        var scaleX = script.ScaleX;
        var scaleY = script.ScaleY;
        var wrapStyle = script.WrapStyle;
        var blurUsesPlayRes = script.BlurUsesPlayRes;
        var blurScaleX = script.BlurScaleX;
        var blurScaleY = script.BlurScaleY;
        var perspectiveDistance = script.PerspectiveDistance;
        var resolution = script.Resolution;
        var fontSizeImport = fontSizeResolver is null ? null : new AssFontSizeConversion(fontSizeResolver);
        var styles = new Dictionary<string, AssStyleDefinition>(StringComparer.Ordinal);
        var unsupportedGeometry = new HashSet<string>(StringComparer.Ordinal);
        foreach (var fields in styleRows)
        {
            var style = ParseStyle(fields, scaleX, scaleY, wrapStyle, resolution, diagnostics,
                new() { ReferenceWidth = targetWidth, ReferenceHeight = targetHeight }, fontSizeImport is not null);
            if (!styles.TryAdd(style.Name, style))
            {
                throw new InvalidDataException("ASS style names are duplicated.");
            }
            if (Get(fields, "BorderStyle", "1") != "1")
            {
                unsupportedGeometry.Add(style.Name);
            }
        }
        var fallback = new AssStyleDefinition("Default", new()
        {
            Scaling = new() { ReferenceWidth = targetWidth, ReferenceHeight = targetHeight },
            FontSize = 20 * scaleY, ShadowBlur = 0,
            WrapMode = wrapStyle == 2 ? SubtitleWrapMode.NO_WRAP : SubtitleWrapMode.NATURAL
        }, SceneColor.White);
        var lines = ImmutableArray.CreateBuilder<SubtitleLine>();
        var clips = ImmutableArray.CreateBuilder<SubtitleClipImport>();
        var layers = ImmutableArray.CreateBuilder<ProjectLayer>();
        AddMissingResolutionDiagnostic(script, requestedWidth is null, diagnostics);
        if (attachments)
        {
            diagnostics.Add(new("Ass.Attachments", "Embedded ASS fonts or images were not imported. Add these assets to the project separately."));
        }
        foreach (var fields in events.OrderBy(row => AssFormatValues.Integer(Get(row, "Layer", "0"))))
        {
            var name = Get(fields, "Style", "Default");
            ProjectValidator.ValidateSubtitleStyleName(name);
            var definition = styles.TryGetValue(name, out var declared) ? declared : fallback;
            var start = AssFormatValues.ParseTime(Required(fields, "Start"));
            var end = AssFormatValues.ParseTime(Required(fields, "End"));
            if (start >= end)
            {
                throw new InvalidDataException("ASS end times must be later than start times.");
            }
            var line = new SubtitleLine { Start = start, End = end, Style = definition.Style, StyleName = name };
            var marginL = AssFormatValues.Number(Get(fields, "MarginL", "0"));
            var marginR = AssFormatValues.Number(Get(fields, "MarginR", "0"));
            var marginV = AssFormatValues.Number(Get(fields, "MarginV", "0"));
            if (marginL != 0 || marginR != 0 || marginV != 0)
            {
                line = line with
                {
                    Style = line.Style with
                    {
                        Margins = new(
                            marginL == 0 ? line.Style.Margins.Left : marginL * scaleX,
                            marginR == 0 ? line.Style.Margins.Right : marginR * scaleX,
                            marginV == 0 ? line.Style.Margins.Vertical : marginV * scaleY)
                    }
                };
            }
            var body = Required(fields, "Text");
            var parsed = new AssTextParser(line, styles, definition.Secondary, scaleX, scaleY, canvasWidth: targetWidth,
                canvasHeight: targetHeight, wrapStyle: wrapStyle, blurScaleX: blurScaleX, blurScaleY: blurScaleY,
                blurUsesPlayRes: blurUsesPlayRes, resolution: resolution, fontWeightResolver: fontWeightResolver,
                dialogueMargins: new(marginL * scaleX, marginR * scaleX, marginV * scaleY),
                placementMeasurer: placementMeasurer, maskGeometryCombiner: maskGeometryCombiner,
                perspectiveDistance: perspectiveDistance, fontSizeImport: fontSizeImport).Parse(body);
            var drawing = AssShapeImport.Convert(body, line, definition, parsed, scaleX, scaleY);
            var importedLine = parsed.Line;
            var keepSubtitle = !drawing.HasDrawing || importedLine.Text.Length > 0;
            if (keepSubtitle)
            {
                var clip = new SubtitleClipImport(importedLine, parsed.Mask,
                    parsed.MaskTracks.AddRange(parsed.PlacementTracks).AddRange(parsed.OpacityTracks).AddRange(parsed.NumericTracks), parsed.ContentOffset)
                {
                    Transform = parsed.Transform
                };
                var nativeLayer = new ProjectLayer
                {
                    Id = importedLine.Id, Kind = LayerKind.SUBTITLE, Name = "Subtitle", SubtitleId = importedLine.Id,
                    Start = importedLine.Start, End = importedLine.End,
                    Mask = clip.Mask, Tracks = clip.Tracks, Transform = clip.Transform, AnimationOffset = clip.ContentOffset
                };
                nativeLayer = nativeLayer with { Tracks = RotationAnimationTrackMigration.Normalize(nativeLayer, importedLine) };
                clip = clip with { Tracks = nativeLayer.Tracks };
                lines.Add(importedLine);
                clips.Add(clip);
                layers.Add(nativeLayer);
            }
            layers.AddRange(drawing.Layers);
            if (layers.Count > 10000)
            {
                throw new InvalidDataException("Expanded ASS subtitle and drawing layers exceed the native 10,000-layer budget.");
            }
            var drawingLayerId = drawing.Layers.IsEmpty ? (Guid?)null : drawing.Layers[0].Id;
            diagnostics.AddRange(parsed.Diagnostics.Where(item => drawing.Layers.IsEmpty ||
                item.Code is not ("Ass.Drawing" or "Ass.DrawingBaseline" or "Ass.TransformLayout" or "Ass.RotationOrigin" or "Ass.WrapModeApproximation"))
                .Select(item => keepSubtitle ? item : item with { SubtitleId = null, LayerId = item.LayerId ?? drawingLayerId }));
            diagnostics.AddRange(drawing.Diagnostics.Select(item => keepSubtitle || item.SubtitleId is null ? item :
                item with { SubtitleId = null, LayerId = item.LayerId ?? drawingLayerId }));
            if (!styles.ContainsKey(name))
            {
                diagnostics.Add(new("Ass.UnknownStyle", $"Style '{name}' does not exist. The default style was used.",
                    SubtitleId: keepSubtitle ? line.Id : null, LayerId: drawingLayerId));
            }
            if (Get(fields, "Effect", "").Length > 0)
            {
                diagnostics.Add(new("Ass.Effect", "The ASS dialogue Effect field was not imported.",
                    SubtitleId: keepSubtitle ? line.Id : null, LayerId: drawingLayerId));
            }
            if (unsupportedGeometry.Contains(name))
            {
                diagnostics.Add(new("Ass.StyleGeometry", "The ASS style background box was not imported.",
                    SubtitleId: keepSubtitle ? line.Id : null, LayerId: drawingLayerId));
            }
        }
        return new(width, height, new(lines.ToImmutable(), diagnostics.ToImmutable())
        {
            Clips = clips.ToImmutable(), Layers = layers.ToImmutable()
        });
    }

    /// <summary>Export subtitles and supported static shapes in project drawing order. Round dialogue endpoints down to centiseconds.</summary>
    public static SubtitleFormatWriteResult Write(ProjectDocument document, MediaTime timeOffset = default,
        ISubtitlePlacementMeasurer? placementMeasurer = null, IAssFontSizeResolver? fontSizeResolver = null)
    {
        ProjectValidator.Validate(document);
        var diagnostics = ImmutableArray.CreateBuilder<SubtitleFormatDiagnostic>();
        var fontSizes = fontSizeResolver is null ? null : new AssExportFontSizes(fontSizeResolver, diagnostics);
        document = AssEffectInstanceProjection.Create(document, diagnostics);
        var sourceDocument = document;
        document = CanvasProjection(document);
        var result = new StringBuilder();
        result.AppendLine("[Script Info]").AppendLine("ScriptType: v4.00+")
            .AppendLine("PlayResX: " + document.Width.ToString(CultureInfo.InvariantCulture))
            .AppendLine("PlayResY: " + document.Height.ToString(CultureInfo.InvariantCulture))
            .AppendLine("LayoutResX: " + document.Width.ToString(CultureInfo.InvariantCulture))
            .AppendLine("LayoutResY: " + document.Height.ToString(CultureInfo.InvariantCulture))
            .AppendLine("YCbCr Matrix: None").AppendLine("WrapStyle: 1").AppendLine("ScaledBorderAndShadow: yes").AppendLine();
        result.AppendLine("[V4+ Styles]").AppendLine("Format: Name, Fontname, Fontsize, PrimaryColour, SecondaryColour, OutlineColour, BackColour, Bold, Italic, Underline, StrikeOut, ScaleX, ScaleY, Spacing, Angle, BorderStyle, Outline, Shadow, Alignment, MarginL, MarginR, MarginV, Encoding");
        var styles = AssStyleTable.Write(document.Subtitles, result, diagnostics, fontSizes);
        var graphicStyle = document.Layers.Any(layer => layer.Kind == LayerKind.SHAPE)
            ? AssShapeWriter.WriteStyle(styles.Values.Select(style => style.Name), result) : string.Empty;
        var reportedDiagnostics = new HashSet<(Guid? SubtitleId, string Code)>();
        result.AppendLine().AppendLine("[Events]").AppendLine("Format: Layer, Start, End, Style, Name, MarginL, MarginR, MarginV, Effect, Text");
        var byId = document.Subtitles.ToDictionary(line => line.Id);
        var order = 0;
        var exportedCount = 0;
        foreach (var layer in new ProjectClipIndex(document).LayersInDrawingOrder)
        {
            if (layer.Kind != LayerKind.SUBTITLE)
            {
                var drawing = AssShapeWriter.Write(layer, new(document.Width, document.Height), timeOffset, diagnostics);
                if (drawing is not null)
                {
                    if (AssExportPrecision.EventTimeCollapses(layer.Start + timeOffset, layer.End + timeOffset))
                    {
                        diagnostics.Add(new("Ass.EventTimeCollapsed", AssExportPrecision.COLLAPSED_EVENT_MESSAGE, LayerId: layer.Id));
                        order++;
                        continue;
                    }
                    if (exportedCount++ >= 100000)
                    {
                        throw new InvalidDataException("The total exported ASS dialogue count exceeds the 100,000-entry budget.");
                    }
                    result.AppendLine(string.Create(CultureInfo.InvariantCulture,
                        $"Dialogue: {order}," +
                        $"{AssFormatValues.Time(layer.Start + timeOffset, MediaTimeRounding.FLOOR)}," +
                        $"{AssFormatValues.Time(layer.End + timeOffset, MediaTimeRounding.FLOOR)}," +
                        $"{graphicStyle}," +
                        $"," +
                        $"0," +
                        $"0," +
                        $"0," +
                        $"," +
                        $"{drawing}"));
                }
                order++;
                continue;
            }
            var line = byId[layer.SubtitleId!.Value];
            if (line.Start + timeOffset < MediaTime.Zero)
            {
                throw new InvalidDataException($"ASS subtitle {line.Id} has a negative external start time of {line.Start + timeOffset}. Adjust the interval or playback origin; it will not be clipped automatically.");
            }
            if (AssExportPrecision.EventTimeCollapses(line.Start + timeOffset, line.End + timeOffset))
            {
                diagnostics.Add(new("Ass.EventTimeCollapsed", AssExportPrecision.COLLAPSED_EVENT_MESSAGE, SubtitleId: line.Id));
                order++;
                continue;
            }
            if (line.Style.FontAssetId.HasValue)
            {
                diagnostics.Add(new("Ass.FontResource", "ASS files do not include project-embedded fonts. Install the corresponding fonts in the playback environment.", SubtitleId: line.Id));
                reportedDiagnostics.Add((line.Id, "Ass.FontResource"));
            }
            if (line.Style.TextAlign is { } textAlign && (int)textAlign != (int)line.Style.Alignment % 3)
            {
                diagnostics.Add(new("Ass.TextAlign", "ASS alignment anchors cannot independently preserve project text alignment. Text alignment corresponding to the placement anchor was used during export.", SubtitleId: line.Id));
            }
            if (!line.Style.LineHeight.Equals(1.2))
            {
                diagnostics.Add(new("Ass.LineHeight", "ASS does not support custom project line heights.", SubtitleId: line.Id));
            }
            var exportedFontSize = line.Style.FontSize * (fontSizes?.GetMultiplier(line.Style, line.Id) ?? 1);
            AssExportPrecision.AddStyle(line.Style with { FontSize = exportedFontSize }, line.Id, diagnostics, includeBlur: false);
            AssExportPrecision.AddTime(line.Start + timeOffset, line.End + timeOffset, line.Id, diagnostics);
            if (layer.Blur > 0)
            {
                diagnostics.Add(new("Ass.LayerBlur", "ASS text-edge blur cannot represent project whole-layer blur. Whole-layer blur was omitted during export.", SubtitleId: line.Id));
            }
            var conversion = new AssEventConversionContext(sourceDocument, layer, line, placementMeasurer, diagnostics);
            var margins = styles[line.Id].DialogueMargins;
            foreach (var sample in AssMaskSampling.Samples(document, layer, line, diagnostics, timeOffset))
            {
                if (exportedCount++ >= 100000)
                {
                    throw new InvalidDataException("The total ASS dialogue count after mask expansion exceeds the 100,000-entry budget.");
                }
                var sampleLine = line with { Start = sample.Start, End = sample.End };
                var body = AssTextWriter.Write(sampleLine, sample.ContentTime, conversion: conversion,
                    eventOrigin: conversion.EventOrigin(sample, timeOffset), canvasUnits: true, exportStyle: styles[line.Id],
                    fontSizes: fontSizes);
                foreach (var diagnostic in body.Diagnostics)
                {
                    if (reportedDiagnostics.Add((diagnostic.SubtitleId, diagnostic.Code)))
                    {
                        diagnostics.Add(diagnostic);
                    }
                }
                var placement = conversion.PlacementTags(sample, timeOffset, styles[line.Id]);
                var opacity = conversion.OpacityTags(sample, timeOffset);
                var maskTags = sample.Tags.Length == 0 ? string.Empty : "{" + sample.Tags + "}";
                result.AppendLine(string.Create(CultureInfo.InvariantCulture,
                    $"Dialogue: {order}," +
                    $"{AssFormatValues.Time(sample.Start + timeOffset, MediaTimeRounding.FLOOR)}," +
                    $"{AssFormatValues.Time(sample.End + timeOffset, MediaTimeRounding.FLOOR)}," +
                    $"{styles[line.Id].Name},,{AssFormatValues.Number(margins.Left)}," +
                    $"{AssFormatValues.Number(margins.Right)}," +
                    $"{AssFormatValues.Number(margins.Vertical)}," +
                    $"," +
                    $"{placement}{opacity}{maskTags}{body.Text}"));
            }
            order++;
        }
        var text = result.ToString();
        AssFormatValues.CheckText(text);
        return new(text, diagnostics.DistinctBy(diagnostic => (diagnostic.SubtitleId, diagnostic.LayerId, diagnostic.Code)).ToImmutableArray());
    }

    private static ProjectDocument CanvasProjection(ProjectDocument document)
    {
        var scales = document.Subtitles.ToDictionary(line => line.Id,
            line => SubtitleStyleScaling.GetScaleFactor(line.Style.Scaling, document.Width, document.Height));
        if (scales.Values.All(scale => scale.Equals(1d)))
        {
            return document;
        }
        return document with
        {
            Subtitles = document.Subtitles.Select(line => SubtitleStyleScaling.ToCanvasUnits(line,
                document.Width, document.Height)).ToImmutableArray(),
            Layers = document.Layers.Select(layer => layer.SubtitleId is { } id && !scales[id].Equals(1d)
                ? layer with { Tracks = SubtitleStyleScaling.ScaleDimensions(layer.Tracks, scales[id]) } : layer).ToImmutableArray()
        };
    }

    private static AssStyleDefinition ParseStyle(Dictionary<string, string> row, double sx, double sy, int wrapStyle,
        AssResolutionContext resolution, ImmutableArray<SubtitleFormatDiagnostic>.Builder diagnostics,
        SubtitleScalingSettings scaling, bool convertFontSize)
    {
        var spacing = Math.Max(AssFormatValues.Number(Get(row, "Spacing", "0")), 0) * sx;
        if (!double.IsFinite(spacing) || spacing is < -4096 or > 4096)
        {
            diagnostics.Add(new("Ass.LetterSpacingRange", $"Resampled letter spacing for ASS style {Required(row, "Name")} exceeds the native range. The letter spacing was ignored and other style properties were preserved."));
            spacing = 0;
        }
        var style = new SubtitleStyle
        {
            Scaling = scaling,
            FontFamily = Required(row, "Fontname"), FontSize = AssFormatValues.Number(Required(row, "Fontsize")) * sy,
            LetterSpacing = spacing, WrapMode = wrapStyle == 2 ? SubtitleWrapMode.NO_WRAP : SubtitleWrapMode.NATURAL,
            Fill = AssFormatValues.Color(Required(row, "PrimaryColour")), Stroke = AssFormatValues.Color(Get(row, "OutlineColour", "&H00000000")),
            ShadowColor = AssFormatValues.Color(Get(row, "BackColour", "&H00000000")),
            Bold = AssFormatValues.Integer(Get(row, "Bold", "0")) != 0, Italic = AssFormatValues.Integer(Get(row, "Italic", "0")) != 0,
            Underline = AssFormatValues.Integer(Get(row, "Underline", "0")) != 0, Strikethrough = AssFormatValues.Integer(Get(row, "StrikeOut", "0")) != 0,
            StrokeWidth = resolution.Stroke(Math.Max(AssFormatValues.Number(Get(row, "Outline", "0")), 0)),
            ShadowOffset = resolution.Shadow(Math.Max(AssFormatValues.Number(Get(row, "Shadow", "0")), 0)),
            ShadowBlur = 0, Alignment = AssFormatValues.Alignment(AssFormatValues.Integer(Get(row, "Alignment", "2"))),
            Margins = new(
                AssFormatValues.Number(Get(row, "MarginL", Get(row, "MarginV", "0"))) * sx,
                AssFormatValues.Number(Get(row, "MarginR", Get(row, "MarginV", "0"))) * sx,
                AssFormatValues.Number(Get(row, "MarginV", "0")) * sy)
        };
        if (resolution.ApproximatesStroke && style.StrokeWidth > 0)
        {
            diagnostics.Add(new("Ass.BorderResampling", "ASS stroke has different horizontal and vertical resampling ratios. It was approximated as a single native stroke width using their geometric mean."));
        }
        AssFontSizeConversion.ValidateSourceStyle(style, convertFontSize);
        return new(Required(row, "Name"), style, AssFormatValues.Color(Get(row, "SecondaryColour", "&H000000FF")))
        {
            Scale = new(Math.Max(AssFormatValues.Number(Get(row, "ScaleX", "100")), 0) / 100,
                Math.Max(AssFormatValues.Number(Get(row, "ScaleY", "100")), 0) / 100),
            Rotation = AssFormatValues.Number(Get(row, "Angle", "0"))
        };
    }

    private static string[] ParseFormat(string value)
    {
        var format = value.Split(',', StringSplitOptions.TrimEntries);
        if (format.Length == 0 || format.Any(string.IsNullOrEmpty) || format.Distinct(StringComparer.OrdinalIgnoreCase).Count() != format.Length)
        {
            throw new InvalidDataException("ASS Format contains duplicate or empty fields.");
        }
        return format;
    }

    private static Dictionary<string, string> ParseFields(string value, string[] format)
    {
        var values = value.Split(',', format.Length);
        if (values.Length != format.Length)
        {
            throw new InvalidDataException("ASS field counts do not match.");
        }
        return format.Select((field, index) => (field, Value: field.Equals("Text", StringComparison.OrdinalIgnoreCase) ? values[index] : values[index].Trim()))
            .ToDictionary(pair => pair.field, pair => pair.Value, StringComparer.OrdinalIgnoreCase);
    }

    private static string Required(Dictionary<string, string> fields, string key) => fields.TryGetValue(key, out var value) ? value : throw new InvalidDataException("ASS is missing the " + key + " field.");
    private static string Get(Dictionary<string, string> fields, string key, string fallback) => fields.TryGetValue(key, out var value) ? value : fallback;
}
