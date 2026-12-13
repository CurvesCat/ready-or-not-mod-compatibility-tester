namespace RoNCT.Core.Configuration;

/// <summary>
/// Splits a launch-argument string into tokens, honoring double quotes so
/// values like <c>-abslog="C:\My Logs\x.log"</c> or a quoted map name stay
/// single arguments. Backslash is not an escape character (matching cmd/
/// Unreal convention for paths); a quoted run keeps its inner spaces.
/// </summary>
public static class ArgumentTokenizer
{
    public static IReadOnlyList<string> Tokenize(string? value)
    {
        var tokens = new List<string>();
        if (string.IsNullOrWhiteSpace(value))
        {
            return tokens;
        }

        var current = new System.Text.StringBuilder();
        var inQuotes = false;
        var hasToken = false;
        foreach (var c in value)
        {
            if (c == '"')
            {
                inQuotes = !inQuotes;
                hasToken = true;
            }
            else if (char.IsWhiteSpace(c) && !inQuotes)
            {
                if (hasToken)
                {
                    tokens.Add(current.ToString());
                    current.Clear();
                    hasToken = false;
                }
            }
            else
            {
                current.Append(c);
                hasToken = true;
            }
        }
        if (hasToken)
        {
            tokens.Add(current.ToString());
        }
        return tokens;
    }
}
