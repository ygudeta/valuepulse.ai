namespace ValuePulse.Backend.API.Services.Voice;

/// <summary>
/// The engines and voices ValuePulse offers, each with its licence. Only voices whose licence allows commercial use are
/// listed; no cloning of real people, no non-commercial models. Mirrored in docs/voices.md and the third-party notices.
/// </summary>
public static class VoiceCatalog
{
    public sealed record Engine(string Id, string Name, string Licence, string Source, string Kind, bool Slow);
    public sealed record Voice(string Engine, string Id, string Label, string Accent, string Gender, string? Description = null);

    public const string DefaultEngine = "kokoro";
    public const string PreviewSentence = "Sure, I can help with that. Let me pull up your account real quick";

    public static readonly Engine[] Engines =
    {
        new("kokoro", "Kokoro", "Apache-2.0 (Kokoro-82M model card)", "https://huggingface.co/hexgrad/Kokoro-82M", "fixed voices; American and British English; fast on CPU", false),
        new("chatterbox", "Chatterbox Turbo", "MIT (chatterbox-turbo model card)", "https://huggingface.co/ResembleAI/chatterbox-turbo", "[laugh] and [sigh] tags; zero-shot voice from a reference clip", true),
        new("qwen", "Qwen3-TTS", "Apache-2.0 (Qwen3-TTS-12Hz-1.7B-VoiceDesign model card)", "https://huggingface.co/Qwen/Qwen3-TTS-12Hz-1.7B-VoiceDesign", "designed voices from a description", true),
        new("orpheus", "Orpheus", "Not confirmed (gated, Llama-based weights)", "https://huggingface.co/canopylabs/orpheus-3b-0.1-ft", "voices tara, dan, emma, josh; <laugh> and <sigh> tags", true),
    };

    public const string OrpheusOffReason = "Orpheus: licence not yet confirmed";

    public static readonly Voice[] Voices =
    {
        new("kokoro", "af_heart", "Heart", "american", "female"),
        new("kokoro", "af_bella", "Bella", "american", "female"),
        new("kokoro", "am_michael", "Michael", "american", "male"),
        new("kokoro", "bf_emma", "Emma", "british", "female"),
        new("kokoro", "bf_isabella", "Isabella", "british", "female"),
        new("kokoro", "bm_george", "George", "british", "male"),
        new("kokoro", "bm_lewis", "Lewis", "british", "male"),
        // more fixed voices from the same model (grade C or better on its voice list), so each agent can sound different
        new("kokoro", "af_nicole", "Nicole", "american", "female"),
        new("kokoro", "af_sarah", "Sarah", "american", "female"),
        new("kokoro", "af_aoede", "Aoede", "american", "female"),
        new("kokoro", "af_kore", "Kore", "american", "female"),
        new("kokoro", "af_nova", "Nova", "american", "female"),
        new("kokoro", "af_alloy", "Alloy", "american", "female"),
        new("kokoro", "af_sky", "Sky", "american", "female"),
        new("kokoro", "am_fenrir", "Fenrir", "american", "male"),
        new("kokoro", "am_puck", "Puck", "american", "male"),
        new("kokoro", "bm_fable", "Fable", "british", "male"),
        new("chatterbox", "default", "Default voice", "american", "neutral"),
        new("chatterbox", "reference", "Voice from a reference clip", "as the clip", "as the clip"),
        new("qwen", "designed-american", "Designed: American", "american", "female", "Warm, friendly woman in her 30s, American accent, calm and clear."),
        new("qwen", "designed-british", "Designed: British", "british", "female", "Warm, friendly woman in her 30s, British accent, calm and clear."),
        new("qwen", "designed-australian", "Designed: Australian", "australian", "female", "Warm, friendly woman in her 30s, Australian accent, calm and clear."),
        new("qwen", "designed-indian", "Designed: Indian", "indian", "female", "Warm, friendly woman in her 30s, Indian English accent, calm and clear."),
        new("orpheus", "tara", "Tara", "american", "female"),
        new("orpheus", "dan", "Dan", "american", "male"),
        new("orpheus", "emma", "Emma", "american", "female"),
        new("orpheus", "josh", "Josh", "american", "male"),
    };

    public static readonly string[] Accents = { "american", "british", "australian", "indian", "other" };

    public static Engine? Find(string? id) => Engines.FirstOrDefault(e => e.Id == id);
    public static Voice? FindVoice(string engine, string? id) => Voices.FirstOrDefault(v => v.Engine == engine && v.Id == id);
}
