using System;
using System.Collections.Generic;

namespace SkillEditor.GraphView
{
    internal static class SkillPortTypes
    {
        private static readonly HashSet<string> NumericTypes = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "int", "number", "float", "double",
        };

        public static bool AreDataTypesCompatible(string sourceType, string targetType)
        {
            var source = Normalize(sourceType);
            var target = Normalize(targetType);

            if (string.IsNullOrEmpty(source) || string.IsNullOrEmpty(target))
            {
                return true;
            }

            if (string.Equals(source, target, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            if (NumericTypes.Contains(source) && NumericTypes.Contains(target))
            {
                return true;
            }

            return false;
        }

        public static Type ToPortSystemType(string paramType)
        {
            var normalized = Normalize(paramType);
            switch (normalized)
            {
                case "bool":
                    return typeof(bool);
                case "int":
                    return typeof(int);
                case "string":
                    return typeof(string);
                case "enum":
                case "list_int":
                    return typeof(int);
                default:
                    return typeof(float);
            }
        }

        private static string Normalize(string paramType)
        {
            return string.IsNullOrWhiteSpace(paramType) ? string.Empty : paramType.Trim().ToLowerInvariant();
        }
    }
}
