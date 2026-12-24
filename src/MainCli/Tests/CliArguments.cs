using System.Collections;
using System.Reflection;
using CommandDotNet;

/// <summary>Writes argument models back as the command line that parses into them.</summary>
internal static class CliArguments
{
    public static string[] From(params IArgumentModel?[] models)
    {
        return models.OfType<IArgumentModel>()
            .SelectMany(FromModel)
            .ToArray();
    }

    private static IEnumerable<string> FromModel(IArgumentModel model)
    {
        foreach (var property in model.GetType().GetProperties())
        {
            var value = property.GetValue(model);
            if (value is IArgumentModel nested)
            {
                foreach (var argument in FromModel(nested))
                {
                    yield return argument;
                }
                continue;
            }

            if (property.GetCustomAttribute<OptionAttribute>() is not { } option)
            {
                throw new NotSupportedException($"{property.Name} is not an option.");
            }

            var name = $"--{option.LongName}";
            switch (value)
            {
                case null or false:
                    break;
                case true:
                    yield return name;
                    break;
                case string text:
                    yield return name;
                    yield return text;
                    break;
                case IEnumerable values:
                    foreach (var item in values)
                    {
                        yield return name;
                        yield return Convert.ToString(item, System.Globalization.CultureInfo.InvariantCulture)!;
                    }
                    break;
                default:
                    yield return name;
                    yield return Convert.ToString(value, System.Globalization.CultureInfo.InvariantCulture)!;
                    break;
            }
        }
    }
}
