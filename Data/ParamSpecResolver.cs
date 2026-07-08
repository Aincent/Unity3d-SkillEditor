using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;

namespace SkillEditor.Data
{
    public sealed class ResolvedParamSpec
    {
        public string Type { get; set; } = "string";
        public bool Required { get; set; }
        public object Default { get; set; }
        public string Placeholder { get; set; }
        public IReadOnlyList<string> Separators { get; set; } = ListParamHelper.DefaultSeparators;
        public bool EmptyAllowed { get; set; } = true;
        public ActionParamSpec Source { get; set; }
    }

    public static class ParamSpecResolver
    {
        public static ResolvedParamSpec Resolve(ActionParamSpec param, ActionCatalogSchema schema)
        {
            param ??= new ActionParamSpec();
            var type = (param.Type ?? "string").Trim().ToLowerInvariant();
            var typeDef = schema?.GetParamType(type) ?? ParamTypeRegistry.GetBuiltIn(type);

            var separators = typeDef?.Separator != null && typeDef.Separator.Count > 0
                ? (IReadOnlyList<string>)typeDef.Separator
                : ListParamHelper.DefaultSeparators;

            var defaultValue = param.Default ?? typeDef?.Default;
            if (defaultValue == null && ParamTypeRegistry.IsListType(type))
            {
                defaultValue = ListParamHelper.CreateEmptyList(type);
            }

            return new ResolvedParamSpec
            {
                Type = type,
                Required = param.Required,
                Default = NormalizeDefault(defaultValue, type),
                Placeholder = !string.IsNullOrWhiteSpace(param.Placeholder)
                    ? param.Placeholder
                    : typeDef?.Placeholder,
                Separators = separators,
                EmptyAllowed = typeDef?.EmptyAllowed ?? true,
                Source = param,
            };
        }

        public static object NormalizeDefault(object value, string type)
        {
            if (value == null)
            {
                return ParamTypeRegistry.IsListType(type) ? ListParamHelper.CreateEmptyList(type) : null;
            }

            if (value is JToken token)
            {
                value = ConvertJToken(token);
            }

            return type switch
            {
                "list_int" => ListParamHelper.CoerceIntList(value),
                "list_number" => ListParamHelper.CoerceNumberList(value),
                "list_string" => ListParamHelper.CoerceStringList(value),
                _ => value,
            };
        }

        private static object ConvertJToken(JToken token)
        {
            if (token == null || token.Type == JTokenType.Null)
            {
                return null;
            }

            if (token.Type == JTokenType.Array)
            {
                return token.ToObject<List<object>>();
            }

            return token.ToObject<object>();
        }
    }
}
