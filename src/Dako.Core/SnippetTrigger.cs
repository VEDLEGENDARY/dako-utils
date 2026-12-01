namespace Dako;

internal sealed class SnippetTrigger(int maximumLength)
{
    private readonly char[] buffer = new char[maximumLength];
    private int length = -1;

    internal bool Collecting => length >= 0;

    internal bool Feed(char character)
    {
        if (character == ';')
        {
            length = 0;
            return true;
        }
        if (Collecting && length < buffer.Length && char.IsAsciiLetterOrDigit(character))
        {
            buffer[length++] = character;
            return true;
        }
        Reset();
        return false;
    }

    internal bool Backspace()
    {
        if (length > 0)
        {
            length--;
            return true;
        }
        Reset();
        return false;
    }

    internal string? Take()
    {
        var result = length > 0 ? new string(buffer, 0, length) : null;
        Reset();
        return result;
    }

    internal void Reset() => length = -1;

    internal static char SingleCharacter(int count, char first) => count == 1 ? first : '\0';
}
