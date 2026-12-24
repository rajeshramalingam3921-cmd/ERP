using System.Collections.Concurrent;
using System.Collections.Frozen;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Rajex.Infrastructure.Localization;

/// <summary>
/// The server's own sentences (refusals, reasons, notifications, e-mails) in the reader's language. The code, the logs and the database
/// keep the English sentence; it is translated where it is shown to someone. A sentence without a translation is shown in English.
/// <para>
/// <c>Messages/&lt;code&gt;.json</c> has four parts, each a map from the English text to its translation: <c>sentences</c> (refusals and
/// explanations, recognised in the finished text), <c>notices</c> (notifications and e-mails, likewise), <c>phrases</c> (templates of
/// <see cref="Say"/>) and <c>words</c> (states and names of things that appear inside a text). Values are written {0}, {1} … in the order
/// of the English text and are never changed, unless the English side says what they are: {0:word} is looked up in <c>words</c>, {0:date}
/// holds an English month name and {0:text} another sentence. {0:number} keeps a short sentence from being seen in someone's own words.
/// </para>
/// </summary>
public static partial class ServerText
{
    public const string English = "en";
    /// <summary>Languages offered. The web app has the same list.</summary>
    public static readonly string[] Languages = ["en", "hi", "ta", "te", "kn", "ml", "mr", "gu", "bn", "ar", "es", "fr", "de", "zh"];

    private static readonly ConcurrentDictionary<string, Lazy<Catalog>> Loaded = new();
    internal static Catalog? For(string language) =>
        language == English || !Languages.Contains(language) ? null : Loaded.GetOrAdd(language, l => new Lazy<Catalog>(() => Catalog.Load(l))).Value;

    /// <summary>A refusal or explanation in the language of the request being answered.</summary>
    public static string ForReader(string text) => Translate(text, ReplyLanguage.Current.Code);
    public static string Translate(string text, string language) => For(language) is { } c && text.Length > 0 ? c.Sentences.Translate(text) : text;
    /// <summary>The title or body of a notification, or a line of an e-mail.</summary>
    public static string TranslateNotice(string text, string language) => For(language) is { } c && text.Length > 0 ? c.Notices.Translate(text) : text;

    /// <summary>
    /// A text put together for the reader: <c>Say("{0:word} at {1}", kind, warehouse)</c>. Only for texts that go nowhere but into the answer
    /// (not into the database or a downloaded file, which stay in English).
    /// </summary>
    public static string Say(string template, params object?[] values) => SayIn(ReplyLanguage.Current.Code, template, values);
    /// <summary>The same for an e-mail, which is not written in the language of the request that caused it.</summary>
    public static string SayIn(string language, string template, params object?[] values)
    {
        var c = For(language);
        return Fill(c?.Phrases.GetValueOrDefault(template) ?? template, template, i => values[i]?.ToString() ?? "", c);
    }
    /// <summary>A state or the name of a thing, for the reader.</summary>
    public static string Word(object word) => For(ReplyLanguage.Current.Code)?.Word(word.ToString()!) ?? word.ToString()!;

    /// <summary>Puts the values in the holes of <paramref name="text"/>; what kind each is, the English <paramref name="template"/> says.</summary>
    private static string Fill(string text, string template, Func<int, string> value, Catalog? c)
    {
        var kinds = c is null ? null : Hole().Matches(template).ToDictionary(h => h.Groups[1].Value, h => h.Groups[2].Value);
        return Hole().Replace(text, m =>
        {
            var v = value(int.Parse(m.Groups[1].Value));
            return kinds?.GetValueOrDefault(m.Groups[1].Value) switch { "word" => c!.Word(v), "date" => c!.Date(v), "text" => c!.Sentences.Translate(v), _ => v };
        });
    }

    internal sealed class Catalog
    {
        public required Section Sentences { get; init; }
        public required Section Notices { get; init; }
        public required FrozenDictionary<string, string> Phrases { get; init; }
        public required FrozenDictionary<string, string> Words { get; init; }

