namespace AegiNext.Rendering.Tests.Reference;

/// <summary>Only the parametric external rendering verification is performed when the independent libass library is explicitly configured.</summary>
public sealed class LibassReferenceTheoryAttribute : TheoryAttribute
{
    /// <summary>If the library is not configured, it will be explicitly skipped. If it has been configured but still cannot be loaded, the test will fail.</summary>
    public LibassReferenceTheoryAttribute()
    {
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("AEGINEXT_LIBASS_REFERENCE_PATH")))
        {
            Skip = "Configure AEGINEXT_LIBASS_REFERENCE_PATH to run independent libass reference rendering.";
        }
    }
}
