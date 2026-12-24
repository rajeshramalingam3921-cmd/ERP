using System.ComponentModel.DataAnnotations;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Mvc.ModelBinding.Metadata;
using Rajex.Infrastructure.Localization;

namespace Rajex.Tests.Unit;

/// <summary>
/// The server's own texts in the reader's language: the catalogues are complete, the engine knows every sentence the code can say, and
/// what someone else wrote is left alone.
/// </summary>
public class ServerTextTests(ServerTextTests.Sources sources) : IClassFixture<ServerTextTests.Sources>
{
    /// <summary>The server's code, read once for all tests here.</summary>
    public sealed class Sources
    {
        internal SourceTexts Code { get; } = new(Path.Combine(Folder(), "src"));

        private static string Folder()
        {
            var d = new DirectoryInfo(AppContext.BaseDirectory);
            while (d is not null && !Directory.Exists(Path.Combine(d.FullName, "src", "Rajex.Api"))) d = d.Parent;
            return d?.FullName ?? throw new InvalidOperationException("The server's sources are not above the tests.");
        }
    }

    private static readonly string[] Translated = ServerText.Languages.Where(l => l != ServerText.English).ToArray();
    private static Dictionary<string, Dictionary<string, string>> Texts(string language)
    {
        using var s = typeof(ServerText).Assembly.GetManifestResourceStream($"Rajex.Messages.{language}.json")!;
        return JsonSerializer.Deserialize<Dictionary<string, Dictionary<string, string>>>(s)!;
    }
    private static IEnumerable<string> Holes(string s) => ServerText.Hole().Matches(s).Select(h => h.Groups[1].Value).Order();
    private static void None(IEnumerable<string> gaps, string what = "not in order")
    {
        var list = gaps.ToList();
        Assert.True(list.Count == 0, $"{list.Count} {what}:\n{string.Join('\n', list.Take(50))}");
    }
    /// <summary>What to do about a new text, for whoever reads the failure.</summary>
    private static string New(string part) => $"new. Add it with its translation to \"{part}\" in each of the 13 files backend/src/Rajex.Infrastructure/Localization/Messages/<code>.json " +
        "(a language nobody can translate now gets the English text again)";

    // ── The catalogues ──────────────────────────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void Every_language_has_every_text_with_the_same_values()
    {
        var first = Texts(Translated[0]);
        foreach (var language in Translated)
        {
            var texts = Texts(language);
            Assert.Equal(first.Keys.Order(), texts.Keys.Order());
            foreach (var (part, map) in texts)
            {
                None(first[part].Keys.Except(map.Keys).Concat(map.Keys.Except(first[part].Keys)).Select(k => $"{language} {part}: {k}"));
                None(map.Where(t => string.IsNullOrWhiteSpace(t.Value) || part != "words" && !Holes(t.Key).SequenceEqual(Holes(t.Value)))
                    .Select(t => $"{language} {part}: {t.Key} → {t.Value}"));
            }
        }
    }

    // ── Everything the code says ────────────────────────────────────────────────────────────────────────────────────────────────────

    private static readonly Dictionary<string, Dictionary<string, string>> English = Texts(Translated[0]);
    /// <summary>The catalogue with a mark for each text and nothing for each word: what is left of a text then is what the engine does not know.</summary>
    private static readonly ServerText.Catalog Marked = ServerText.Catalog.From(English.ToDictionary(p => p.Key, p => p.Value.Keys.ToDictionary(k => k, k =>
        p.Key != "words" ? "⟨⟩" + string.Concat(Holes(k).Select(h => $" {{{h}}}")) : k.StartsWith('{') ? k : "")));

    /// <summary>Put together by the reading of the code, but no gap.</summary>
    private static readonly Regex NotSaid = new(string.Join('|',
        "^Line 12: Q7$",                                                // the refusal behind it is looked at by itself
        @"^(Supported document types:|Source must be one of) \w+\.$",   // codes for an integration
        @"\((Exact|Completed) ≥|\(RoundUpFromMonths\)"));               // only RoundUpFromMonths has months
    /// <summary>Written by the code, but the name of a customer or a file.</summary>
    private static readonly Regex Name = new(@"Walk-in Customer|\bfile\b");

