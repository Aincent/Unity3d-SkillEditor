using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace SkillEditor.Data
{
    /// <summary>
    /// 对齐 combat_mgr ActionFlow._run_graph_nodes：Exec BFS + inject_data_edges。
    /// </summary>
    public static class SkillGraphExecutor
    {
        public sealed class RuntimeContext
        {
            public string SkillId { get; set; }
            public int SkillLevel { get; set; } = 1;
            public int StepIndex { get; set; }
            public int TickCount { get; set; } = 1;
            public int Seed { get; set; }
            public Dictionary<string, object> CasterAttrs { get; set; } = new Dictionary<string, object>();
            public Dictionary<string, object> TargetAttrs { get; set; } = new Dictionary<string, object>();
            public Dictionary<string, object> Config { get; set; } = new Dictionary<string, object>();
            public object Prev { get; set; }
        }

        public static List<string> Simulate(
            SkillGraph graph,
            Dictionary<int, ActionDefinition> catalog,
            RuntimeContext runtimeContext = null)
        {
            var ctx = runtimeContext ?? new RuntimeContext();
            if (string.IsNullOrEmpty(ctx.SkillId))
            {
                ctx.SkillId = graph.SkillId;
            }

            var logs = new List<string>();
            if (graph?.Nodes == null || graph.Nodes.Count == 0)
            {
                return logs;
            }

            var plan = SkillGraphTopology.BuildExecPlan(graph);
            var dataEdges = graph.Edges.Where(e => e.EdgeKind == SkillEdgeKind.Data).ToList();
            var injected = graph.Nodes.Keys.ToDictionary(id => id, _ => new Dictionary<string, object>());
            var cache = graph.Nodes.Keys.ToDictionary(id => id, _ => new Dictionary<string, object>());
            var executed = new HashSet<string>();
            var indegreeWork = plan.Indegree.ToDictionary(kv => kv.Key, kv => kv.Value);
            var queue = new List<string>(plan.Roots);
            var cursor = 0;
            var stepIndex = 0;
            object prevValue = ctx.Prev ?? 0;

            while (cursor < queue.Count)
            {
                var nodeId = queue[cursor++];
                if (executed.Contains(nodeId))
                {
                    continue;
                }

                var node = graph.Nodes[nodeId];
                catalog.TryGetValue(node.ActionType, out var def);
                var desc = def != null ? def.DisplayName : node.ActionType.ToString();

                if (ActionOutputRegistry.IsTriggerType(node.ActionType))
                {
                    cache[nodeId] = new Dictionary<string, object>();
                    executed.Add(nodeId);
                    logs.Add($"[exec][trigger][{node.ActionType}][node={nodeId}] Skip run {desc}");
                    PropagateExec(nodeId, plan, indegreeWork, queue, blockChildren: false);
                    continue;
                }

                stepIndex++;
                ctx.StepIndex = stepIndex;
                ctx.Prev = prevValue;
                var merged = MergeParams(node.Params, injected[nodeId]);
                Dictionary<string, object> payload;
                try
                {
                    payload = SkillNodeSimulator.RunNode(node, merged, ctx, catalog);
                }
                catch (Exception ex)
                {
                    payload = new Dictionary<string, object> { { "error", ex.Message } };
                    logs.Add($"[error][{nodeId}] {ex.Message}");
                }

                cache[nodeId] = payload;
                executed.Add(nodeId);

                InjectDataEdges(dataEdges, cache, injected, logs);

                logs.Add(
                    $"[exec][step={stepIndex}][{node.ActionType}][node={nodeId}] {desc} params={FormatDict(merged)} cache={FormatDict(payload)}");

                if (payload.TryGetValue("value", out var primary))
                {
                    prevValue = primary;
                    logs.Add($"[prev] updated={FormatValue(primary)}");
                }
                else if (payload.TryGetValue("result", out var resultPrimary))
                {
                    prevValue = resultPrimary;
                    logs.Add($"[prev] updated={FormatValue(resultPrimary)}");
                }

                var blockChildren = ShouldBlockExecPropagation(payload);
                if (blockChildren)
                {
                    logs.Add($"[exec][{nodeId}] condition false -> block downstream exec");
                }

                PropagateExec(nodeId, plan, indegreeWork, queue, blockChildren);
            }

            foreach (var nodeId in graph.Nodes.Keys.Where(id => !executed.Contains(id)))
            {
                logs.Add($"[warn][{nodeId}] 未进入 Exec 队列（不可达或上游条件阻断）");
            }

            return logs;
        }

        private static void PropagateExec(
            string nodeId,
            SkillGraphExecPlan plan,
            Dictionary<string, int> indegreeWork,
            List<string> queue,
            bool blockChildren)
        {
            if (blockChildren)
            {
                return;
            }

            if (!plan.Adjacency.TryGetValue(nodeId, out var children))
            {
                return;
            }

            foreach (var child in children)
            {
                indegreeWork[child]--;
                if (indegreeWork[child] <= 0)
                {
                    queue.Add(child);
                }
            }
        }

        private static void InjectDataEdges(
            List<SkillEdge> dataEdges,
            Dictionary<string, Dictionary<string, object>> cache,
            Dictionary<string, Dictionary<string, object>> injected,
            List<string> logs)
        {
            foreach (var edge in dataEdges)
            {
                if (string.IsNullOrEmpty(edge.SourceParam) || string.IsNullOrEmpty(edge.ToParam))
                {
                    continue;
                }

                if (!cache.TryGetValue(edge.FromId, out var fromCache) || fromCache == null)
                {
                    continue;
                }

                if (!fromCache.TryGetValue(edge.SourceParam, out var val) || val == null)
                {
                    continue;
                }

                if (!injected.TryGetValue(edge.ToId, out var targetParams))
                {
                    continue;
                }

                targetParams[edge.ToParam] = val;
                logs.Add(
                    $"[inject][{edge.FromId}.{edge.SourceParam} -> {edge.ToId}.{edge.ToParam}] value={FormatValue(val)}");
            }
        }

        private static Dictionary<string, object> MergeParams(
            Dictionary<string, object> staticParams,
            Dictionary<string, object> injectedParams)
        {
            var merged = staticParams != null
                ? new Dictionary<string, object>(staticParams)
                : new Dictionary<string, object>();
            if (injectedParams == null)
            {
                return merged;
            }

            foreach (var pair in injectedParams)
            {
                merged[pair.Key] = pair.Value;
            }

            return merged;
        }

        private static bool ShouldBlockExecPropagation(Dictionary<string, object> payload)
        {
            if (payload == null)
            {
                return false;
            }

            if (payload.TryGetValue("value", out var value) && value is bool valueBool && !valueBool)
            {
                return true;
            }

            if (payload.TryGetValue("result", out var result) && result is bool resultBool && !resultBool)
            {
                return true;
            }

            return false;
        }

        private static string FormatValue(object value)
        {
            return value == null ? "null" : Convert.ToString(value);
        }

        private static string FormatDict(Dictionary<string, object> dict)
        {
            if (dict == null || dict.Count == 0)
            {
                return "{}";
            }

            return "{" + string.Join(", ", dict.Select(kv => kv.Key + "=" + FormatValue(kv.Value))) + "}";
        }
    }
}
