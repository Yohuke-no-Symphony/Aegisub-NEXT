using System.Runtime.InteropServices;

namespace AegiNext.Desktop.Diagnostics;

internal sealed class WindowChromeProbeReport
{
    public int Version { get; } = 2;
    public string Platform { get; } = RuntimeInformation.OSDescription;
    public string Architecture { get; } = RuntimeInformation.ProcessArchitecture.ToString();
    public List<WindowChromeProbeSample> Samples { get; } = [];
    public List<AutoHeightDialogProbeSample> AutoHeightDialogs { get; } = [];
    public List<string> Failures { get; } = [];
    public bool AutomaticChecksCompleted { get; set; }
    public string NativeInteractionStatus { get; } = "Requires manual verification";
}