    private static string? Unknown(ServerText.Section section, SourceTexts.Sentence s)
    {
        if (NotSaid.IsMatch(s.Text)) return null;
        string? left = null;
        foreach (var text in new[] { s.Text, s.WithNumbers })
        {
            var rest = Name.Replace(Regex.Replace(section.Translate(text), "⟨⟩|Q7", ""), "");
            if (!Regex.IsMatch(rest, "[a-z]{2,}")) return null;
            left ??= rest;
        }
        return $"{s.At}: {s.Text}  (not known: {left})";
    }

    [Fact]
    public void Every_refusal_and_explanation_in_the_code_is_known()
    {
        var code = sources.Code;
        Assert.True(code.Refusals.Count > 2000 && code.Explanations.Count > 150, $"{code.Refusals.Count} refusals, {code.Explanations.Count} explanations: the code is not read any more.");
        None(code.Refusals.Concat(code.Explanations).Concat(Framework()).Select(s => Unknown(Marked.Sentences, s)).OfType<string>(), New("sentences"));
    }

    [Fact]
    public void Every_notification_is_known()
    {
        var code = sources.Code;
        Assert.True(code.Notices.Count > 40, $"{code.Notices.Count} notifications: the code is not read any more.");
        None(code.Notices.Select(s => Unknown(Marked.Notices, s)).OfType<string>(), New("notices"));
    }

    [Fact]
    public void The_templates_and_their_words_are_known()
    {
        var code = sources.Code;
        // a template made of values only, "{0:word} · {1:word}", has nothing to translate
        var templates = code.Phrases.Where(p => Regex.IsMatch(ServerText.Hole().Replace(p.Key, ""), @"\w")).ToDictionary();
        None(templates.Where(p => !English["phrases"].ContainsKey(p.Key)).Select(p => $"{p.Value}: {p.Key}"), New("phrases"));
        None(code.Words.Where(w => Regex.IsMatch(w.Key, "[a-z]{2,}") && !English["words"].ContainsKey(w.Key)).Select(w => $"{w.Value}: {w.Key}"), New("words"));
    }

    /// <summary>What ASP.NET Core says about a request that cannot be read.</summary>
    private static IEnumerable<SourceTexts.Sentence> Framework()
    {
        var binding = new DefaultModelBindingMessageProvider();
        ValidationAttribute[] rules = [new RequiredAttribute(), new RangeAttribute(1, 12), new MaxLengthAttribute(12), new MinLengthAttribute(12), new RegularExpressionAttribute("^12$"), new EmailAddressAttribute()];
        return rules.Select(r => r.FormatErrorMessage("Q7")).Concat([
            binding.AttemptedValueIsInvalidAccessor("12", "Q7"), binding.NonPropertyAttemptedValueIsInvalidAccessor("12"), binding.ValueIsInvalidAccessor("12"), binding.ValueMustNotBeNullAccessor("12"),
            binding.UnknownValueIsInvalidAccessor("Q7"), binding.NonPropertyUnknownValueIsInvalidAccessor(), binding.ValueMustBeANumberAccessor("Q7"), binding.NonPropertyValueMustBeANumberAccessor(),
            binding.MissingBindRequiredValueAccessor("Q7"), binding.MissingKeyOrValueAccessor(), binding.MissingRequestBodyRequiredValueAccessor(),
        ]).Select(t => new SourceTexts.Sentence(t, t, "framework"));
    }

    // ── The engine ──────────────────────────────────────────────────────────────────────────────────────────────────────────────────

    private static readonly ServerText.Catalog Small = ServerText.Catalog.From(new()
    {
        ["sentences"] = new()
        {
            ["Stock is short."] = "Bestand reicht nicht.", ["Line {0:number}"] = "Zeile {0}", ["{0} is {1:word}."] = "{0} ist {1}.", ["Only {0} of {1} left."] = "Von {1} nur noch {0}.",
            ["Posted for {0:date}."] = "Gebucht für {0}.", ["{0:text} (and {1} more)"] = "{0} (und {1} weitere)", ["the count is open"] = "die Zählung ist offen",
        },
        ["notices"] = [], ["phrases"] = [],
        ["words"] = new() { ["Draft"] = "Entwurf", ["Dec"] = "Dez.", ["December"] = "Dezember", ["{day} {month} {year}"] = "{day}. {month} {year}", ["{day} {month}"] = "{day}. {month}" },
    });

