using System;
using System.Collections.Generic;

namespace SkillEditor.Data
{
    internal static class ParamTypeRegistry
    {
        private static readonly Dictionary<string, ParamTypeDef> BuiltIn = new Dictionary<string, ParamTypeDef>(StringComparer.OrdinalIgnoreCase)
        {
            ["list_int"] = new ParamTypeDef
            {
                Description = "整数列表",
                Separator = new List<string> { "|", "," },
                Default = new List<int>(),
                Placeholder = "输入整数ID, 多个用 | 或 , 隔开",
                EmptyAllowed = true,
            },
            ["list_number"] = new ParamTypeDef
            {
                Description = "数字列表",
                Separator = new List<string> { "|", "," },
                Default = new List<double>(),
                Placeholder = "输入数字, 多个用 | 或 , 隔开",
                EmptyAllowed = true,
            },
            ["list_string"] = new ParamTypeDef
            {
                Description = "字符串列表",
                Separator = new List<string> { "|", "," },
                Default = new List<string>(),
                Placeholder = "输入字符串, 多个用 | 或 , 隔开",
                EmptyAllowed = true,
            },
        };

        public static bool IsListType(string typeName)
        {
            if (string.IsNullOrWhiteSpace(typeName))
            {
                return false;
            }

            var key = typeName.Trim().ToLowerInvariant();
            return key is "list_int" or "list_number" or "list_string";
        }

        public static ParamTypeDef GetBuiltIn(string typeName)
        {
            if (string.IsNullOrWhiteSpace(typeName))
            {
                return null;
            }

            return BuiltIn.TryGetValue(typeName.Trim(), out var def) ? def : null;
        }
    }
}
