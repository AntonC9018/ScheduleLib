using System.Collections;
using System.Globalization;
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

            if (property.IsDefined(typeof(OperandAttribute)))
            {
                foreach (var operand in Operands(value))
                {
                    yield return operand;
                }
                continue;
            }

            var option = property.GetCustomAttribute<OptionAttribute>();
            Assert.NotNull(option);
            var name = $"--{option.LongName}";
            switch (value)
            {
                case null or false:
                {
                    break;
                }
                case true:
                {
                    yield return name;
                    break;
                }
                case string text:
                {
                    yield return name;
                    yield return text;
                    break;
                }
                case IEnumerable values:
                {
                    foreach (var item in values)
                    {
                        yield return name;
                        yield return Text(item);
                    }
                    break;
                }
                default:
                {
                    yield return name;
                    yield return Text(value);
                    break;
                }
            }
        }
    }

    private static IEnumerable<string> Operands(object? value)
    {
        return value switch
        {
            null => [],
            string text => [text],
            IEnumerable values => values.Cast<object>().Select(Text),
            _ => [Text(value)],
        };
    }

    private static string Text(object value) => Convert.ToString(value, CultureInfo.InvariantCulture)!;
}
