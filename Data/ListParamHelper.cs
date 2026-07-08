using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Newtonsoft.Json.Linq;

namespace SkillEditor.Data
{
    public static class ListParamHelper
    {
        public static readonly IReadOnlyList<string> DefaultSeparators = new[] { "|", "," };

        public static object CreateEmptyList(string type)
        {
            return type switch
            {
                "list_int" => new List<int>(),
                "list_number" => new List<double>(),
                "list_string" => new List<string>(),
                _ => new List<object>(),
            };
        }

        public static string Format(object value, string type, string joinSeparator = "|")
        {
            return type switch
            {
                "list_int" => FormatIntList(value, joinSeparator),
                "list_number" => FormatNumberList(value, joinSeparator),
                "list_string" => FormatStringList(value, joinSeparator),
                _ => value != null ? Convert.ToString(value) : string.Empty,
            };
        }

        public static object Parse(string text, string type, IReadOnlyList<string> separators, out List<string> invalidSegments)
        {
            invalidSegments = new List<string>();
            return type switch
            {
                "list_int" => ParseIntList(text, separators, out invalidSegments),
                "list_number" => ParseNumberList(text, separators, out invalidSegments),
                "list_string" => ParseStringList(text, separators, out invalidSegments),
                _ => text,
            };
        }

        public static string FormatIntList(object value, string joinSeparator = "|")
        {
            return string.Join(joinSeparator, CoerceIntList(value).Select(i => i.ToString(CultureInfo.InvariantCulture)));
        }

        public static string FormatNumberList(object value, string joinSeparator = "|")
        {
            return string.Join(
                joinSeparator,
                CoerceNumberList(value).Select(d => d.ToString(CultureInfo.InvariantCulture)));
        }

        public static string FormatStringList(object value, string joinSeparator = "|")
        {
            return string.Join(joinSeparator, CoerceStringList(value));
        }

        public static List<int> ParseIntList(string text, IReadOnlyList<string> separators, out List<string> invalidSegments)
        {
            invalidSegments = new List<string>();
            var result = new List<int>();
            if (string.IsNullOrWhiteSpace(text))
            {
                return result;
            }

            foreach (var part in SplitSegments(text, separators))
            {
                if (int.TryParse(part, NumberStyles.Integer, CultureInfo.InvariantCulture, out var v))
                {
                    result.Add(v);
                }
                else
                {
                    invalidSegments.Add(part);
                }
            }

            return result;
        }

        public static List<double> ParseNumberList(string text, IReadOnlyList<string> separators, out List<string> invalidSegments)
        {
            invalidSegments = new List<string>();
            var result = new List<double>();
            if (string.IsNullOrWhiteSpace(text))
            {
                return result;
            }

            foreach (var part in SplitSegments(text, separators))
            {
                if (double.TryParse(part, NumberStyles.Any, CultureInfo.InvariantCulture, out var v))
                {
                    result.Add(v);
                }
                else
                {
                    invalidSegments.Add(part);
                }
            }

            return result;
        }

        public static List<string> ParseStringList(string text, IReadOnlyList<string> separators, out List<string> invalidSegments)
        {
            invalidSegments = new List<string>();
            if (string.IsNullOrWhiteSpace(text))
            {
                return new List<string>();
            }

            return SplitSegments(text, separators).ToList();
        }

        public static List<int> CoerceIntList(object value)
        {
            if (value == null)
            {
                return new List<int>();
            }

            if (value is List<int> ints)
            {
                return new List<int>(ints);
            }

            if (value is IEnumerable<int> intEnum)
            {
                return intEnum.ToList();
            }

            if (value is JArray jArray)
            {
                return jArray.Select(t => t.Type == JTokenType.Integer ? t.Value<int>() : Convert.ToInt32(t.ToString())).ToList();
            }

            if (value is IEnumerable enumerable and not string)
            {
                var result = new List<int>();
                foreach (var item in enumerable)
                {
                    if (item == null)
                    {
                        continue;
                    }

                    result.Add(Convert.ToInt32(item, CultureInfo.InvariantCulture));
                }

                return result;
            }

            if (value is string text)
            {
                return ParseIntList(text, DefaultSeparators, out _);
            }

            return new List<int> { Convert.ToInt32(value, CultureInfo.InvariantCulture) };
        }

        public static List<double> CoerceNumberList(object value)
        {
            if (value == null)
            {
                return new List<double>();
            }

            if (value is List<double> doubles)
            {
                return new List<double>(doubles);
            }

            if (value is IEnumerable<double> doubleEnum)
            {
                return doubleEnum.ToList();
            }

            if (value is JArray jArray)
            {
                return jArray.Select(t => t.Type == JTokenType.Float || t.Type == JTokenType.Integer
                    ? t.Value<double>()
                    : Convert.ToDouble(t.ToString(), CultureInfo.InvariantCulture)).ToList();
            }

            if (value is IEnumerable enumerable and not string)
            {
                var result = new List<double>();
                foreach (var item in enumerable)
                {
                    if (item == null)
                    {
                        continue;
                    }

                    result.Add(Convert.ToDouble(item, CultureInfo.InvariantCulture));
                }

                return result;
            }

            if (value is string text)
            {
                return ParseNumberList(text, DefaultSeparators, out _);
            }

            return new List<double> { Convert.ToDouble(value, CultureInfo.InvariantCulture) };
        }

        public static List<string> CoerceStringList(object value)
        {
            if (value == null)
            {
                return new List<string>();
            }

            if (value is List<string> strings)
            {
                return new List<string>(strings);
            }

            if (value is IEnumerable<string> stringEnum)
            {
                return stringEnum.ToList();
            }

            if (value is JArray jArray)
            {
                return jArray.Select(t => t.ToString()).ToList();
            }

            if (value is IEnumerable enumerable and not string)
            {
                return enumerable.Cast<object>().Select(Convert.ToString).Where(s => s != null).ToList();
            }

            if (value is string text)
            {
                return ParseStringList(text, DefaultSeparators, out _);
            }

            return new List<string> { Convert.ToString(value) };
        }

        public static bool IsEmptyList(object value, string type)
        {
            return type switch
            {
                "list_int" => CoerceIntList(value).Count == 0,
                "list_number" => CoerceNumberList(value).Count == 0,
                "list_string" => CoerceStringList(value).Count == 0,
                _ => value == null,
            };
        }

        private static IEnumerable<string> SplitSegments(string text, IReadOnlyList<string> separators)
        {
            var normalized = text ?? string.Empty;
            var activeSeparators = separators != null && separators.Count > 0
                ? separators
                : DefaultSeparators;

            foreach (var separator in activeSeparators)
            {
                if (!string.IsNullOrEmpty(separator))
                {
                    normalized = normalized.Replace(separator, "|");
                }
            }

            return normalized.Split('|')
                .Select(part => part.Trim())
                .Where(part => !string.IsNullOrEmpty(part));
        }
    }
}
