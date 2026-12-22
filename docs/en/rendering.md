# Rendering integration

[English](rendering.md) · [简体中文](../zh-cn/rendering.md) · [All guides](README.md)

## Use the scene renderer

`src/AegiNext.Rendering` provides UI-independent shaping and scene rendering. Evaluate an immutable project, prepare its resources, and use `ProjectSceneRenderer` for preview/export. Each thread owns its renderer and disposable surfaces; Core remains free of graphics dependencies.

The scene supports subtitles, shapes, images, keyframes, cubic paths, karaoke, Clip masks, blur, and extended blending. The workbench exposes image import and placement through Project assets, plus shape creation, path editing, and image cropping through Drawing tools. Legacy group structures remain subject to the migration limits in [Architecture](architecture.md#time-and-storage).

## Pixel contract

| Field | Meaning |
|---|---|
| Storage | Tight top-down RGBA Half/F16 |
| Color | Extended linear BT.709/sRGB primaries; finite negative/>1 RGB allowed |
| Alpha | Premultiplied, 0–1; zero alpha requires zero RGB |
| White | Explicit `ReferenceWhiteNits`, default 203; channel 1 is reference white |
| Coordinates | Top-left origin, X right/Y down, target pixels |
| Composition | Linear source-over; surfaces must agree on reference white |

Copy pixels into caller-owned storage; do not expose borrowed native memory. Preview converts only the final composed image to SDR BGRA8. Rendering retains F16 internally; export copies premultiplied linear RGBA F32 into the native compositor, which combines it with original media frames. Display pixels never feed encoding.

## Text and editing geometry

`TextShaper` takes explicit font bytes, size, direction, language, and optional letter spacing in pixels. Spacing is applied between shaped clusters, preserving combining marks, ligatures, and Arabic joining. Glyph clusters use UTF-16 indices, not character counts. A line has no trailing spacing; inline/font run boundaries add one gap. Negative spacing is supported even when the total advance becomes negative. Its run API requires valid single-line/single-script text; callers perform segmentation, and mixed bidi/per-run fallback remain incomplete.

Subtitle layout supports multiple lines, wrapping, and grapheme karaoke. `SubtitleTextLayout.Bounds` extends glyph bounds by the shaped spaces at both ends of each explicit line. `InkBounds` tracks only glyphs and decorations. Blank text uses a logical editing box. Anchor is relative to the canvas, Pivot to the layout box, and Offset is in pixels. Stroke, shadow, and blur leave Pivot unchanged. `GetLayerGeometry` shares the layout box and transforms with drawing, hit testing, and dragging.

`SubtitleStyle.WrapMode` defaults to `GRAPHEME`, preserving existing projects. `NATURAL` prefers Unicode line breaks from [Uax14Net 1.1.0](https://github.com/routersys/Uax14Net), with grapheme fallback for oversized words. Groups joined by NBSP, narrow NBSP, or word joiner stay together and may overflow the canvas. `NO_WRAP` uses only explicit newlines. Negative-spacing wrapping measures paragraph cluster geometry once and shapes the selected lines. After reshaping, the renderer checks the line width including edge spaces again. An overflowing line uses a bounded binary search of earlier breaks, preserving indivisible groups. It does not repeatedly shape every growing prefix.

`FillBlur` and `StrokeBlur` independently blur their paints. They retain the existing separate `ShadowBlur` and whole-layer `Blur`; padding includes the paint blur extent, while editing bounds and Pivot remain based on the unblurred layout box. Animated letter spacing, fill blur, and stroke blur override the corresponding inline values. The `EvaluatedLayer` overloads of `MeasureSubtitleTextLayout` and `MeasureSubtitlePlacement` use the same animated spacing as drawing. The `SubtitleLine` overloads and `RenderSubtitlePreview` remain static style previews.

The renderer keeps at most 256 layouts in an LRU cache and one latest animated layout per layer. Eviction releases owned text blobs without discarding font shapers; document changes and renderer disposal release all layout and font resources. Returned editing geometry snapshots do not borrow these native resources.

## Text range property animation

`AnimationTrackTarget` identifies a property, an optional text range ID, and a normal/active/inactive painting state. Mask nodes and text ranges are mutually exclusive. `SubtitleLine.AnimationRanges` stores grapheme-safe UTF-16 half-open ranges with local pixel Offset, scale, XYZ rotation, perspective distance, projection compensation, and a pivot mode. Ranges may overlap: later ranges override the same painting property, and local projections compose in saved order. A scoped Normal `POSITION` track evaluates the range Offset, whose default is `(0, 0)`.

Font size and letter spacing reshape and reflow text at each evaluated time. Fill, stroke, and shadow color/offset/blur apply after layout. Karaoke states share normal-state geometry: normal animations precede static karaoke appearance, state animations follow it, and outline-step inactive stroke hiding applies last.

Local translation, scale, and rotation preserve layout occupancy. A range center uses the current untransformed layout, with one shared center across multiple lines; imported ASS ranges can use the subtitle anchor. Offset translates the transformed range geometry in subtitle-local pixels before layer composition. Partial ligature selections retain the original shaping and transform only owned ink. Zero scale remains editable in the property panel, and singular matrices do not cause hit-test errors.

`MeasureSubtitleTextLayout(document, evaluatedLayer)` includes transformed grapheme geometry. `GetLayerGeometry` reports visible bounds and provides `ContainsWorldPoint` for precise picking. Static subtitle editing retains the `SubtitleLine` overload. Typography changes invalidate layout; paint and local transform changes reuse shaping. Frame cache identity includes values for every complete animation target.

Native color animation defaults to linear RGB interpolation. ASS-origin tracks can use `SRGB` interpolation while stored and evaluated colors remain linear; alpha is never encoded. Ordered operations retain source order and component masks for RGB, alpha, or shadow axes. Relative font size uses multiplication. Font-size operations must be provably valid throughout; conservative validation may reject combinations that rely on synchronized cancellation.

`Keyframe.Reverse` and `AnimationCurve.Reverse` preserve a time-reversed interpolation curve, including clipped phases and component curves. Pingpong therefore reverses a POWER leg exactly rather than replaying its forward acceleration. Curve slicing and composition retain this flag; frame-cache identity includes the resulting evaluated values. DSL version 2 bakes grouping into native ranges and tracks at application time; rendering does not tokenize text or run template clocks.

## Flat-plane projection

Core's `SceneProjection` defines the shared projection for drawing, bounds, picking, and editing. Coordinates have X right, Y down, and positive Z away from the camera. Scale the local plane, then rotate around Z, X, and Y using right-hand rotations. With local pivot `p`, output center `C`, static three-dimensional compensation `T`, and distance `d`:

```text
V = T + Ry · Rx · Rz · Scale · (point − p, 0)
output = C + d · V.xy / (d + V.z)
```

For a layer, `C` is native base placement plus evaluated Position; for a range it is its resolved local pivot plus Offset. Default distance is 312.5 project pixels; valid distances are 0.001–1e9. `ROTATION_3D` is an XYZ Vector3 target with shared keyframe times and optional component curves; perspective distance is a separate scalar target. Legacy scalar rotation IDs are normalized on load, preserving the union of keyframe times and each curve's phase. Mixed legacy keyframe/ordered axes become masked ordered operations with exact component curves. Evaluation preserves unwrapped angles and shares the same path in preview and export.

`ProjectionTranslation` is static compensation, not an animation target. A Pivot edit adds `Ry · Rx · Rz · Scale · Δp` to it using the current frame; a range also subtracts `Δp` from Offset to keep its output center fixed. This preserves every projected local point at that frame while leaving tracks untouched. Pure 2D placement retains its existing Offset compensation.

Each projection stage clips at `(d + V.z) / d >= 1/16384`, preserving all stage constraints when ranges compose. Rejecting a final homography denominator alone is incorrect: two camera-back stages can multiply to a positive denominator, and several legal small denominators can multiply below one stage's threshold. Camera-back content is empty; back-facing planes remain visible. Projection that degenerates to a line or point, or has an unstable inverse, does not expose inverse pointer editing.

`ProjectLayerGeometry` exposes the clipped visible polygon and validated forward/inverse mapping. Whole-plane text keeps its original layout bounds and Pivot. Transformed ranges use their per-grapheme projection chains. Cubic paths retain their source control points and are sampled adaptively for projected overlays and picking. Render targets stay bounded to the viewport rather than allocating surfaces from potentially enormous projected bounds.

ASS is an exchange boundary. Its angle convention negates the native axes; `\org` resolves through native placement and Pivot. Complete `LayoutRes` defines the imported camera scale, otherwise the known target canvas supplies storage resolution. Nondefault distance, nonzero compensation, and unsupported whole/range coupling produce explicit conversion diagnostics rather than combining Euler values.

## Clip masks

Render the complete subtitle and its own blur first, then clip in project coordinates before parent composition. Masks affect only their Clip; subtitle/parent transforms do not move them. `Placement` reuses `LayerPosition`: Anchor is relative to the project canvas, Pivot to a fixed `ReferenceFrame`, and Offset uses pixels. Independent `MaskTransform` holds animated translation, scale, and rotation. Capture the frame from the static source geometry's exact Bézier bounds, with at least one logical pixel per axis; node morphing does not change it. Existing geometry coordinates need no rebasing.

Core's `ClipMaskPlacementGeometry` resolves one double-precision matrix: `T(Anchor × CanvasSize + Offset + Position) × R × S × T(-LocalPivot)`. Rendering, canvas editing, and ASS exchange receive the project canvas dimensions explicitly; output scaling is applied separately. Preserve contour direction/nonzero winding and inversion. Preview cache identity includes evaluated mask geometry, Placement, and ReferenceFrame. Zero scale remains valid for persistence and forward rendering; operations requiring inverse mapping reject singular matrices.

## Optional macOS HDR diagnostic

On macOS, build the native libraries with `pwsh -NoProfile -File ./build-native.ps1 -Configuration Debug`. Then start `AegiNext.Desktop` in Rider using Debug and the `--hdr-probe` argument. For a command-line launch, use Debug in the [dotnet run command](building.md#launch) and append `-- --hdr-probe`. The probe presents F16 through Media → Vulkan/MoltenVK/libplacebo → FP16 Linear Display P3/CAMetalLayer EDR.

The upload uses explicit reference-white normalization and current display headroom. Nominal 203 nits is an application scale, not measured screen brightness. Creation/presentation/destruction obey main-thread ownership; close awaits native destruction. Dependency locks are in `native/dependencies.json`.

## Verify

```powershell
dotnet test Tests/AegiNext.Rendering.Tests/AegiNext.Rendering.Tests.csproj -c Release
```

Tests load real Skia/HarfBuzz libraries and pinned [font fixtures](../../Tests/AegiNext.Rendering.Tests/Fixtures/README.md). Check pixels, alpha, geometry, and extended values. Offscreen readback and tags do not establish physical HDR appearance; display validation needs the target screen.
