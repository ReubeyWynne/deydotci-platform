namespace Deydotci.Web.Live;

/// <summary>
/// A part of a live list with the most bytes that it is likely to take. Hyper renders a patch only when it sends it, so the
/// size has to be an estimate.
/// </summary>
internal readonly record struct LivePart(Patch Patch, int Size)
{
    /// <summary>The bytes that <paramref name="text"/> can take in HTML, where one character can become a reference such as <c>&amp;#39;</c>.</summary>
    public static int SizeOf(string text) => text.Length * 6;
}

/// <summary>Hyper refuses a patch of more than 64 KiB on a protected stream, so a long list goes out as several patches.</summary>
internal static class LivePatches
{
    public const int Room = 56 * 1024;

    /// <summary>Joins parts, in their order, for as long as they fit in one patch.</summary>
    public static IEnumerable<Patch> Packed(IEnumerable<LivePart> parts)
    {
        var (patch, size) = (Patch.None, 0);
        foreach (var part in parts)
        {
            if (size > 0 && size + part.Size > Room)
            {
                yield return patch;
                (patch, size) = (Patch.None, 0);
            }
            (patch, size) = (patch + part.Patch, size + part.Size);
        }
        if (size > 0) yield return patch;
    }
}
