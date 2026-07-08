using System;
using System.Collections.Generic;
using Newtonsoft.Json;
using SkillEditor.Data;

namespace SkillEditor.GraphView
{
    internal static class SkillNodeParamFormatter
    {
        public static string FormatValue(object value)
        {
            if (value == null)
            {
                return string.Empty;
            }

            if (value is bool b)
            {
                return b ? "true" : "false";
            }

            if (value is IEnumerable<object> list)
            {
                return JsonConvert.SerializeObject(list, Formatting.None);
            }

            if (value is System.Collections.IEnumerable enumerable && value is not string)
            {
                var items = new List<string>();
                foreach (var item in enumerable)
                {
                    items.Add(Convert.ToString(item));
                }

                return "[" + string.Join(",", items) + "]";
            }

            return Convert.ToString(value);
        }

        public static string FormatParamLine(ActionDefinition def, string key, object value)
        {
            var displayName = ActionCatalogLoader.GetParamDisplayName(def, key);
            return displayName + ": " + FormatDisplayValue(def, key, value);
        }

        public static bool IsParamVisible(SkillNode model, ActionParamSpec spec)
        {
            if (spec?.VisibleIf == null || string.IsNullOrEmpty(spec.VisibleIf.Param))
            {
                return true;
            }

            var current = model.Params.ContainsKey(spec.VisibleIf.Param)
                ? model.Params[spec.VisibleIf.Param]
                : null;
            return Equals(current, spec.VisibleIf.EqualsValue);
        }

        private static string FormatDisplayValue(ActionDefinition def, string key, object value)
        {
            if (def?.Params != null
                && def.Params.TryGetValue(key, out var spec)
                && spec != null)
            {
                var type = (spec.Type ?? string.Empty).Trim().ToLowerInvariant();
                if (ParamTypeRegistry.IsListType(type))
                {
                    return ListParamHelper.Format(value, type);
                }

                if (string.Equals(type, "enum", StringComparison.OrdinalIgnoreCase)
                    && spec.OptionsMap != null
                    && spec.OptionsMap.Count > 0)
                {
                    var raw = ActionCatalogLoader.CoerceEnumKeyString(value);
                    if (!string.IsNullOrEmpty(raw) && spec.OptionsMap.TryGetValue(raw, out var label))
                    {
                        return label;
                    }
                }
            }

            return FormatValue(value);
        }
    }
}
