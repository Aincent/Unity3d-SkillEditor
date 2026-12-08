using System;
using System.Collections.Generic;
using Newtonsoft.Json;

namespace SkillEditor.Data
{
    [Serializable]
    public sealed class ParamTypeDef
    {
        public string Description { get; set; }

        [JsonProperty("separator")]
        public List<string> Separator { get; set; } = new List<string>();

        public object Default { get; set; }

        public string Placeholder { get; set; }

        [JsonProperty("empty_allowed")]
        public bool? EmptyAllowed { get; set; }
    }

    [Serializable]
    public sealed class ActionCatalogSchema
    {
        [JsonProperty("param_types")]
        public Dictionary<string, ParamTypeDef> ParamTypes { get; set; } = new Dictionary<string, ParamTypeDef>();

        public ParamTypeDef GetParamType(string typeName)
        {
            if (string.IsNullOrWhiteSpace(typeName))
            {
                return null;
            }

            var key = typeName.Trim().ToLowerInvariant();
            if (ParamTypes != null && ParamTypes.TryGetValue(key, out var def))
            {
                return def;
            }

            return ParamTypeRegistry.GetBuiltIn(key);
        }
    }

    public sealed class ActionCatalogBundle
    {
        public ActionCatalogSchema Schema { get; set; } = new ActionCatalogSchema();
        public Dictionary<int, ActionDefinition> ByType { get; set; } = new Dictionary<int, ActionDefinition>();

        /// <summary>服务端节点契约；没找到契约文件时为 null（只按 catalog 工作，不做端口校验）。</summary>
        public NodeContract Contract { get; set; }
    }
}
