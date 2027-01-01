namespace ServiceLib.Common;

/// <summary>
/// mozhnovpn://pair/&lt;CODE&gt; deep link handling.
/// </summary>
public static class PairDeepLink
{
    private const string Scheme = "mozhnovpn://pair/";
    private static string? _pendingCode;

    public static void SetFromArgs(string[]? args)
    {
        if (args == null)
        {
            return;
        }
        foreach (var arg in args)
        {
            if (arg.IsNullOrEmpty() || !arg.StartsWith(Scheme, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }
            var code = arg[Scheme.Length..].Trim().TrimEnd('/').ToUpperInvariant();
            if (code.IsNotEmpty())
            {
                _pendingCode = code;
            }
        }
    }

    public static string? Consume()
    {
        var code = _pendingCode;
        _pendingCode = null;
        return code;
    }
}
