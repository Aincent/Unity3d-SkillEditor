using System;
using System.Collections.Generic;
using SkillEditor.Data;

namespace SkillEditor.GraphView
{
    internal static class SkillPortTypes
    {
        private static readonly HashSet<string> NumericTypes = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "int", "number", "float", "double",
        };

        /// <summary>端口类型兼容（规则同服务端 node_ports.compatible：any 通配，entity 可接 entity_list）。</summary>
        public static bool AreDataTypesCompatible(string sourceType, string targetType)
        {
            return PortTypes.Compatible(sourceType, targetType);
        }

        /// <summary>
        /// 从 Return 引脚连到某个输入时用哪个输出：优先默认出口，类型不符时取第一个类型相符的；都不符返回 null。
        /// 实体不能连到枚举输入 target / entity（要连 target_uuid）。
        /// </summary>
        public static string PickOutputKey(SkillPortMeta from, SkillPortMeta to)
        {
            if (from == null || to == null)
            {
                return null;
            }

            bool Fits(string outType)
            {
                if (PortTypes.IsChoiceInput(to.ParamKey) && PortTypes.IsEntityType(outType))
                {
                    return false;
                }

                return PortTypes.Compatible(outType, to.ParamType);
            }

            if (Fits(from.ParamType))
            {
                return from.ParamKey;
            }

            if (from.Outputs != null)
            {
                foreach (var spec in from.Outputs)
                {
                    if (spec != null && Fits(spec.Type))
                    {
                        return spec.Key;
                    }
                }
            }

            return null;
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
