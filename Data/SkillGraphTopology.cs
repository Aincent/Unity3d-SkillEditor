using System;
using System.Collections.Generic;
using System.Linq;

namespace SkillEditor.Data
{
    public sealed class SkillGraphExecPlan
    {
        public List<string> Roots { get; } = new List<string>();
        public Dictionary<string, int> Indegree { get; } = new Dictionary<string, int>();
        public Dictionary<string, List<string>> Adjacency { get; } = new Dictionary<string, List<string>>();
        public List<string> BfsOrder { get; } = new List<string>();
        public Dictionary<string, int> BfsIndex { get; } = new Dictionary<string, int>();
        public HashSet<string> ExecReachable { get; } = new HashSet<string>();
    }

    public static class SkillGraphTopology
    {
        public static SkillGraphExecPlan BuildExecPlan(SkillGraph graph)
        {
            var plan = new SkillGraphExecPlan();
            if (graph?.Nodes == null || graph.Nodes.Count == 0)
            {
                return plan;
            }

            var nodeRank = graph.Nodes.Keys
                .Select((id, index) => new { id, index })
                .ToDictionary(x => x.id, x => x.index);

            foreach (var nodeId in graph.Nodes.Keys)
            {
                plan.Indegree[nodeId] = 0;
                plan.Adjacency[nodeId] = new List<string>();
            }

            foreach (var edge in graph.Edges)
            {
                if (edge.EdgeKind != SkillEdgeKind.Exec)
                {
                    continue;
                }

                if (!graph.Nodes.ContainsKey(edge.FromId) || !graph.Nodes.ContainsKey(edge.ToId))
                {
                    continue;
                }

                plan.Indegree[edge.ToId]++;
                plan.Adjacency[edge.FromId].Add(edge.ToId);
            }

            plan.Roots.AddRange(plan.Indegree
                .Where(kv => kv.Value == 0)
                .Select(kv => kv.Key)
                .OrderBy(id => nodeRank.TryGetValue(id, out var rank) ? rank : int.MaxValue)
                .ThenBy(id => id, StringComparer.Ordinal));

            var indegreeWork = plan.Indegree.ToDictionary(kv => kv.Key, kv => kv.Value);
            var queue = new List<string>(plan.Roots);
            var cursor = 0;
            while (cursor < queue.Count)
            {
                var nodeId = queue[cursor++];
                plan.BfsOrder.Add(nodeId);
                foreach (var child in plan.Adjacency[nodeId]
                             .OrderBy(id => nodeRank.TryGetValue(id, out var rank) ? rank : int.MaxValue)
                             .ThenBy(id => id, StringComparer.Ordinal))
                {
                    indegreeWork[child]--;
                    if (indegreeWork[child] <= 0)
                    {
                        queue.Add(child);
                    }
                }
            }

            for (var i = 0; i < plan.BfsOrder.Count; i++)
            {
                plan.BfsIndex[plan.BfsOrder[i]] = i;
                plan.ExecReachable.Add(plan.BfsOrder[i]);
            }

            return plan;
        }

        /// <summary>
        /// Exec 边拓扑序（与 GraphView SkillExecOrderHelper 序号一致）：先深搜主链，兄弟分支靠后。
        /// 用于 Export / Excel，避免按 Edges 插入顺序导出导致新建节点插队。
        /// </summary>
        public static List<(string From, string To)> BuildExecEdgeOrder(SkillGraph graph)
        {
            var ordered = new List<(string, string)>();
            if (graph?.Nodes == null || graph.Nodes.Count == 0)
            {
                return ordered;
            }

            var nodeRank = graph.Nodes.Keys
                .Select((id, index) => new { id, index })
                .ToDictionary(x => x.id, x => x.index);

            var adjacency = graph.Nodes.Keys.ToDictionary(id => id, _ => new List<string>());
            foreach (var edge in graph.Edges)
            {
                if (edge.EdgeKind != SkillEdgeKind.Exec)
                {
                    continue;
                }

                if (!graph.Nodes.ContainsKey(edge.FromId) || !graph.Nodes.ContainsKey(edge.ToId))
                {
                    continue;
                }

                adjacency[edge.FromId].Add(edge.ToId);
            }

            var indegree = graph.Nodes.Keys.ToDictionary(id => id, _ => 0);
            foreach (var edge in graph.Edges)
            {
                if (edge.EdgeKind == SkillEdgeKind.Exec
                    && graph.Nodes.ContainsKey(edge.FromId)
                    && graph.Nodes.ContainsKey(edge.ToId))
                {
                    indegree[edge.ToId]++;
                }
            }

            var seenNodes = new HashSet<string>();
            var seenEdges = new HashSet<(string, string)>();

            void Visit(string nodeId)
            {
                if (!seenNodes.Add(nodeId))
                {
                    return;
                }

                var children = adjacency[nodeId]
                    .OrderBy(id => nodeRank.TryGetValue(id, out var rank) ? rank : int.MaxValue)
                    .ThenBy(id => id, StringComparer.Ordinal)
                    .ToList();

                foreach (var child in children)
                {
                    var key = (nodeId, child);
                    if (seenEdges.Add(key))
                    {
                        ordered.Add(key);
                    }

                    Visit(child);
                }
            }

            var roots = indegree
                .Where(kv => kv.Value == 0)
                .Select(kv => kv.Key)
                .OrderBy(id => nodeRank.TryGetValue(id, out var rank) ? rank : int.MaxValue)
                .ThenBy(id => id, StringComparer.Ordinal)
                .ToList();
            foreach (var root in roots)
            {
                Visit(root);
            }

            foreach (var nodeId in graph.Nodes.Keys
                         .OrderBy(id => nodeRank.TryGetValue(id, out var rank) ? rank : int.MaxValue)
                         .ThenBy(id => id, StringComparer.Ordinal))
            {
                Visit(nodeId);
            }

            return ordered;
        }

        public static bool HasExecCycle(SkillGraph graph)
        {
            var plan = BuildExecPlan(graph);
            return plan.BfsOrder.Count != graph.Nodes.Count;
        }
    }
}
