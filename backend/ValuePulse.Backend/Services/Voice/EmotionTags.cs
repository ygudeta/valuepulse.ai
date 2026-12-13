using System.Text.RegularExpressions;

namespace ValuePulse.Backend.API.Services.Voice;

/// <summary>
/// One tag style for agents: [laugh], [sigh], [pause]. People and models also write &lt;laugh&gt; or (laugh); all three are
/// read as the same tag, then written in the form the chosen engine understands. A tag the engine cannot voice is removed,
/// never spoken aloud.
/// </summary>
public static class EmotionTags
{
    public static readonly string[] Known = { "laugh", "sigh", "pause" };

    public sealed record Result(string Text, IReadOnlyList<string> Dropped);

    // [x] and <x> may hold any short letters-only word (unknown ones are dropped); (x) only counts when x is a known tag,
    // so ordinary asides such as "(see below)" stay in the text.
    private static readonly Regex Bracketed = new(@"\[\s*([A-Za-z][A-Za-z ]{0,19}?)\s*\]|<\s*([A-Za-z][A-Za-z ]{0,19}?)\s*>|\(\s*(laugh|sigh|pause)\s*\)", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    /// <summary>How an engine writes each known tag; null means it cannot voice it.</summary>
    private static string? Form(string engine, string tag) => (engine, tag) switch
    {
        ("chatterbox", "laugh") => "[laugh]",
        ("chatterbox", "sigh") => "[sigh]",
        ("orpheus", "laugh") => "<laugh>",
        ("orpheus", "sigh") => "<sigh>",
        (_, "pause") => "...",
        _ => null,
    };

    public static Result Normalise(string? text, string engine)
    {
        var dropped = new List<string>();
        var s = Bracketed.Replace(text ?? "", m =>
        {
            var word = (m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Success ? m.Groups[2].Value : m.Groups[3].Value).Trim().ToLowerInvariant();
            // several words in brackets are ordinary text ("[not approved]"), not a tag: keep them
            if (word.Contains(' ')) return m.Value;
            if (Array.IndexOf(Known, word) < 0) { dropped.Add(word); return ""; }
            var form = Form(engine, word);
            if (form == null) { dropped.Add(word); return ""; }
            return form;
        });
        // "Sure. ..." reads badly: a pause right after punctuation is already a pause
        s = Regex.Replace(s, @"([.,!?;:])\s*\.\.\.", "$1");
        s = Regex.Replace(s, @"[ \t]{2,}", " ");
        // only real punctuation loses the space before it, not a word that starts with a dot (".NET", ".wav")
        s = Regex.Replace(s, @"\s+([.,!?;:])(?=$|[\s.,!?;:""')\]])", "$1");
        return new Result(s.Trim(), dropped);
    }
}
