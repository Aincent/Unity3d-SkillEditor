using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace SkillEditor.Data
{
    public static class SkillSerializer
    {
        private static readonly JsonSerializerSettings CompactSettings = new JsonSerializerSettings
        {
            Formatting = Formatting.None,
            NullValueHandling = NullValueHandling.Ignore,
        };

        private static readonly JsonSerializerSettings PrettySettings = new JsonSerializerSettings
        {
            Formatting = Formatting.Indented,
            NullValueHandling = NullValueHandling.Ignore,
        };

        public static SkillGraphPayloadDto GraphToDto(SkillGraph graph, bool includeLayout = false)
        {
            var payload = new SkillGraphPayloadDto
            {
                Nodes = graph.Nodes.Values
                    .Select(n => new SkillNodeDto
                    {
                        Id = n.Id,
                        ActionType = n.ActionType,
                        Params = ExportParams(n.Params, keepEmptyText: n.ActionType == 7002),
                    })
                    .ToList(),
                Exec = SkillGraphTopology.BuildExecEdgeOrder(graph)
                    .Select(pair => new ExecEdgeDto
                    {
                        From = pair.From,
                        To = pair.To,
                        Port = graph.FindExecEdge(pair.From, pair.To)?.Port,
                    })
                    .ToList(),
                Data = graph.Edges
                    .Where(e => e.EdgeKind == SkillEdgeKind.Data)
                    .Where(e =>
                        graph.Nodes.ContainsKey(e.FromId)
                        && graph.Nodes.ContainsKey(e.ToId)
                        && !string.IsNullOrWhiteSpace(e.ToParam))
                    .Select(e => new DataEdgeDto
                    {
                        From = e.FromId,
                        To = e.ToId,
                        In = e.ToParam,
                        Out = e.SourceParam ?? string.Empty,
                    })
                    .ToList(),
            };

            if (includeLayout)
            {
                payload.Meta = new SkillGraphMetaDto
                {
                    SkillId = graph.SkillId,
                    Version = graph.Version,
                };
                payload.Layout = graph.Nodes.ToDictionary(
                    kv => kv.Key,
                    kv => new NodeLayoutDto { X = kv.Value.X, Y = kv.Value.Y });
            }

            return payload;
        }

        public static SkillGraph DtoToGraph(
            SkillGraphPayloadDto payload,
            bool applyAutoLayoutWhenMissingLayout = true)
        {
            var graph = new SkillGraph();
            if (payload == null)
            {
                return graph;
            }

            if (payload.Meta != null)
            {
                graph.SkillId = payload.Meta.SkillId ?? graph.SkillId;
                graph.Version = payload.Meta.Version;
            }

            if (payload.Nodes != null)
            {
                foreach (var raw in payload.Nodes)
                {
                    if (raw == null || string.IsNullOrWhiteSpace(raw.Id))
                    {
                        continue;
                    }

                    var node = new SkillNode
                    {
                        Id = raw.Id,
                        ActionType = raw.ActionType,
                        Params = raw.Params != null
                            ? new Dictionary<string, object>(raw.Params)
                            : new Dictionary<string, object>(),
                    };

                    if (payload.Layout != null && payload.Layout.TryGetValue(node.Id, out var layout))
                    {
                        node.X = layout.X;
                        node.Y = layout.Y;
                    }

                    graph.AddNode(node);
                }
            }

            if (payload.Exec != null)
            {
                foreach (var raw in payload.Exec)
                {
                    if (raw == null)
                    {
                        continue;
                    }

                    var fromId = (raw.From ?? string.Empty).Trim();
                    var toId = (raw.To ?? string.Empty).Trim();
                    if (!graph.Nodes.ContainsKey(fromId) || !graph.Nodes.ContainsKey(toId))
                    {
                        continue;
                    }

                    graph.Edges.Add(new SkillEdge
                    {
                        FromId = fromId,
                        ToId = toId,
                        EdgeKind = SkillEdgeKind.Exec,
                        Port = string.IsNullOrWhiteSpace(raw.Port) ? null : raw.Port.Trim(),
                    });
                }
            }

            if (payload.Data != null)
            {
                foreach (var raw in payload.Data)
                {
                    if (raw == null)
                    {
                        continue;
                    }

                    var fromId = (raw.From ?? string.Empty).Trim();
                    var toId = (raw.To ?? string.Empty).Trim();
                    var toParam = (raw.In ?? string.Empty).Trim();
                    if (!graph.Nodes.ContainsKey(fromId) || !graph.Nodes.ContainsKey(toId) || string.IsNullOrEmpty(toParam))
                    {
                        continue;
                    }

                    graph.Edges.Add(new SkillEdge
                    {
                        FromId = fromId,
                        ToId = toId,
                        EdgeKind = SkillEdgeKind.Data,
                        SourceParam = string.IsNullOrWhiteSpace(raw.Out) ? null : raw.Out.Trim(),
                        ToParam = toParam,
                    });
                }
            }

            var hasLayout = payload.Layout != null && payload.Layout.Count > 0;
            if (!hasLayout && applyAutoLayoutWhenMissingLayout)
            {
                SkillGraphAutoLayout.Apply(graph);
            }

            return graph;
        }

        /// <summary>
        /// 导出时去掉 null 和空字符串的参数：服务端「没配」和「配了空串」不是一回事
        /// （required 检查、读变量 default、target_uuid 等都按有没有这个键判断）。
        /// </summary>
        private static Dictionary<string, object> ExportParams(Dictionary<string, object> source, bool keepEmptyText)
        {
            var result = new Dictionary<string, object>();
            if (source == null)
            {
                return result;
            }

            foreach (var pair in source)
            {
                if (pair.Value == null || (!keepEmptyText && pair.Value is string text && text.Length == 0))
                {
                    continue;
                }

                result[pair.Key] = pair.Value;
            }

            return result;
        }

        public static SkillGraph ImportGraphJson(string json)
        {
            return DtoToGraph(JsonConvert.DeserializeObject<SkillGraphPayloadDto>(json));
        }

        public static SkillGraph ImportGraphJsonFile(string path)
        {
            return ImportGraphJson(File.ReadAllText(path));
        }

        public static void ExportGraphJson(SkillGraph graph, string path, bool pretty = true, bool includeLayout = false)
        {
            var dto = GraphToDto(graph, includeLayout);
            var settings = pretty ? PrettySettings : CompactSettings;
            File.WriteAllText(path, JsonConvert.SerializeObject(dto, settings));
        }

        public static string ToCompactJson(object value)
        {
            return JsonConvert.SerializeObject(value, CompactSettings);
        }

        public static SkillGraphPayloadDto ParsePayloadFromExcelCells(string nodesJson, string execJson, string dataJson)
        {
            return new SkillGraphPayloadDto
            {
                Nodes = ParseArray<SkillNodeDto>(nodesJson),
                Exec = ParseArray<ExecEdgeDto>(execJson),
                Data = ParseArray<DataEdgeDto>(dataJson),
            };
        }

        private static List<T> ParseArray<T>(string json)
        {
            if (string.IsNullOrWhiteSpace(json))
            {
                return new List<T>();
            }

            var token = JToken.Parse(json);
            return token.Type == JTokenType.Array
                ? token.ToObject<List<T>>() ?? new List<T>()
                : new List<T>();
        }
    }

    public static class SkillGraphAutoLayout
    {
        private const float StartX = 120f;
        private const float StartY = 100f;
        private const float StepX = 320f;
        private const float StepY = 180f;

        public static void Apply(SkillGraph graph)
        {
            if (graph.Nodes.Count == 0)
            {
                return;
            }

            var nodeIds = graph.Nodes.Keys.ToList();
            var rank = new Dictionary<string, int>();
            for (var i = 0; i < nodeIds.Count; i++)
            {
                rank[nodeIds[i]] = i;
            }

            var adjacency = nodeIds.ToDictionary(id => id, id => new List<string>());
            var indegree = nodeIds.ToDictionary(id => id, id => 0);
            foreach (var edge in graph.Edges)
            {
                if (!adjacency.ContainsKey(edge.FromId) || !adjacency.ContainsKey(edge.ToId))
                {
                    continue;
                }

                adjacency[edge.FromId].Add(edge.ToId);
                indegree[edge.ToId]++;
            }

            var level = nodeIds.ToDictionary(id => id, id => 0);
            var roots = indegree
                .Where(kv => kv.Value == 0)
                .Select(kv => kv.Key)
                .OrderBy(id => rank[id])
                .ThenBy(id => id, StringComparer.Ordinal)
                .ToList();

            var queue = new Queue<string>(roots);
            var enqueued = new HashSet<string>(roots);
            while (queue.Count > 0)
            {
                var current = queue.Dequeue();
                var baseLevel = level[current];
                foreach (var nxt in adjacency[current])
                {
                    if (level[nxt] < baseLevel + 1)
                    {
                        level[nxt] = baseLevel + 1;
                    }

                    if (enqueued.Add(nxt))
                    {
                        queue.Enqueue(nxt);
                    }
                }
            }

            var discoverIndex = new Dictionary<string, int>();
            var tick = 0;
            void Visit(string nodeId)
            {
                if (discoverIndex.ContainsKey(nodeId))
                {
                    return;
                }

                discoverIndex[nodeId] = tick++;
                foreach (var child in adjacency[nodeId])
                {
                    Visit(child);
                }
            }

            foreach (var root in roots)
            {
                Visit(root);
            }

            foreach (var nodeId in nodeIds)
            {
                Visit(nodeId);
            }

            var nodesByLevel = nodeIds.GroupBy(id => level[id]).ToDictionary(g => g.Key, g => g.ToList());
            foreach (var pair in nodesByLevel)
            {
                var ids = pair.Value;
                ids.Sort((a, b) =>
                {
                    var da = discoverIndex.ContainsKey(a) ? discoverIndex[a] : int.MaxValue;
                    var db = discoverIndex.ContainsKey(b) ? discoverIndex[b] : int.MaxValue;
                    if (da != db)
                    {
                        return da.CompareTo(db);
                    }

                    var ra = rank.ContainsKey(a) ? rank[a] : int.MaxValue;
                    var rb = rank.ContainsKey(b) ? rank[b] : int.MaxValue;
                    if (ra != rb)
                    {
                        return ra.CompareTo(rb);
                    }

                    return string.CompareOrdinal(a, b);
                });

                for (var row = 0; row < ids.Count; row++)
                {
                    var node = graph.Nodes[ids[row]];
                    node.X = StartX + pair.Key * StepX;
                    node.Y = StartY + row * StepY;
                }
            }
        }
    }
}
