using AegiNext.Application.Tasks;
using AegiNext.Desktop.Speech;

namespace AegiNext.Desktop.Workspace;

internal sealed class SpeakerAnalysisTask(WorkbenchSession session,
    Func<AegiTaskExecutionContext, Task<SpeakerAnalysisResult>> analyze) : AegiTask<SpeakerAnalysisResult>
{
    public override string Name => "Workbench.SpeakerAnalysisTask";
    public override string ScopeId => session.TaskScope;
    public override string ScopeDisplayName => session.ProjectDisplayName;
    public override AegiTaskEditRestriction EditRestriction => AegiTaskEditRestriction.None;
    public override IReadOnlyCollection<AegiTaskResource> Resources => [AegiTaskResource.Named("speakers:" + session.TaskScope)];
    protected override Task<SpeakerAnalysisResult> ExecuteResultAsync(AegiTaskExecutionContext context) => analyze(context);
}
