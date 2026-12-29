using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Notcho.Services;

/// <summary>A language the Translation tab offers.</summary>
/// <param name="Code">What MyMemory calls it (ISO 639-1, or with a region where that matters), and what's kept in settings.</param>
/// <param name="Name">Short enough for the language picker's cells.</param>
/// <param name="Speech">The culture its words are read aloud in, so the voice speaks the language.</param>
/// <param name="DeepLSource">DeepL's code for it as the language translated from; null where DeepL doesn't have it.</param>
/// <param name="DeepLTarget">DeepL's code for it as the language translated into; null where DeepL doesn't have it.</param>
/// <param name="Native">Its name in itself, the same in every language Notcho shows ("Français", "日本語"), for a picker
/// someone else reads: the audience's phones pick their captions' language by it.</param>
public sealed record TranslationLanguage(string Code, string Name, string Speech, string? DeepLSource, string? DeepLTarget, string Native)
{
    /// <summary>The code for "work out the language from the text", as a source only.</summary>
    public const string AutoCode = "auto";

    static readonly TranslationLanguageLocalized L = new(Strings.For<TranslationLanguage>());

    /// <summary>The source that's worked out from the text. Never a target.</summary>
    public static readonly TranslationLanguage Auto = new(AutoCode, L.DetectLanguage, "", "", null, "");

    /// <summary>
    /// Every language that can be translated into, in the picker's order. Each is one both engines handle,
    /// except the few DeepL lacks (no DeepL code): those go to MyMemory even with a DeepL key.
    /// </summary>
    public static readonly IReadOnlyList<TranslationLanguage> All =
    [
        new("en", L.LangEn, "en-US", "EN", "EN-US", "English"),
        new("es", L.LangEs, "es-ES", "ES", "ES", "Español"),
        new("fr", L.LangFr, "fr-FR", "FR", "FR", "Français"),
        new("de", L.LangDe, "de-DE", "DE", "DE", "Deutsch"),
        new("it", L.LangIt, "it-IT", "IT", "IT", "Italiano"),
        new("pt", L.LangPt, "pt-PT", "PT", "PT-PT", "Português"),
        new("pt-BR", L.LangPtBr, "pt-BR", "PT", "PT-BR", "Português (Brasil)"),
        new("nl", L.LangNl, "nl-NL", "NL", "NL", "Nederlands"),
        new("pl", L.LangPl, "pl-PL", "PL", "PL", "Polski"),
        new("ru", L.LangRu, "ru-RU", "RU", "RU", "Русский"),
        new("uk", L.LangUk, "uk-UA", "UK", "UK", "Українська"),
        new("tr", L.LangTr, "tr-TR", "TR", "TR", "Türkçe"),
        new("el", L.LangEl, "el-GR", "EL", "EL", "Ελληνικά"),
        new("sv", L.LangSv, "sv-SE", "SV", "SV", "Svenska"),
        new("da", L.LangDa, "da-DK", "DA", "DA", "Dansk"),
        new("no", L.LangNo, "nb-NO", "NB", "NB", "Norsk"),
        new("fi", L.LangFi, "fi-FI", "FI", "FI", "Suomi"),
        new("cs", L.LangCs, "cs-CZ", "CS", "CS", "Čeština"),
        new("sk", L.LangSk, "sk-SK", "SK", "SK", "Slovenčina"),
        new("ro", L.LangRo, "ro-RO", "RO", "RO", "Română"),
        new("hu", L.LangHu, "hu-HU", "HU", "HU", "Magyar"),
        new("bg", L.LangBg, "bg-BG", "BG", "BG", "Български"),
        new("ar", L.LangAr, "ar-SA", "AR", "AR", "العربية"),
        new("he", L.LangHe, "he-IL", null, null, "עברית"),
        new("hi", L.LangHi, "hi-IN", null, null, "हिन्दी"),
        new("zh-CN", L.LangZhCn, "zh-CN", "ZH", "ZH-HANS", "简体中文"),
        new("zh-TW", L.LangZhTw, "zh-TW", "ZH", "ZH-HANT", "繁體中文"),
        new("ja", L.LangJa, "ja-JP", "JA", "JA", "日本語"),
        new("ko", L.LangKo, "ko-KR", "KO", "KO", "한국어"),
        new("id", L.LangId, "id-ID", "ID", "ID", "Bahasa Indonesia"),
        new("vi", L.LangVi, "vi-VN", null, null, "Tiếng Việt"),
        new("th", L.LangTh, "th-TH", null, null, "ไทย")
    ];