    [Theory]
    [InlineData("Stock is short.", "Bestand reicht nicht.")]
    [InlineData("Only 3 of 10 left.", "Von 10 nur noch 3.")]
    [InlineData("SO-1 is Draft.", "SO-1 ist Entwurf.")]
    [InlineData("SO-1 is Mislaid.", "SO-1 ist Mislaid.")]                                   // a word without a translation
    [InlineData("S. Kumar & Co. is Draft.", "S. Kumar & Co. ist Entwurf.")]                 // full stops inside a name
    [InlineData("Posted for 24 Dec 2026.", "Gebucht für 24. Dez. 2026.")]
    [InlineData("Posted for December 2026.", "Gebucht für Dezember 2026.")]
    [InlineData("Posted for Ravi.", "Posted for Ravi.")]                                    // not a date
    [InlineData("Line 3: Stock is short.", "Zeile 3: Bestand reicht nicht.")]
    [InlineData("E001: SO-1 is Draft.", "E001: SO-1 ist Entwurf.")]
    [InlineData("Line 1: Stock is short. Line 2: SO-1 is Draft.", "Zeile 1: Bestand reicht nicht. Zeile 2: SO-1 ist Entwurf.")]
    [InlineData("Line 1: Stock is short. (and 2 more)", "Zeile 1: Bestand reicht nicht. (und 2 weitere)")]
    [InlineData("the count is open; Stock is short.", "die Zählung ist offen; Bestand reicht nicht.")]
    [InlineData("Stock is short.\n\nSO-1 is Draft.", "Bestand reicht nicht.\n\nSO-1 ist Entwurf.")]
    [InlineData("Ask Ravi: he knows. Gate 2 stays shut", "Ask Ravi: he knows. Gate 2 stays shut")]     // someone's own words
    public void A_sentence_is_recognised_with_its_values(string english, string german) => Assert.Equal(german, Small.Sentences.Translate(english));

    [Fact]
    public async Task What_is_put_together_for_the_reader_is_in_the_language_of_the_request()
    {
        await Task.Yield();     // the language is kept with the request, here with this test
        Assert.Equal("Payroll December 2026", ServerText.Say("Payroll {0:date}", "December 2026"));
        Assert.Equal("Draft", ServerText.Word("Draft"));

        ReplyLanguage.Begin("fr");
        Assert.Equal("Paie décembre 2026", ServerText.Say("Payroll {0:date}", "December 2026"));
        Assert.Equal("Brouillon", ServerText.Word("Draft"));
        ReplyLanguage.Current.UseCompanyDefault("ta");              // the reader has chosen
        Assert.Equal("fr", ReplyLanguage.Current.Code);

        ReplyLanguage.Begin(null);
        Assert.Equal("Draft", ServerText.Word("Draft"));            // the company is not known yet
        ReplyLanguage.Current.UseCompanyDefault("ta");
        Assert.Equal("வரைவு", ServerText.Word("Draft"));
    }

    [Fact]
    public async Task Every_marked_field_is_sent_in_the_language_of_the_request()
    {
        await Task.Yield();
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web) { TypeInfoResolver = new DefaultJsonTypeInfoResolver { Modifiers = { ServerTextJson.Translate } } };
        var marked = new[] { typeof(ServerText).Assembly, typeof(Program).Assembly }.SelectMany(a => a.GetTypes())
            .SelectMany(t => t.GetProperties(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly))
            .Where(p => p.IsDefined(typeof(ServerTextAttribute))).ToList();
        Assert.NotEmpty(marked);
        ReplyLanguage.Begin("de");
        foreach (var p in marked)
        {
            var (english, german) = p.GetCustomAttribute<ServerTextAttribute>()!.Notice
                ? ("Cycle count CC-1", "Zykluszählung CC-1") : ("Company not found.", "Unternehmen nicht gefunden.");
            var one = p.PropertyType == typeof(string);
            var answer = RuntimeHelpers.GetUninitializedObject(p.DeclaringType!);       // an answer with this field only
            p.SetValue(answer, one ? english : p.PropertyType.IsArray ? new[] { english } : new List<string> { english });
            var sent = JsonSerializer.SerializeToNode(answer, p.DeclaringType!, options)![JsonNamingPolicy.CamelCase.ConvertName(p.Name)]!;
            var field = $"{p.DeclaringType!.Name}.{p.Name}: ";
            Assert.Equal(field + german, field + (one ? sent : sent[0]));
        }
    }
}
