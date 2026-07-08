using System;
using Newtonsoft.Json;

namespace SkillEditor.Data
{
    /// <summary>
    /// Catalog 声明的节点对外 data 出口（Editor 契约；runtime 只认 cache[key]）。
    /// </summary>
    [Serializable]
    public sealed class ActionOutputSpec
    {
        [JsonProperty("key")]
        public string Key { get; set; }

        [JsonProperty("type")]
        public string Type { get; set; } = "number";

        /// <summary>Editor 拖线 / Return 引脚 / 迁移补 out 时的默认出口。</summary>
        [JsonProperty("default")]
        public bool Default { get; set; }
    }
}
