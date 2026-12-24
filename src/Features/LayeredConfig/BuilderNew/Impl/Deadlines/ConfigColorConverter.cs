using System.Drawing;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace ScheduleLib.Application.Core;

/// <summary>Writes a color as its name, or as #AARRGGBB when it has none.</summary>
public sealed class ConfigColorConverter : JsonConverter<Color>
{
    public override Color Read(
        ref Utf8JsonReader reader,
        Type typeToConvert,
        JsonSerializerOptions options)
    {
        if (reader.TokenType != JsonTokenType.String)
        {
            throw new JsonException("Color must be a known color name or #AARRGGBB.");
        }

        static bool TryParseHexArgb(string colorText, out uint argb)
        {
            if (colorText.Length != 9)
            {
                argb = 0;
                return false;
            }
            if (colorText[0] != '#')
            {
                argb = 0;
                return false;
            }
            if (uint.TryParse(
                    colorText.AsSpan(1),
                    NumberStyles.HexNumber,
                    CultureInfo.InvariantCulture,
                    out argb))
            {
                return true;
            }
            return false;
        }

        var value = reader.GetString()!;
        if (TryParseHexArgb(value, out var argb))
        {
            return Color.FromArgb(unchecked((int) argb));
        }

        var color = Color.FromName(value);
        if (!color.IsKnownColor)
        {
            throw new JsonException("Color must be a known color name or #AARRGGBB.");
        }

        return color;
    }

    public override void Write(
        Utf8JsonWriter writer,
        Color value,
        JsonSerializerOptions options)
    {
        var colorText = value.IsKnownColor ? value.Name : $"#{unchecked((uint) value.ToArgb()):X8}";
        writer.WriteStringValue(colorText);
    }
}
