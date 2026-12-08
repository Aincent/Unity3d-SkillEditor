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

        /// <summary>节点上显示的参数名（缺省用 param_name_map，再缺省用 key）。</summary>
        public string Label { get; set; }

        /// <summary>鼠标悬停说明。</summary>
        public string Tip { get; set; }

        /// <summary>
        /// 服务端端口类型（number / bool / string / entity / entity_list / any）。
        /// 由 ActionCatalogLoader.ApplyContract 按 skill_graph_nodes.json 填写，catalog 里不用写。
        /// </summary>
        [JsonProperty("port_type")]
        public string PortType { get; set; }

        /// <summary>连了线但本次没收到值时节点照常执行（如 7203 的 a / b）。来自契约。</summary>
        public bool Optional { get; set; }

        /// <summary>只能填静态值，不出输入引脚（如变量名、join，以及服务端没有声明成端口的参数）。</summary>
        [JsonProperty("static")]
        public bool Static { get; set; }

        /// <summary>不常用：节点未选中、没连线、也没填值时不占行。</summary>
        public bool Advanced { get; set; }

        /// <summary>服务端契约里声明了这个输入（节点自己的或通用输入）。</summary>
        [JsonIgnore]
        public bool Declared { get; set; }

        /// <summary>连线判断用的类型。</summary>
        [JsonIgnore]
        public string PinType => string.IsNullOrEmpty(PortType) ? PortTypes.Normalize(Type) : PortType;

        /// <summary>实体 / 实体列表只能连线，没有可填的静态值。</summary>
        [JsonIgnore]
        public bool IsConnectOnly
        {
            get
            {
                var type = (Type ?? string.Empty).Trim().ToLowerInvariant();
                return type == PortTypes.Entity || type == PortTypes.EntityList;
            }
        }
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

        /// <summary>trigger / exec / pure（来自契约）。</summary>
        [JsonIgnore]
        public string ExecKind { get; set; }

        /// <summary>是否有 exec 入口（触发器根节点没有）。</summary>
        [JsonIgnore]
        public bool ExecInput { get; set; } = true;

        /// <summary>exec 出口名；普通节点只有 "out"，8000 条件分支是 true / false，8002 循环是 body / done。</summary>
        [JsonIgnore]
        public List<string> ExecOutputs { get; set; } = new List<string> { "out" };

        /// <summary>exec 边不写 port 时服务端按哪个出口（8000 为 true，8002 为 done）。</summary>
        [JsonIgnore]
        public string ExecDefaultOutput { get; set; }

        /// <summary>没有主值 value / result（触发器根节点、7401 写变量）。</summary>
        [JsonIgnore]
        public bool NoValue { get; set; }

        /// <summary>服务端契约里有这个节点；false 的节点服务端不认识，Validate 报错。</summary>
        [JsonIgnore]
        public bool InContract { get; set; }

        public bool IsValueNode => CategoryPath != null && CategoryPath.Count > 0 && CategoryPath[0] == "ValueNode";

        public bool IsTrigger => ExecKind != null ? ExecKind == NodeExecKinds.Trigger : ActionType < 1000;

        /// <summary>必须接在 exec 链上的节点（效果、写变量、循环、表现 9000–9002）。</summary>
        public bool IsExecOnly => ExecKind == NodeExecKinds.Exec;

        /// <summary>纯计算节点：可以不接 exec 边，只连 data 边按需计算。</summary>
        public bool IsPure => ExecKind == NodeExecKinds.Pure;

        public bool HasNamedExecOutputs => ExecOutputs != null && ExecOutputs.Count > 1;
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

        /// <summary>
        /// 用服务端契约校正 catalog：端口类型 / required / optional、输出列表、执行方式、exec 出口都以契约为准；
        /// 契约里有而 catalog 没写的节点和输入自动补上（控件按端口类型给），catalog 只负责显示信息。
        /// </summary>
        public static void ApplyContract(ActionCatalogBundle bundle, NodeContract contract)
        {
            if (bundle == null || contract == null)
            {
                return;
            }

            bundle.Contract = contract;
            foreach (var def in bundle.ByType.Values)
            {
                def.InContract = false;
            }

            foreach (var node in contract.Nodes ?? new List<ContractNode>())
            {
                if (node == null)
                {
                    continue;
                }

                if (!bundle.ByType.TryGetValue(node.ActionType, out var def) || def == null)
                {
                    var folder = ContractCategoryFolder(node.Category);
                    def = new ActionDefinition
                    {
                        ActionType = node.ActionType,
                        Name = "Node" + node.ActionType,
                        Category = folder,
                        CategoryPath = new List<string> { folder },
                    };
                    bundle.ByType[node.ActionType] = def;
                }

                def.InContract = true;
                if (string.IsNullOrEmpty(def.DisplayName))
                {
                    def.DisplayName = string.IsNullOrEmpty(node.Name) ? def.Name : node.Name;
                }

                def.ExecKind = string.IsNullOrEmpty(node.ExecKind) ? NodeExecKinds.Pure : node.ExecKind;
                def.ExecInput = node.ExecInput;
                def.ExecOutputs = node.ExecOutputs != null && node.ExecOutputs.Count > 0
                    ? new List<string>(node.ExecOutputs)
                    : new List<string> { "out" };
                def.ExecDefaultOutput = !string.IsNullOrEmpty(node.ExecDefaultOutput)
                    ? node.ExecDefaultOutput
                    : def.ExecOutputs.Contains("done") ? "done" : def.ExecOutputs[0];
                def.Params ??= new Dictionary<string, ActionParamSpec>();

                foreach (var input in node.Inputs ?? new List<ContractPort>())
                {
                    if (input == null || string.IsNullOrEmpty(input.Name))
                    {
                        continue;
                    }

                    if (!def.Params.TryGetValue(input.Name, out var spec) || spec == null)
                    {
                        spec = new ActionParamSpec { Type = EditorTypeForPort(input.Type) };
                        def.Params[input.Name] = spec;
                    }

                    spec.PortType = input.Type;
                    spec.Required = input.Required;
                    spec.Optional = input.Optional;
                    spec.Declared = true;
                }

                foreach (var pair in def.Params)
                {
                    var spec = pair.Value;
                    if (spec == null || spec.Declared)
                    {
                        continue;
                    }

                    var common = contract.FindCommonInput(pair.Key)
                                 ?? (node.EffectPorts ? contract.FindEffectInput(pair.Key) : null);
                    if (common != null)
                    {
                        spec.PortType = common.Type;
                        spec.Declared = true;
                    }
                    else
                    {
                        // 服务端没有把它声明成端口（如触发器的过滤参数）：连线会编译告警，只让填静态值。
                        spec.Static = true;
                    }
                }

                ActionOutputRegistry.ApplyContractOutputs(def, node, contract);
            }
        }

        private static string EditorTypeForPort(string portType)
        {
            switch (PortTypes.Normalize(portType))
            {
                case PortTypes.Number: return "number";
                case PortTypes.Bool: return "bool";
                case PortTypes.String: return "string";
                case PortTypes.Entity: return PortTypes.Entity;
                case PortTypes.EntityList: return PortTypes.EntityList;
                default: return PortTypes.Any;
            }
        }

        private static string ContractCategoryFolder(string category)
        {
            switch ((category ?? string.Empty).ToLowerInvariant())
            {
                case "trigger": return "Trigger";
                case "condition": return "Condition";
                case "effect": return "Action";
                case "const":
                case "value":
                case "context": return "ValueNode";
                case "math": return "Math";
                case "logic": return "Logic";
                case "space": return "Space";
                case "variable": return "Variable";
                case "list": return "List";
                case "flow": return "Branch";
                case "vfx": return "VFX Point";
                default: return "Action";
            }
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
                // 只能连线的、不常用的参数不写默认值：不配就是服务端默认行为。
                if (pair.Value == null || pair.Value.IsConnectOnly || pair.Value.Advanced)
                {
                    continue;
                }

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
            if (def?.Params != null
                && def.Params.TryGetValue(key, out var labelled)
                && !string.IsNullOrEmpty(labelled?.Label))
            {
                return labelled.Label;
            }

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
