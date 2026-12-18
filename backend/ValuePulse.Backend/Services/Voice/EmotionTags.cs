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

    // emoji and other pictographs (with their joiners, skin tones and variation selectors): an engine reads them by name
    // ("robot face"), so they are removed before speaking; the chat keeps them
    private static readonly Regex Pictographs = new(@"(?:\p{Cs}{2}|[\u2600-\u27BF\u2B00-\u2BFF\u2300-\u23FF\u2190-\u21FF\u25A0-\u25FF\u3030\u303D\u3297\u3299\u200D\uFE0E\uFE0F\u20E3])+", RegexOptions.Compiled);
    // markdown emphasis and code marks are not words
    private static readonly Regex Markup = new(@"\*\*|__|`+|^#+\s*", RegexOptions.Compiled | RegexOptions.Multiline);

    public static Result Normalise(string? text, string engine)
    {
        var dropped = new List<string>();
        var plain = Markup.Replace(Pictographs.Replace(text ?? "", " "), "");
        var s = Bracketed.Replace(plain, m =>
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