        public string Word(string s) => Words.GetValueOrDefault(s, s);

        /// <summary>"24 Dec 2026", "December 2026" or "24 Dec" with the month in the reader's language, in the order that language uses.</summary>
        public string Date(string s)
        {
            var m = EnglishDate().Match(s);
            if (!m.Success) return s;
            string day = m.Groups[1].Value, month = Word(m.Groups[2].Value), year = m.Groups[3].Value;
            var order = Word(day.Length == 0 ? "{month} {year}" : year.Length == 0 ? "{day} {month}" : "{day} {month} {year}");
            return order.Replace("{day}", day).Replace("{month}", month).Replace("{year}", year).Trim();
        }

        public static Catalog Load(string language)
        {
            using var s = typeof(ServerText).Assembly.GetManifestResourceStream($"Rajex.Messages.{language}.json")
                ?? throw new InvalidOperationException($"No message catalogue for '{language}'.");
            return From(JsonSerializer.Deserialize<Dictionary<string, Dictionary<string, string>>>(s)!);
        }

        internal static Catalog From(Dictionary<string, Dictionary<string, string>> parts)
        {
            Catalog? c = null;
            c = new Catalog
            {
                Sentences = new Section(parts["sentences"], () => c!), Notices = new Section(parts["notices"], () => c!),
                Phrases = parts["phrases"].ToFrozenDictionary(), Words = parts["words"].ToFrozenDictionary(),
            };
            return c;
        }
    }

    internal sealed record Pattern(string[] Literals, string[] Kinds, string Translation)
    {
        /// <summary>Characters of the English sentence that are fixed: the pattern with the most of them says the most about a text.</summary>
        public int Fixed { get; } = Literals.Sum(l => l.Length);
        /// <summary>A text without this cannot hold the sentence.</summary>
        public string Longest { get; } = Literals.MaxBy(l => l.Length)!;

        /// <summary>The values in <paramref name="text"/>, or null when it is not this sentence.</summary>
        public string[]? Match(string text)
        {
            if (text.Length < Fixed || !text.StartsWith(Literals[0], StringComparison.Ordinal) || !text.EndsWith(Literals[^1], StringComparison.Ordinal)) return null;
            int at = Literals[0].Length, end = text.Length - Literals[^1].Length;
            var values = new string[Kinds.Length];
            for (var i = 1; i < Literals.Length - 1; i++)
            {
                var next = at <= end ? text.IndexOf(Literals[i], at, end - at, StringComparison.Ordinal) : -1;
                if (next < 0) return null;
                values[i - 1] = text[at..next];
                at = next + Literals[i].Length;
            }
            if (at > end) return null;
            values[^1] = text[at..end];
            for (var i = 0; i < Kinds.Length; i++)
                if (Kinds[i] == "date" && !EnglishDate().IsMatch(values[i]) || Kinds[i] == "number" && !Number().IsMatch(values[i])) return null;
            return values;
        }
    }

    internal sealed class Section
    {
        /// <summary>How many pieces of a text are tried as one sentence: a sentence may hold others, and names such as "S. Kumar" look like an end.</summary>
        private const int MaxPieces = 8;
        private readonly FrozenDictionary<string, string> whole;
        private readonly Pattern[] patterns;
        private readonly Func<Catalog> catalog;

        public Section(Dictionary<string, string> texts, Func<Catalog> catalog)
        {
            this.catalog = catalog;
            whole = texts.Where(t => !Hole().IsMatch(t.Key)).ToFrozenDictionary();
            patterns = texts.Where(t => Hole().IsMatch(t.Key)).Select(t => Parse(t.Key, t.Value)).OrderByDescending(p => p.Fixed).ToArray();
        }

        public string Translate(string text) => whole.TryGetValue(text, out var t) ? t
            : text.Contains('\n') ? string.Join('\n', text.Split('\n').Select(l => l.Length == 0 ? l : Translate(l)))
            : Split(text, Array.FindAll(patterns, p => text.Contains(p.Longest, StringComparison.Ordinal)), true).Text;

