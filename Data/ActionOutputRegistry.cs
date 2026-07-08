using System;
using System.Collections.Generic;
using System.Linq;

namespace SkillEditor.Data
{
    /// <summary>
    /// 解析 action catalog outputs[]，供 Validate / UI / 图规范化使用。
    /// Runtime 不读此表，只读 data 边的 out 字符串。
    /// </summary>
    public static class ActionOutputRegistry
    {
        private static readonly HashSet<int> TriggerTypes = new HashSet<int>
        {
            100, 101, 102, 103, 104, 105, 106, 107, 108,
        };

        public static bool IsTriggerType(int actionType) => TriggerTypes.Contains(actionType);

        /// <summary>加载 catalog 后调用，将 output_keys / primary_output_key 转为 outputs[]。</summary>
        public static void NormalizeDefinitionOutputs(ActionDefinition def)
        {
            if (def == null || IsTriggerType(def.ActionType))
            {
                return;
            }

            if (def.Outputs != null && def.Outputs.Count > 0)
            {
                EnsureSingleDefaultFlag(def.Outputs);
                return;
            }

            if (def.OutputKeys != null && def.OutputKeys.Count > 0)
            {
                def.Outputs = LegacyKeysToOutputs(def.OutputKeys, def.PrimaryOutputKey);
                return;
            }

            def.Outputs = CloneSpecs(FallbackOutputs());
        }

        public static IReadOnlyList<ActionOutputSpec> GetOutputs(ActionDefinition def)
        {
            if (def == null || IsTriggerType(def.ActionType))
            {
                return Array.Empty<ActionOutputSpec>();
            }

            NormalizeDefinitionOutputs(def);
            return def.Outputs ?? new List<ActionOutputSpec>();
        }

        public static IReadOnlyList<string> GetOutputKeys(ActionDefinition def)
        {
            return GetOutputs(def).Select(o => o.Key).ToList();
        }

        public static ActionOutputSpec GetDefaultOutput(ActionDefinition def)
        {
            var outputs = GetOutputs(def);
            if (outputs.Count == 0)
            {
                return null;
            }

            foreach (var spec in outputs)
            {
                if (spec.Default)
                {
                    return spec;
                }
            }

            return outputs[0];
        }

        public static string GetDefaultOutputKey(ActionDefinition def)
        {
            return GetDefaultOutput(def)?.Key ?? "result";
        }

        /// <summary>兼容旧调用名。</summary>
        public static string GetPrimaryOutputKey(ActionDefinition def) => GetDefaultOutputKey(def);

        public static bool IsValidOutputKey(ActionDefinition def, string outputKey)
        {
            if (string.IsNullOrWhiteSpace(outputKey))
            {
                return false;
            }

            foreach (var spec in GetOutputs(def))
            {
                if (string.Equals(spec.Key, outputKey, StringComparison.Ordinal))
                {
                    return true;
                }
            }

            return false;
        }

        public static string ResolveOutputPortType(ActionDefinition def, string outputKey)
        {
            if (!string.IsNullOrWhiteSpace(outputKey))
            {
                foreach (var spec in GetOutputs(def))
                {
                    if (string.Equals(spec.Key, outputKey, StringComparison.Ordinal)
                        && !string.IsNullOrWhiteSpace(spec.Type))
                    {
                        return spec.Type;
                    }
                }
            }

            return InferPortType(def, outputKey);
        }

        private static string InferPortType(ActionDefinition def, string outputKey)
        {
            if (outputKey == "buff_applied" || outputKey == "status_applied"
                || outputKey == "critical" || outputKey == "killed"
                || outputKey == "skill_cast" || outputKey == "revive_success"
                || outputKey == "move_success" || outputKey == "played"
                || outputKey == "control_applied" || outputKey == "removed"
                || outputKey == "summoned")
            {
                return "bool";
            }

            if (outputKey == "removed_status_list")
            {
                return "list_int";
            }

            if (outputKey == "target_uuid" || outputKey == "entity_uuid"
                || outputKey == "attacker_uuid" || outputKey == "dead_uuid"
                || outputKey == "killer_uuid" || outputKey == "attribute"
                || outputKey == "reason")
            {
                return "string";
            }

            if (def != null && def.ActionType is 1100 or 1101 or 1102 or 8000 or 8001
                && (outputKey == "value" || outputKey == "result" || outputKey == "completed"))
            {
                return "bool";
            }

            return "number";
        }

        private static List<ActionOutputSpec> LegacyKeysToOutputs(IEnumerable<string> keys, string primaryKey)
        {
            var primary = string.IsNullOrWhiteSpace(primaryKey) ? null : primaryKey.Trim();
            var list = new List<ActionOutputSpec>();
            var hasDefault = false;
            foreach (var key in keys)
            {
                if (string.IsNullOrWhiteSpace(key))
                {
                    continue;
                }

                var trimmed = key.Trim();
                var isDefault = !hasDefault
                    && !string.IsNullOrEmpty(primary)
                    && string.Equals(trimmed, primary, StringComparison.Ordinal);
                if (isDefault)
                {
                    hasDefault = true;
                }

                list.Add(new ActionOutputSpec
                {
                    Key = trimmed,
                    Type = InferPortType(null, trimmed),
                    Default = isDefault,
                });
            }

            if (!hasDefault && list.Count > 0)
            {
                list[0].Default = true;
            }

            EnsureSingleDefaultFlag(list);
            return list;
        }

        private static void EnsureSingleDefaultFlag(IList<ActionOutputSpec> outputs)
        {
            if (outputs == null || outputs.Count == 0)
            {
                return;
            }

            var defaultIndex = -1;
            for (var i = 0; i < outputs.Count; i++)
            {
                if (outputs[i]?.Default == true)
                {
                    if (defaultIndex >= 0)
                    {
                        outputs[i].Default = false;
                    }
                    else
                    {
                        defaultIndex = i;
                    }
                }
            }

            if (defaultIndex < 0)
            {
                outputs[0].Default = true;
            }
        }

        private static List<ActionOutputSpec> CloneSpecs(IEnumerable<ActionOutputSpec> specs)
        {
            return specs.Select(s => new ActionOutputSpec
            {
                Key = s.Key,
                Type = s.Type,
                Default = s.Default,
            }).ToList();
        }

        private static ActionOutputSpec[] FallbackOutputs()
        {
            return new[]
            {
                Out("result", "number", defaultOutput: true),
                Out("value", "number"),
            };
        }

        private static ActionOutputSpec Out(string key, string type, bool defaultOutput = false)
        {
            return new ActionOutputSpec
            {
                Key = key,
                Type = type,
                Default = defaultOutput,
            };
        }
    }
}
