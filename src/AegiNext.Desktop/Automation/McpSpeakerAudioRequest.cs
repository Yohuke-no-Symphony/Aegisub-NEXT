using AegiNext.Desktop.Workspace;
using AegiNext.Mcp.Protocol;

namespace AegiNext.Desktop.Automation;

internal sealed record McpSpeakerAudioRequest(Guid ResultId, SpeakerTurnPreview Turn, string Source)
{
    internal void VerifyCurrent(WorkbenchSession session)
    {
        var current = WorkbenchSession.FindSpeakerTurn(session.GetSpeakerPreview(ResultId), Turn.Id);
        if (current != Turn)
        {
            throw new McpOperationException("speaker_turn_changed", "The selected turn changed. Read get_speaker_result again.");
        }
    }

    internal async Task WriteAsync(WorkbenchSession session, string path, CancellationToken token)
    {
        VerifyCurrent(session);
        await session.WriteSpeakerAudioAsync(ResultId, Turn.Id, Source == "target", path, token);
        VerifyCurrent(session);
    }
}
