using AegiNext.Application.Tasks;
using AegiNext.Core.Timing;

namespace AegiNext.Desktop.Speech;

internal sealed record SpeakerAnalysisRequest(MediaTimeRange Range, SpeakerAnalysisModels Models,
    SpeakerVoiceSnapshot VoiceSnapshot, SpeakerNemotronCache NemotronCache, int? ExpectedSpeakerCount,
    string ScratchDirectory, Action<AegiTaskProgress> ReportProgress);
