namespace AegiNext.Media.Processes;

internal sealed class MediaToolProcessLineReader(Func<string, bool> observeLine, Action onProgress)
{
    private const int MAXIMUM_LINE_LENGTH = 4096;
    private readonly char[] buffer = new char[MAXIMUM_LINE_LENGTH];
    private int length;
    private bool skipLineFeed;

    internal void Append(ReadOnlySpan<char> input)
    {
        while (!input.IsEmpty)
        {
            if (skipLineFeed)
            {
                skipLineFeed = false;
                if (input[0] == '\n')
                {
                    input = input[1..];
                    continue;
                }
            }

            var newline = input.IndexOfAny('\r', '\n');
            if (newline < 0)
            {
                AppendPart(input);
                return;
            }

            AppendPart(input[..newline]);
            ObserveLine();
            skipLineFeed = input[newline] == '\r';
            input = input[(newline + 1)..];
        }
    }

    internal void Complete()
    {
        if (length > 0)
        {
            ObserveLine();
        }
    }

    private void AppendPart(ReadOnlySpan<char> input)
    {
        if (length < 0)
        {
            return;
        }

        if (input.Length > buffer.Length - length)
        {
            length = -1;
            return;
        }

        input.CopyTo(buffer.AsSpan(length));
        length += input.Length;
    }

    private void ObserveLine()
    {
        if (length >= 0 && observeLine(new string(buffer, 0, length)))
        {
            onProgress();
        }

        length = 0;
    }
}
