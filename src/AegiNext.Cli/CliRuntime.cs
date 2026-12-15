using Spectre.Console;

namespace AegiNext.Cli;

/// <summary>The terminal capabilities that can be injected, along with the gradual input mechanisms.</summary>
public sealed class CliRuntime(IAnsiConsole console, bool isInteractive)
{
    public IAnsiConsole Console { get; } = console;

    /// <summary>Determines whether the current command allows for terminal interaction.</summary>
    public bool CanPrompt(CliCommandSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        return isInteractive && Console.Profile.Capabilities.Interactive && !settings.NonInteractive;
    }

    /// <summary>An interactive terminal is required. Otherwise, a message indicating insufficient parameters will be displayed.</summary>
    public void RequireInteractive(bool nonInteractive = false)
    {
        if (!isInteractive || !Console.Profile.Capabilities.Interactive || nonInteractive)
        {
            throw new CliUsageException("Interactive prompts are disabled in this environment. Specify a command and all required options. Use --help for usage.");
        }
    }

    /// <summary>Enter the text. Optional default values or null values are also supported.</summary>
    public Task<string> PromptTextAsync(string title, CancellationToken cancellationToken,
        string? defaultValue = null, bool allowEmpty = false)
    {
        var prompt = new TextPrompt<string>(Markup.Escape(title));
        if (defaultValue is not null)
        {
            prompt.DefaultValue(defaultValue);
        }
        if (allowEmpty)
        {
            prompt.AllowEmpty();
        }
        return Console.PromptAsync(prompt, cancellationToken);
    }

    /// <summary>Select a value from the available options.</summary>
    public Task<string> SelectAsync(string title, IEnumerable<string> choices, CancellationToken cancellationToken)
    {
        var prompt = new SelectionPrompt<string>().Title(Markup.Escape(title)).UseConverter(Markup.Escape).AddChoices(choices);
        return Console.PromptAsync(prompt, cancellationToken);
    }

    /// <summary>Clearly defined confirmation steps are provided.</summary>
    public Task<bool> ConfirmAsync(string title, CancellationToken cancellationToken, bool defaultValue = false)
    {
        return Console.PromptAsync(new ConfirmationPrompt(Markup.Escape(title)) { DefaultValue = defaultValue }, cancellationToken);
    }
}
