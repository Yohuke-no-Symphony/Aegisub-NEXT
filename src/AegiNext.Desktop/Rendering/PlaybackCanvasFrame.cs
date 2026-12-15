using AegiNext.Core.Projects;
using AegiNext.Core.Timing;
using AegiNext.Media.Preview;
using AegiNext.Rendering.Fonts;

namespace AegiNext.Desktop.Rendering;

internal sealed record PlaybackCanvasFrame(ProjectDocument Document, MediaTime Time, SdrVideoFrame? Background,
    string Directory, SystemFontCatalog? Fonts, PlaybackPauseHandoff? PauseHandoff);
