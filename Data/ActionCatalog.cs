using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace SkillEditor.Data
{
    [Serializable]
    public sealed class ActionParamSpec
    {
        public string Type { get; set; } = "string";
        public bool Required { get; set; }
        public object Default { get; set; }

        [JsonProperty("options_map")]
        public Dictionary<string, string> OptionsMap { get; set; }

        public List<string> Options { get; set; }

        public string Placeholder { get; set; }

        [JsonProperty("visible_if")]
        public VisibleIfRule VisibleIf { get; set; }
    }

    [Serializable]
    public sealed class VisibleIfRule
    {
        public string Param { get; set; }
        [Newtonsoft.Json.JsonProperty("equals")]
        public object EqualsValue { get; set; }
    }

    [Serializable]
    public sealed class ActionDefinition
    {
        public int ActionType { get; set; }
        public string Name { get; set; }
        public string DisplayName { get; set; }
        public string Category { get; set; }
        public List<string> CategoryPath { get; set; } = new List<string>();

        [JsonProperty("param_name_map")]
        public Dictionary<string, string> ParamNameMap { get; set; } = new Dictionary<string, string>();

        public Dictionary<string, ActionParamSpec> Params { get; set; } = new Dictionary<string, ActionParamSpec>();

        [JsonProperty("node_value_param")]
        public string NodeValueParam { get; set; }

        /// <summary>对外 data 出口声明（Editor 契约）。</summary>
        public List<ActionOutputSpec> Outputs { get; set; } = new List<ActionOutputSpec>();

        [JsonProperty("output_keys")]
        public List<string> OutputKeys { get; set; } = new List<string>();

        [JsonProperty("primary_output_key")]
        public string PrimaryOutputKey { get; set; }

        public bool IsValueNode => CategoryPath != null && CategoryPath.Count > 0 && CategoryPath[0] == "ValueNode";

        public bool IsTrigger => ActionOutputRegistry.IsTriggerType(ActionType);
    }

    public static class ActionCatalogLoader
    {
        public static ActionCatalogBundle LoadBundleFromFile(string path)
        {
            return LoadBundleFromJson(File.ReadAllText(path));
        }

        public static ActionCatalogBundle LoadBundleFromJson(string json)
        {
            var root = JObject.Parse(json);
            var schemaToken = root["schema"] as JObject;
            var schema = schemaToken?.ToObject<ActionCatalogSchema>() ?? new ActionCatalogSchema();
            return new ActionCatalogBundle
            {
                Schema = schema,
                ByType = LoadDefinitionsFromRoot(root),
            };
        }

        public static Dictionary<int, ActionDefinition> LoadFromJson(string json)
        {
            return LoadBundleFromJson(json).ByType;
        }

        private static Dictionary<int, ActionDefinition> LoadDefinitionsFromRoot(JObject root)
        {
            var categories = root["categories"] as JObject;
            var byType = new Dictionary<int, ActionDefinition>();
            if (categories == null)
            {
                return byType;
            }

            void Visit(JToken node, List<string> categoryPath)
            {
                if (!(node is JObject obj))
                {
                    return;
                }

                foreach (var prop in obj.Properties())
                {
                    if (!(prop.Value is JObject raw))
                    {
                        continue;
                    }

                    var actionTypeToken = raw["action_type"];
                    if (actionTypeToken != null)
                    {
                        var def = raw.ToObject<ActionDefinition>() ?? new ActionDefinition();
                        def.ActionType = actionTypeToken.Value<int>();
                        def.Name = prop.Name;
                        if (categoryPath.Count > 0)
                        {
                            def.Category = def.Category ?? categoryPath[categoryPath.Count - 1];
                            def.CategoryPath = new List<string>(categoryPath);
                        }
                        else
                        {
                            def.Category = def.Category ?? "Action";
                            def.CategoryPath = new List<string> { "Action" };
                        }

                        byType[def.ActionType] = def;
                        ActionOutputRegistry.NormalizeDefinitionOutputs(def);
                        continue;
                    }

                    var nextPath = new List<string>(categoryPath) { prop.Name };
                    Visit(raw, nextPath);
                }
            }

            foreach (var top in categories.Properties())
            {
                if (top.Value is JObject subtree)
                {
                    Visit(subtree, new List<string> { top.Name });
                }
            }

            return byType;
        }

        public static Dictionary<int, ActionDefinition> LoadFromFile(string path)
        {
            return LoadBundleFromFile(path).ByType;
        }

        public static Dictionary<string, object> CreateDefaultParams(
            ActionDefinition def,
            ActionCatalogSchema schema = null)
        {
            var result = new Dictionary<string, object>();
            if (def?.Params == null)
            {
                return result;
            }

            schema ??= new ActionCatalogSchema();
            foreach (var pair in def.Params)
            {
                var resolved = ParamSpecResolver.Resolve(pair.Value, schema);
                if (resolved.Default != null || ParamTypeRegistry.IsListType(resolved.Type))
                {
                    result[pair.Key] = resolved.Default ?? ListParamHelper.CreateEmptyList(resolved.Type);
                }
            }

            return result;
        }

        public static string GetParamDisplayName(ActionDefinition def, string key)
        {
            if (def?.ParamNameMap != null)
            {
                foreach (var pair in def.ParamNameMap)
                {
                    if (pair.Value == key && !string.IsNullOrEmpty(pair.Key))
                    {
                        return pair.Key;
                    }
                }
            }

            return key;
        }

        public static object CoerceEnumKey(object value)
        {
            if (value == null)
            {
                return null;
            }

            if (value is int or long or short or byte)
            {
                return Convert.ToInt32(value);
            }

            if (value is double or float or decimal)
            {
                return Convert.ToInt32(value);
            }

            var text = Convert.ToString(value);
            if (int.TryParse(text, out var parsed))
            {
                return parsed;
            }

            return value;
        }

        public static string CoerceEnumKeyString(object value)
        {
            return Convert.ToString(CoerceEnumKey(value) ?? string.Empty);
        }

        public static int ResolveEnumIndex(ActionParamSpec spec, object currentValue)
        {
            if (spec?.OptionsMap == null || spec.OptionsMap.Count == 0)
            {
                return 0;
            }

            var keys = spec.OptionsMap.Keys.ToList();
            var currentKey = CoerceEnumKeyString(currentValue ?? spec.Default);
            for (var i = 0; i < keys.Count; i++)
            {
                if (string.Equals(CoerceEnumKeyString(keys[i]), currentKey, StringComparison.Ordinal))
                {
                    return i;
                }
            }

            return 0;
        }

        public static object ResolveEnumStoredValue(ActionParamSpec spec, string selectedLabel)
        {
            if (spec?.OptionsMap == null)
            {
                return null;
            }

            foreach (var pair in spec.OptionsMap)
            {
                if (!string.Equals(pair.Value, selectedLabel, StringComparison.Ordinal))
                {
                    continue;
                }

                return int.TryParse(pair.Key, out var parsed) ? parsed : pair.Key;
            }

            return null;
        }
    }
}
