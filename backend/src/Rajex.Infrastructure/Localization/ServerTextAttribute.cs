using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;

namespace Rajex.Infrastructure.Localization;

/// <summary>
/// Marks a text in an answer that the server wrote itself (a reason, an explanation, a notification). It is sent in the reader's language;
/// a text it does not know, such as a note someone typed, is sent as it is. Add the English text to the catalogues (see <see cref="ServerText"/>).
/// </summary>
[AttributeUsage(AttributeTargets.Property)]
public sealed class ServerTextAttribute : Attribute
{
    /// <summary>The text of a notification.</summary>
    public bool Notice { get; set; }
}

/// <summary>
/// Applies <see cref="ServerTextAttribute"/> to the API's answers only: the same objects written to the audit log or the database stay in English.
/// </summary>
public static class ServerTextJson
{
    public static void Translate(JsonTypeInfo type)
    {
        foreach (var p in type.Properties)
            if (p.AttributeProvider?.GetCustomAttributes(typeof(ServerTextAttribute), true) is [ServerTextAttribute a, ..])
                p.CustomConverter = p.PropertyType == typeof(string) ? new One(a.Notice)
                    // As a list of arguments: a single bool would be taken for CreateInstance(type, nonPublic).
                    : (JsonConverter)Activator.CreateInstance(typeof(Many<>).MakeGenericType(p.PropertyType), new object[] { a.Notice })!;
    }

    private static string Say(string text, bool notice) =>
        notice ? ServerText.TranslateNotice(text, ReplyLanguage.Current.Code) : ServerText.ForReader(text);

    private sealed class One(bool notice) : JsonConverter<string>
    {
        public override string? Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options) => reader.GetString();
        public override void Write(Utf8JsonWriter writer, string value, JsonSerializerOptions options) => writer.WriteStringValue(Say(value, notice));
    }

    private sealed class Many<T>(bool notice) : JsonConverter<T> where T : IEnumerable<string>
    {
        public override T? Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options) =>
            JsonSerializer.Deserialize<string[]>(ref reader) is not { } list ? default : (T)(object)(typeof(T).IsArray ? list : list.ToList());
        public override void Write(Utf8JsonWriter writer, T value, JsonSerializerOptions options)
        {
            writer.WriteStartArray();
            foreach (var s in value) writer.WriteStringValue(Say(s, notice));
            writer.WriteEndArray();
        }
    }
}
