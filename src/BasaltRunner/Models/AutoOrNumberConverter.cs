using System.Text.Json;
using System.Text.Json.Serialization;

namespace BasaltRunner.Models;

/// <summary>
/// Konwerter dla kluczy Basalt, ktore przyjmuja liczbe LUB slowo kluczowe (np. "auto").
/// Basalt w pliku konfiguracyjnym akceptuje "answer-room": 100 oraz "answer-room": "auto"
/// (takze "100" jako string). Standardowy string nie zdeserializuje liczby, wiec bez tego
/// konwertera wartosc liczbowa bylaby cicho tracona przy odczycie.
/// Wartosc liczbowa jest zapisywana jako liczba, tekstowa jako string.
/// </summary>
public class AutoOrNumberConverter : JsonConverter<string?>
{
    public override string? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        return reader.TokenType switch
        {
            JsonTokenType.String => reader.GetString(),
            JsonTokenType.Number => reader.GetInt64().ToString(System.Globalization.CultureInfo.InvariantCulture),
            JsonTokenType.Null => null,
            _ => throw new JsonException($"Expected string or number, got {reader.TokenType}."),
        };
    }

    public override void Write(Utf8JsonWriter writer, string? value, JsonSerializerOptions options)
    {
        if (value is null)
        {
            writer.WriteNullValue();
            return;
        }

        if (long.TryParse(value, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out var number))
            writer.WriteNumberValue(number);
        else
            writer.WriteStringValue(value);
    }
}