    /// <summary>What the source can be: worked out, then every language.</summary>
    public static readonly IReadOnlyList<TranslationLanguage> Sources = [Auto, .. All];

    /// <summary>A language by its code; null for one this version doesn't offer.</summary>
    public static TranslationLanguage? Find(string? code)
        => code == null ? null : Sources.FirstOrDefault(l => String.Equals(l.Code, code, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// The language an engine says it detected (MyMemory's "en" or "en-GB", DeepL's "EN"): the exact one if
    /// offered, else the first that shares its main language. Null when nothing matches.
    /// </summary>
    public static TranslationLanguage? FromDetected(string? code)
    {
        if (String.IsNullOrWhiteSpace(code))
            return null;
        var exact = All.FirstOrDefault(l => String.Equals(l.Code, code, StringComparison.OrdinalIgnoreCase));
        if (exact != null)
            return exact;
        var main = code.Split('-', '_')[0];
        // Norwegian is "no" here, but engines also say "nb" or "nn".
        if (main.Equals("nb", StringComparison.OrdinalIgnoreCase) || main.Equals("nn", StringComparison.OrdinalIgnoreCase))
            main = "no";
        return All.FirstOrDefault(l => String.Equals(l.Code.Split('-')[0], main, StringComparison.OrdinalIgnoreCase));
    }
}

/// <summary>A translation, and the language the engine found the text to be in when asked to work it out.</summary>
public sealed record TranslationResult(string Text, string? DetectedLanguage);

/// <summary>A translation that couldn't be done, with a reason fit to show on the tab.</summary>
public sealed class TranslationException(string message) : Exception(message);

/// <summary>
/// The parts of translating that don't need the network: splitting text into pieces an engine takes, and
/// reading what MyMemory and DeepL answer.
/// </summary>
public static class TranslationText
{
    /// <summary>
    /// The most MyMemory takes in one request is 500 bytes of UTF-8; a little under it leaves room for
    /// whatever it counts that we don't.
    /// </summary>
    public const int MyMemoryChunkBytes = 480;

    static readonly TranslationServiceLocalized L = new(Strings.For<TranslationService>());

    static readonly char[] SentenceEnds = ['.', '!', '?', ';', '\n', '。', '！', '？', '；'];

    /// <summary>
    /// Splits text into pieces of at most <paramref name="maxBytes"/> bytes of UTF-8, at the end of a sentence
    /// where it can, else between words, else (text without spaces, like Chinese) between characters. The
    /// pieces joined back together are the text again, spaces and line breaks included.
    /// </summary>
    public static IReadOnlyList<string> Chunk(string text, int maxBytes = MyMemoryChunkBytes)
    {
        var chunks = new List<string>();
        var current = new StringBuilder();
        foreach (var sentence in Pieces(text, SplitSentences).SelectMany(s => Fit(s, maxBytes)))
        {
            if (current.Length > 0 && Bytes(current.ToString()) + Bytes(sentence) > maxBytes)
            {
                chunks.Add(current.ToString());
                current.Clear();
            }
            current.Append(sentence);
        }
        if (current.Length > 0)
            chunks.Add(current.ToString());
        return chunks;
    }

    /// <summary>A sentence too long for one piece, cut between words, or between characters if it must be.</summary>
    static IEnumerable<string> Fit(string sentence, int maxBytes)
    {
        if (Bytes(sentence) <= maxBytes)
            return [sentence];

        var parts = new List<string>();
        var current = new StringBuilder();
        foreach (var word in Pieces(sentence, SplitWords).SelectMany(w => Bytes(w) <= maxBytes ? new[] { w } : SplitCharacters(w, maxBytes)))
        {
            if (current.Length > 0 && Bytes(current.ToString()) + Bytes(word) > maxBytes)
            {
                parts.Add(current.ToString());
                current.Clear();
            }
            current.Append(word);
        }
        if (current.Length > 0)
            parts.Add(current.ToString());
        return parts;
    }

    static IEnumerable<string> Pieces(string text, Func<string, IEnumerable<string>> split) => split(text).Where(p => p.Length > 0);

    /// <summary>Sentences, each with the punctuation and spaces that follow it.</summary>
    static IEnumerable<string> SplitSentences(string text)
    {
        var start = 0;
        var i = 0;
        while (i < text.Length)
        {
            if (Array.IndexOf(SentenceEnds, text[i]) >= 0)
            {
                // Take the run of punctuation and the spaces after it with the sentence.
                while (i + 1 < text.Length && (Array.IndexOf(SentenceEnds, text[i + 1]) >= 0 || Char.IsWhiteSpace(text[i + 1])))
                    i++;
                yield return text[start..(i + 1)];
                start = i + 1;
            }
            i++;
        }
        if (start < text.Length)
            yield return text[start..];
    }

    /// <summary>Words, each with the spaces after it.</summary>
    static IEnumerable<string> SplitWords(string text)
    {
        var start = 0;
        for (var i = 0; i < text.Length; i++)
        {
            var endOfWord = Char.IsWhiteSpace(text[i]) && (i + 1 == text.Length || !Char.IsWhiteSpace(text[i + 1]));
            if (endOfWord)
            {
                yield return text[start..(i + 1)];
                start = i + 1;
            }
        }
        if (start < text.Length)
            yield return text[start..];
    }

    /// <summary>Cut by characters, never through a surrogate pair.</summary>
    static IEnumerable<string> SplitCharacters(string text, int maxBytes)
    {
        var current = new StringBuilder();
        var enumerator = System.Globalization.StringInfo.GetTextElementEnumerator(text);
        while (enumerator.MoveNext())
        {
            var element = enumerator.GetTextElement();
            if (current.Length > 0 && Bytes(current.ToString()) + Bytes(element) > maxBytes)
            {
                yield return current.ToString();
                current.Clear();
            }
            current.Append(element);
        }
        if (current.Length > 0)
            yield return current.ToString();
    }

    static int Bytes(string text) => Encoding.UTF8.GetByteCount(text);

    /// <summary>MyMemory's "from|to": "Autodetect" when the source is to be worked out.</summary>
    public static string MyMemoryPair(string from, string to)
        => $"{(from == TranslationLanguage.AutoCode ? "Autodetect" : from)}|{to}";

    /// <summary>
    /// Reads MyMemory's answer. Its status is a number, or a number in a string when something's wrong,
    /// and the reason is in its details; the translation can carry HTML entities, which are decoded.
    /// </summary>
    /// <exception cref="TranslationException">MyMemory said no: out of allowance, the same language twice, too long.</exception>
    public static TranslationResult ParseMyMemory(string json)
    {
        MyMemoryResponse? response;
        try
        {
            response = JsonSerializer.Deserialize(json, TranslationJson.Default.MyMemoryResponse);
        }
        catch (JsonException)
        {
            throw new TranslationException(L.MyMemoryNotATranslation);
        }

        if (response == null)
            throw new TranslationException(L.MyMemoryNothing);
        if (response.QuotaFinished == true || response.Status == 429)
            throw new TranslationException(L.MyMemoryQuota);
        if (response.Status != 200 || response.Data?.TranslatedText is not { } text)
            throw new TranslationException(MyMemoryReason(response.Details.ValueKind == JsonValueKind.String ? response.Details.GetString() : null));
        return new TranslationResult(WebUtility.HtmlDecode(text), response.Data.DetectedLanguage);
    }

    static string MyMemoryReason(string? details)
    {
        if (String.IsNullOrWhiteSpace(details))
            return L.MyMemoryCouldntTranslate;
        if (details.Contains("DISTINCT LANGUAGES", StringComparison.OrdinalIgnoreCase))
            return L.AlreadyInTarget;
        // Its reasons come in capitals; said in a normal voice.
        var lower = details.Trim().ToLowerInvariant();
        return $"MyMemory: {Char.ToUpperInvariant(lower[0])}{lower[1..]}";
    }

    /// <summary>The body of a DeepL request: the text, into a language, from one or from whatever it's found to be.</summary>
    public static string DeepLRequest(string text, string? source, string target)
        => JsonSerializer.Serialize(new DeepLRequestBody([text], target, source), TranslationJson.Default.DeepLRequestBody);

    /// <summary>Reads DeepL's answer: the translations of each text sent, in order, joined.</summary>
    /// <exception cref="TranslationException">The answer holds no translation.</exception>
    public static TranslationResult ParseDeepL(string json)
    {
        DeepLResponse? response;
        try
        {
            response = JsonSerializer.Deserialize(json, TranslationJson.Default.DeepLResponse);
        }
        catch (JsonException)
        {
            throw new TranslationException(L.DeepLNotATranslation);
        }
        if (response?.Translations is not { Count: > 0 } translations)
            throw new TranslationException(L.DeepLNoTranslation);
        return new TranslationResult(String.Concat(translations.Select(t => t.Text)), translations[0].DetectedSourceLanguage);
    }

    /// <summary>DeepL's HTTP errors, said plainly.</summary>
    public static string DeepLReason(HttpStatusCode status) => (int)status switch
    {
        401 or 403 => L.DeepLKeyRefused,
        429 => L.DeepLBusy,
        456 => L.DeepLAllowanceUsedUp,
        400 => L.DeepLPairUnsupported,
        _ => L.DeepLCouldntTranslateFormat((int)status)
    };

    /// <summary>DeepL's free keys end in ":fx" and go to its free server; paid keys to the other.</summary>
    public static string DeepLEndpoint(string key)
        => key.EndsWith(":fx", StringComparison.Ordinal) ? "https://api-free.deepl.com/v2/translate" : "https://api.deepl.com/v2/translate";
}

sealed record MyMemoryResponse(
    [property: JsonPropertyName("responseData")] MyMemoryData? Data,
    [property: JsonPropertyName("responseStatus")] int Status,
    [property: JsonPropertyName("responseDetails")] JsonElement Details,
    [property: JsonPropertyName("quotaFinished")] bool? QuotaFinished);

sealed record MyMemoryData(
    [property: JsonPropertyName("translatedText")] string? TranslatedText,
    [property: JsonPropertyName("detectedLanguage")] string? DetectedLanguage);

sealed record DeepLRequestBody(
    [property: JsonPropertyName("text")] IReadOnlyList<string> Text,
    [property: JsonPropertyName("target_lang")] string TargetLang,
    [property: JsonPropertyName("source_lang")] string? SourceLang);

sealed record DeepLResponse([property: JsonPropertyName("translations")] IReadOnlyList<DeepLTranslation>? Translations);

sealed record DeepLTranslation(
    [property: JsonPropertyName("text")] string Text,
    [property: JsonPropertyName("detected_source_language")] string? DetectedSourceLanguage);

// Source-generated, so reading and writing these needs no reflection (trimmed and AOT builds).
// MyMemory's status is a string when it's an error ("403"); its details can be a string or an object.
[JsonSourceGenerationOptions(NumberHandling = JsonNumberHandling.AllowReadingFromString, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(MyMemoryResponse))]
[JsonSerializable(typeof(DeepLRequestBody))]
[JsonSerializable(typeof(DeepLResponse))]
sealed partial class TranslationJson : JsonSerializerContext;
