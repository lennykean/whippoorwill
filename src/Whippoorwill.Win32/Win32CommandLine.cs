using System;
using System.Collections.Generic;
using System.Text;

namespace Whippoorwill.Win32;

/// <summary>Quotes Windows command-line arguments to preserve embedded quotes and trailing backslashes.</summary>
internal static class Win32CommandLine
{
    internal static string Build(string executablePath, IReadOnlyList<string>? arguments)
    {
        var builder = new StringBuilder();
        AppendQuotedArgument(builder, executablePath, forceQuote: true);
        if (arguments is not null)
        {
            foreach (var argument in arguments)
            {
                builder.Append(' ');
                AppendQuotedArgument(builder, argument, forceQuote: false);
            }
        }

        return builder.ToString();
    }

    private static void AppendQuotedArgument(StringBuilder builder, string argument, bool forceQuote)
    {
        if (!forceQuote && argument.Length > 0 && !argument.AsSpan().ContainsAny(' ', '\t', '"'))
        {
            builder.Append(argument);
            return;
        }

        builder.Append('"');
        var backslashes = 0;
        foreach (var ch in argument)
        {
            if (ch == '\\')
            {
                backslashes++;
            }
            else if (ch == '"')
            {
                builder.Append('\\', (backslashes * 2) + 1);
                builder.Append('"');
                backslashes = 0;
            }
            else
            {
                if (backslashes > 0)
                {
                    builder.Append('\\', backslashes);
                    backslashes = 0;
                }

                builder.Append(ch);
            }
        }

        if (backslashes > 0)
        {
            builder.Append('\\', backslashes * 2);
        }

        builder.Append('"');
    }
}
