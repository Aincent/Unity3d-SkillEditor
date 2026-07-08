using System;
using System.Collections.Generic;
using System.Linq;

namespace SkillEditor.Data
{
    /// <summary>
    /// 加载/保存时的图数据规范化（不修改 actionType；合法 type 以 action_catalog.json 为准）。
    /// </summary>
    public static class SkillGraphMigrator
    {
        public static void MigrateGraph(SkillGraph graph, Dictionary<int, ActionDefinition> catalog)
        {
            NormalizeDataEdges(graph, catalog);
            DeduplicateDataLinks(graph, catalog);
        }

        /// <summary>
        /// data 边 SourceParam 为空时，按 catalog 默认 out 补全。
        /// </summary>
        public static void NormalizeDataEdges(SkillGraph graph, Dictionary<int, ActionDefinition> catalog)
        {
            if (graph?.Edges == null || catalog == null)
            {
                return;
            }

            foreach (var edge in graph.Edges)
            {
                if (edge.EdgeKind != SkillEdgeKind.Data || !string.IsNullOrWhiteSpace(edge.SourceParam))
                {
                    continue;
                }

                if (!graph.Nodes.TryGetValue(edge.FromId, out var fromNode))
                {
                    continue;
                }

                if (!catalog.TryGetValue(fromNode.ActionType, out var def))
                {
                    edge.SourceParam = "result";
                    continue;
                }

                edge.SourceParam = ActionOutputRegistry.GetDefaultOutputKey(def);
            }
        }

        /// <summary>
        /// 合并同一 (from, to, in) 的重复 data 边（历史 Upsert 含 out 在去重 key 中导致）。
        /// </summary>
        public static void DeduplicateDataLinks(SkillGraph graph, Dictionary<int, ActionDefinition> catalog)
        {
            if (graph?.Edges == null || graph.Edges.Count == 0)
            {
                return;
            }

            var duplicateGroups = graph.Edges
                .Where(e => e.EdgeKind == SkillEdgeKind.Data && !string.IsNullOrEmpty(e.ToParam))
                .GroupBy(e => DataLinkKey(e.FromId, e.ToId, e.ToParam))
                .Where(g => g.Count() > 1)
                .ToList();

            foreach (var group in duplicateGroups)
            {
                var candidates = group.ToList();
                var keep = PickPreferredDataLink(candidates, graph, catalog);
                foreach (var edge in candidates)
                {
                    if (!ReferenceEquals(edge, keep))
                    {
                        graph.Edges.Remove(edge);
                    }
                }
            }
        }

        private static string DataLinkKey(string fromId, string toId, string toParam)
        {
            return (fromId ?? string.Empty) + "->" + (toId ?? string.Empty) + "." + (toParam ?? string.Empty);
        }

        private static SkillEdge PickPreferredDataLink(
            IReadOnlyList<SkillEdge> candidates,
            SkillGraph graph,
            Dictionary<int, ActionDefinition> catalog)
        {
            if (candidates == null || candidates.Count == 0)
            {
                return null;
            }

            if (candidates.Count == 1)
            {
                return candidates[0];
            }

            string primary = null;
            if (graph.Nodes.TryGetValue(candidates[0].FromId, out var fromNode)
                && catalog != null
                && catalog.TryGetValue(fromNode.ActionType, out var fromDef))
            {
                primary = ActionOutputRegistry.GetDefaultOutputKey(fromDef);
            }

            SkillEdge best = null;
            var bestScore = int.MinValue;
            for (var i = 0; i < candidates.Count; i++)
            {
                var edge = candidates[i];
                var score = ScoreDataLinkOut(edge.SourceParam, primary);
                if (score > bestScore)
                {
                    bestScore = score;
                    best = edge;
                }
            }

            return best ?? candidates[candidates.Count - 1];
        }

        private static int ScoreDataLinkOut(string sourceParam, string primary)
        {
            if (string.IsNullOrWhiteSpace(sourceParam))
            {
                return 0;
            }

            if (!string.IsNullOrEmpty(primary)
                && string.Equals(sourceParam, primary, StringComparison.Ordinal))
            {
                return 100;
            }

            if (string.Equals(sourceParam, "result", StringComparison.Ordinal))
            {
                return 50;
            }

            if (string.Equals(sourceParam, "value", StringComparison.Ordinal))
            {
                return 10;
            }

            return 20;
        }
    }
}
