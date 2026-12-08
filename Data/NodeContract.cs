using System;
using System.Collections.Generic;
using System.IO;
using Newtonsoft.Json;

namespace SkillEditor.Data
{
    /// <summary>
    /// 服务端节点契约（combat_mgr/docs/skill_graph_nodes.json，由 tools/export_node_contract.lua 导出）。
    /// 端口名、端口类型、执行方式、exec 出口以它为准；action_catalog.json 只补编辑器用的显示信息
    /// （分类、枚举选项、默认值、中文参数名）。不要手改 Config/skill_graph_nodes.json，服务端重新导出后覆盖。
    /// </summary>
    [Serializable]
    public sealed class ContractPort
    {
        [JsonProperty("name")]
        public string Name { get; set; }

        [JsonProperty("type")]
        public string Type { get; set; } = PortTypes.Any;

        [JsonProperty("required")]
        public bool Required { get; set; }

        [JsonProperty("optional")]
        public bool Optional { get; set; }
    }

    [Serializable]
    public sealed class ContractNode
    {
        [JsonProperty("action_type")]
        public int ActionType { get; set; }

        [JsonProperty("name")]
        public string Name { get; set; }

        [JsonProperty("module")]
        public string Module { get; set; }

        [JsonProperty("category")]
        public string Category { get; set; }

        /// <summary>trigger / exec / pure。</summary>
        [JsonProperty("exec_kind")]
        public string ExecKind { get; set; } = NodeExecKinds.Pure;

        [JsonProperty("exec_input")]
        public bool ExecInput { get; set; } = true;

        [JsonProperty("exec_outputs")]
        public List<string> ExecOutputs { get; set; } = new List<string>();

        /// <summary>exec 边不写 port 时按哪个出口（8000 为 true，8002 为 done，其余为 out）。</summary>
        [JsonProperty("exec_default_output")]
        public string ExecDefaultOutput { get; set; }

        [JsonProperty("inputs")]
        public List<ContractPort> Inputs { get; set; } = new List<ContractPort>();

        [JsonProperty("outputs")]
        public List<ContractPort> Outputs { get; set; } = new List<ContractPort>();

        [JsonProperty("effect_ports")]
        public bool EffectPorts { get; set; }
    }

    [Serializable]
    public sealed class ContractExecEdge
    {
        [JsonProperty("port_field")]
        public string PortField { get; set; } = "port";

        [JsonProperty("loop_action_type")]
        public int LoopActionType { get; set; } = 8002;

        [JsonProperty("loop_ports")]
        public List<string> LoopPorts { get; set; } = new List<string> { "body", "done" };

        [JsonProperty("default_port")]
        public string DefaultPort { get; set; } = "done";
    }

    [Serializable]
    public sealed class NodeContract
    {
        [JsonProperty("version")]
        public int Version { get; set; }

        [JsonProperty("types")]
        public List<string> Types { get; set; } = new List<string>();

        [JsonProperty("common_inputs")]
        public List<ContractPort> CommonInputs { get; set; } = new List<ContractPort>();

        [JsonProperty("effect_inputs")]
        public List<ContractPort> EffectInputs { get; set; } = new List<ContractPort>();

        [JsonProperty("effect_outputs")]
        public List<ContractPort> EffectOutputs { get; set; } = new List<ContractPort>();

        [JsonProperty("exec_edge")]
        public ContractExecEdge ExecEdge { get; set; } = new ContractExecEdge();

        [JsonProperty("rules")]
        public List<string> Rules { get; set; } = new List<string>();

        [JsonProperty("nodes")]
        public List<ContractNode> Nodes { get; set; } = new List<ContractNode>();

        [JsonIgnore]
        public Dictionary<int, ContractNode> ByType { get; } = new Dictionary<int, ContractNode>();

        public static NodeContract LoadFromFile(string path)
        {
            return LoadFromJson(File.ReadAllText(path));
        }

        public static NodeContract LoadFromJson(string json)
        {
            var contract = JsonConvert.DeserializeObject<NodeContract>(json) ?? new NodeContract();
            contract.ByType.Clear();
            foreach (var node in contract.Nodes ?? new List<ContractNode>())
            {
                if (node != null)
                {
                    contract.ByType[node.ActionType] = node;
                }
            }

            return contract;
        }

        public ContractPort FindCommonInput(string name)
        {
            return Find(CommonInputs, name);
        }

        public ContractPort FindEffectInput(string name)
        {
            return Find(EffectInputs, name);
        }

        private static ContractPort Find(List<ContractPort> ports, string name)
        {
            if (ports == null || string.IsNullOrEmpty(name))
            {
                return null;
            }

            foreach (var port in ports)
            {
                if (port != null && string.Equals(port.Name, name, StringComparison.Ordinal))
                {
                    return port;
                }
            }

            return null;
        }
    }

    public static class NodeExecKinds
    {
        public const string Trigger = "trigger";
        public const string Exec = "exec";
        public const string Pure = "pure";
    }

    /// <summary>
    /// 端口类型与兼容规则（对齐 graph/node_ports.lua 的 compatible）。
    /// </summary>
    public static class PortTypes
    {
        public const string Number = "number";
        public const string Bool = "bool";
        public const string String = "string";
        public const string Entity = "entity";
        public const string EntityList = "entity_list";
        public const string Any = "any";

        /// <summary>把编辑器控件类型（int / enum / list_int / json …）或端口类型统一成端口类型。</summary>
        public static string Normalize(string type)
        {
            if (string.IsNullOrWhiteSpace(type))
            {
                return Any;
            }

            switch (type.Trim().ToLowerInvariant())
            {
                case "number":
                case "int":
                case "float":
                case "double":
                    return Number;
                case "bool":
                    return Bool;
                case "string":
                    return String;
                case "entity":
                    return Entity;
                case "entity_list":
                    return EntityList;
                default:
                    // enum（数字或字符串都有）、list_*、json、any：不做类型限制。
                    return Any;
            }
        }

        /// <summary>any 与任何类型互通；entity 可接 entity_list；其余必须相同。</summary>
        public static bool Compatible(string outType, string inType)
        {
            var o = Normalize(outType);
            var i = Normalize(inType);
            if (o == Any || i == Any)
            {
                return true;
            }

            if (o == Entity && i == EntityList)
            {
                return true;
            }

            return o == i;
        }

        public static bool IsEntityType(string type)
        {
            var t = Normalize(type);
            return t == Entity || t == EntityList;
        }

        /// <summary>target / entity 是枚举（1 / 2 …），不能连实体；实体要连 target_uuid。</summary>
        public static bool IsChoiceInput(string inputName)
        {
            return inputName == "target" || inputName == "entity";
        }
    }
}
