using System;
using System.Collections.Generic;

namespace SkillEditor.Data
{
    /// <summary>
    /// 对齐 combat_mgr graph/node_output.lua 的 payload 标准化。
    /// </summary>
    public static class NodePayloadNormalizer
    {
        public sealed class NormalizedPayload
        {
            public object Value { get; set; }
            public Dictionary<string, object> Data { get; set; } = new Dictionary<string, object>();
            public string Error { get; set; }
        }

        public static NormalizedPayload Normalize(Dictionary<string, object> raw)
        {
            raw ??= new Dictionary<string, object>();
            if (raw.TryGetValue("error", out var errObj) && errObj != null
                && !raw.ContainsKey("value") && !raw.ContainsKey("result"))
            {
                return new NormalizedPayload
                {
                    Error = Convert.ToString(errObj),
                    Data = ExtractData(raw),
                };
            }

            object value = null;
            if (raw.TryGetValue("value", out var valueObj))
            {
                value = valueObj;
            }
            else if (raw.TryGetValue("result", out var resultObj))
            {
                value = resultObj;
            }

            return new NormalizedPayload
            {
                Value = value,
                Data = ExtractData(raw),
                Error = raw.TryGetValue("error", out var error) ? Convert.ToString(error) : null,
            };
        }

        public static Dictionary<string, object> ToCachePayload(NormalizedPayload normalized)
        {
            normalized ??= new NormalizedPayload();
            var payload = new Dictionary<string, object>(normalized.Data ?? new Dictionary<string, object>());
            if (normalized.Value != null)
            {
                payload["value"] = normalized.Value;
                payload["result"] = normalized.Value;
            }

            if (!string.IsNullOrEmpty(normalized.Error))
            {
                payload["error"] = normalized.Error;
            }

            return payload;
        }

        public static Dictionary<string, object> ToCachePayload(Dictionary<string, object> raw)
        {
            return ToCachePayload(Normalize(raw));
        }

        private static Dictionary<string, object> ExtractData(Dictionary<string, object> raw)
        {
            var data = new Dictionary<string, object>();
            if (raw.TryGetValue("data", out var nested) && nested is Dictionary<string, object> nestedDict)
            {
                foreach (var pair in nestedDict)
                {
                    data[pair.Key] = pair.Value;
                }
            }

            foreach (var pair in raw)
            {
                if (pair.Key == "value" || pair.Key == "result" || pair.Key == "error" || pair.Key == "data")
                {
                    continue;
                }

                data[pair.Key] = pair.Value;
            }

            return data;
        }
    }
}