        /// <summary>A text may hold several sentences ("Line 1: … Line 2: …"): the split that recognises the most of it wins.</summary>
        private (int Known, string Text) Split(string text, Pattern[] possible, bool named)
        {
            var pieces = Pieces(text);
            var best = new (int Known, string Text)[pieces.Count + 1];
            best[0] = (0, "");
            for (var end = 1; end <= pieces.Count; end++)
            {
                best[end] = (-1, "");
                for (var n = 1; n <= Math.Min(end, MaxPieces); n++)
                {
                    var (known, said) = One(text[pieces[end - n].Start..pieces[end - 1].End], possible, named);
                    var before = best[end - n];
                    if (known == 0 && n > 1 || before.Known + known < best[end].Known) continue;
                    var gap = text[pieces[end - 1].End..pieces[end - 1].Next];
                    best[end] = (before.Known + known, before.Text + said + (gap == " " && said[^1] is '。' or '！' or '？' ? "" : gap));
                }
            }
            return best[^1].Known <= 0 ? (0, text) : best[^1];
        }

        private (int Known, string Text) One(string text, Pattern[] possible, bool named)
        {
            if (whole.TryGetValue(text, out var t)) return (text.Length, t);
            (int Known, string Text) found = (0, text);
            foreach (var p in possible)
                if (p.Match(text) is { } values) { found = Fill(p, values, possible, named); break; }
            // "Line 3: …", "E001: …": what the sentence is about stands in front of it, so the catalogue has the sentence only once. A sentence
            // that begins with a value ("{0} is inactive.") would take the front for that value, so the reading that knows more of the text wins.
            if (named && text.IndexOf(": ", StringComparison.Ordinal) is var at and > 0 && Split(text[(at + 2)..], possible, false) is { Known: > 0 } rest)
            {
                var about = One(text[..at], possible, false);
                if (about.Known + rest.Known > found.Known) found = (about.Known + rest.Known, about.Text + ": " + rest.Text);
            }
            return found;
        }

        private (int Known, string Text) Fill(Pattern p, string[] values, Pattern[] possible, bool named)
        {
            var c = catalog();
            var known = p.Fixed;
            for (var i = 0; i < values.Length; i++)
                switch (p.Kinds[i])
                {
                    case "word": values[i] = c.Word(values[i]); break;
                    case "date": values[i] = c.Date(values[i]); break;
                    case "text": var inner = Split(values[i], possible, named); known += inner.Known; values[i] = inner.Text; break;
                }
            return (known, Hole().Replace(p.Translation, m => values[int.Parse(m.Groups[1].Value)]));
        }

        private static Pattern Parse(string english, string translation) =>
            new(HoleEnds().Split(english), Hole().Matches(english).Select(h => h.Groups[2].Value).ToArray(), translation);

        private static List<(int Start, int End, int Next)> Pieces(string text)
        {
            var list = new List<(int, int, int)>();
            var start = 0;
            foreach (Match m in SentenceEnd().Matches(text)) { list.Add((start, m.Index, m.Index + m.Length)); start = m.Index + m.Length; }
            list.Add((start, text.Length, text.Length));
            return list;
        }
    }

    [GeneratedRegex(@"\{(\d+)(?::(word|date|text|number))?\}")] internal static partial Regex Hole();
    [GeneratedRegex(@"\{\d+(?::\w+)?\}")] private static partial Regex HoleEnds();
    [GeneratedRegex(@"(?<=[.!?…]) +(?=\S)|; | · ")] private static partial Regex SentenceEnd();
    [GeneratedRegex(@"^-?[\d,.]+$")] private static partial Regex Number();
    [GeneratedRegex(@"^(?:(\d{1,2})[ -])?(Jan(?:uary)?|Feb(?:ruary)?|Mar(?:ch)?|Apr(?:il)?|May|June?|July?|Aug(?:ust)?|Sep(?:tember)?|Oct(?:ober)?|Nov(?:ember)?|Dec(?:ember)?)(?:[ -](\d{4}))?$")]
    private static partial Regex EnglishDate();
}
