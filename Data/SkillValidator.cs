using System;
using System.Collections.Generic;
using System.Linq;

namespace SkillEditor.Data
{
    public sealed class ValidationResult
    {
        public List<string> Errors { get; } = new List<string>();
        public List<string> Warnings { get; } = new List<string>();
        public bool Ok => Errors.Count == 0;
    }

    public static class SkillValidator
    {
        public static ValidationResult ValidateGraph(
            SkillGraph graph,
            Dictionary<int, ActionDefinition> catalog,
            ActionCatalogSchema schema = null)
        {
            schema ??= new ActionCatalogSchema();
            var result = new ValidationResult();
            if (graph?.Nodes == null || graph.Nodes.Count == 0)
            {
                return result;
            }

            var inboundDataParams = graph.Nodes.Keys.ToDictionary(id => id, id => new HashSet<string>());
            foreach (var edge in graph.Edges)
            {
                if (edge.EdgeKind == SkillEdgeKind.Data
                    && inboundDataParams.ContainsKey(edge.ToId)
                    && !string.IsNullOrEmpty(edge.ToParam))
                {
                    inboundDataParams[edge.ToId].Add(edge.ToParam);
                }
            }

            foreach (var node in graph.Nodes.Values)
            {
                if (!catalog.TryGetValue(node.ActionType, out var actionDef))
                {
                    result.Errors.Add($"{node.Id}: 未知 actionType={node.ActionType}");
                    continue;
                }

                if (actionDef.Params == null)
                {
                    continue;
                }

                foreach (var pair in actionDef.Params)
                {
                    if (pair.Key == "use_prev_step_value"
                        && node.Params.TryGetValue(pair.Key, out var prevFlag)
                        && SafeBool(prevFlag))
                    {
                        result.Warnings.Add(
                            $"{node.Id}: use_prev_step_value 已废弃，请改用显式 data 边连接上游输出");
                    }

                    var providedByData = inboundDataParams[node.Id].Contains(pair.Key);
                    if (pair.Value != null
                        && pair.Value.Required
                        && !providedByData
                        && IsRequiredStaticValueMissing(node, pair.Key, pair.Value, schema))
                    {
                        result.Errors.Add($"{node.Id}: 缺少必填参数 {pair.Key}");
                    }

                    if (!providedByData)
                    {
                        ValidateStaticParamValue(node.Id, pair.Key, pair.Value, node.Params, schema, result);
                    }
                }
            }

            foreach (var edge in graph.Edges)
            {
                if (!graph.Nodes.ContainsKey(edge.FromId))
                {
                    result.Errors.Add($"边起点不存在: {edge.FromId}");
                }

                if (!graph.Nodes.ContainsKey(edge.ToId))
                {
                    result.Errors.Add($"边终点不存在: {edge.ToId}");
                }
            }

            if (SkillGraphTopology.HasExecCycle(graph))
            {
                result.Errors.Add("Exec 图存在循环依赖");
            }

            var hasExecEdges = graph.Edges.Any(e => e.EdgeKind == SkillEdgeKind.Exec);
            if (!hasExecEdges)
            {
                result.Errors.Add("技能图缺少 Exec 边；所有节点必须通过 Exec 链执行（combat_mgr 模型）");
            }

            var plan = SkillGraphTopology.BuildExecPlan(graph);
            ValidateExecReachability(graph, plan, result);
            ValidateDataLinks(graph, catalog, plan, result);

            if (graph.Nodes.Count > 1)
            {
                foreach (var nodeId in graph.Nodes.Keys)
                {
                    if (ActionOutputRegistry.IsTriggerType(graph.Nodes[nodeId].ActionType))
                    {
                        continue;
                    }

                    var inbound = graph.Edges.Any(e => e.EdgeKind == SkillEdgeKind.Exec && e.ToId == nodeId);
                    var outbound = graph.Edges.Any(e => e.EdgeKind == SkillEdgeKind.Exec && e.FromId == nodeId);
                    if (!inbound && !outbound && !plan.Roots.Contains(nodeId))
                    {
                        result.Warnings.Add($"{nodeId}: Exec 孤立节点");
                    }
                }
            }

            return result;
        }

        private static void ValidateExecReachability(SkillGraph graph, SkillGraphExecPlan plan, ValidationResult result)
        {
            foreach (var nodeId in graph.Nodes.Keys)
            {
                if (ActionOutputRegistry.IsTriggerType(graph.Nodes[nodeId].ActionType))
                {
                    continue;
                }

                if (!plan.ExecReachable.Contains(nodeId))
                {
                    result.Errors.Add($"{nodeId}: 不在 Exec 可达链上，无法被 runtime 执行");
                }
            }
        }

        private static void ValidateDataLinks(
            SkillGraph graph,
            Dictionary<int, ActionDefinition> catalog,
            SkillGraphExecPlan plan,
            ValidationResult result)
        {
            var writes = new Dictionary<string, int>();
            foreach (var edge in graph.Edges)
            {
                if (edge.EdgeKind != SkillEdgeKind.Data)
                {
                    continue;
                }

                if (!graph.Nodes.TryGetValue(edge.FromId, out var src)
                    || !graph.Nodes.TryGetValue(edge.ToId, out var dst))
                {
                    continue;
                }

                catalog.TryGetValue(dst.ActionType, out var dstAction);
                var dstParams = dstAction?.Params ?? new Dictionary<string, ActionParamSpec>();
                if (string.IsNullOrEmpty(edge.ToParam))
                {
                    result.Errors.Add($"{dst.Id}: data link 缺少 in (target_param)");
                    continue;
                }

                if (!dstParams.ContainsKey(edge.ToParam))
                {
                    result.Errors.Add($"{dst.Id}: data link 目标参数不存在 {edge.ToParam}");
                    continue;
                }

                if (string.IsNullOrEmpty(edge.SourceParam))
                {
                    result.Errors.Add(
                        $"{src.Id}->{dst.Id}.{edge.ToParam}: data link 缺少 out；必须指定上游 cache 字段（如 result/value）");
                    continue;
                }

                catalog.TryGetValue(src.ActionType, out var srcAction);
                if (srcAction == null)
                {
                    result.Errors.Add($"{src.Id}: 未知 actionType={src.ActionType}");
                    continue;
                }

                if (!ActionOutputRegistry.IsValidOutputKey(srcAction, edge.SourceParam))
                {
                    result.Errors.Add(
                        $"{src.Id}->{dst.Id}.{edge.ToParam}: out={edge.SourceParam} 不是合法输出字段");
                    continue;
                }

                if (!plan.ExecReachable.Contains(edge.FromId))
                {
                    result.Errors.Add(
                        $"{src.Id}->{dst.Id}.{edge.ToParam}: data 源 {edge.FromId} 不在 Exec 链上");
                    continue;
                }

                if (!plan.ExecReachable.Contains(edge.ToId))
                {
                    result.Errors.Add(
                        $"{src.Id}->{dst.Id}.{edge.ToParam}: data 目标 {edge.ToId} 不在 Exec 链上");
                    continue;
                }

                if (plan.BfsIndex.TryGetValue(edge.FromId, out var fromIdx)
                    && plan.BfsIndex.TryGetValue(edge.ToId, out var toIdx)
                    && fromIdx >= toIdx)
                {
                    result.Errors.Add(
                        $"{src.Id}->{dst.Id}.{edge.ToParam}: data 源必须在 Exec 顺序上先于消费者（{edge.FromId}#{fromIdx} >= {edge.ToId}#{toIdx}）");
                }

                var outType = ActionOutputRegistry.ResolveOutputPortType(srcAction, edge.SourceParam);
                var inType = dstParams[edge.ToParam]?.Type;
                if (!TypeCompatible(outType, inType))
                {
                    result.Warnings.Add(
                        $"{src.Id}->{dst.Id}.{edge.ToParam}: 类型可能不兼容 ({outType} -> {inType ?? "unknown"})");
                }

                var key = dst.Id + "." + edge.ToParam;
                writes[key] = writes.ContainsKey(key) ? writes[key] + 1 : 1;
            }

            foreach (var pair in writes)
            {
                if (pair.Value > 1)
                {
                    result.Warnings.Add($"{pair.Key}: 被 {pair.Value} 条 data link 写入，执行时后写覆盖先写");
                }
            }
        }

        private static bool TypeCompatible(string src, string dst)
        {
            if (string.IsNullOrEmpty(src) || string.IsNullOrEmpty(dst))
            {
                return true;
            }

            if (src == dst)
            {
                return true;
            }

            src = src.ToLowerInvariant();
            dst = dst.ToLowerInvariant();
            if ((src == "int" || src == "number") && (dst == "int" || dst == "number"))
            {
                return true;
            }

            if ((src == "enum" || src == "int") && (dst == "enum" || dst == "int"))
            {
                return true;
            }

            if (src == "enum" && dst == "number")
            {
                return true;
            }

            if (src == "bool" || src == "string" || src == "list_int"
                || dst == "bool" || dst == "string" || dst == "list_int")
            {
                return src == dst;
            }

            return false;
        }

        private static bool IsRequiredStaticValueMissing(
            SkillNode node,
            string key,
            ActionParamSpec spec,
            ActionCatalogSchema schema)
        {
            if (!node.Params.ContainsKey(key))
            {
                return true;
            }

            var resolved = ParamSpecResolver.Resolve(spec, schema);
            if (!ParamTypeRegistry.IsListType(resolved.Type))
            {
                return false;
            }

            return ListParamHelper.IsEmptyList(node.Params[key], resolved.Type);
        }

        private static void ValidateStaticParamValue(
            string nodeId,
            string key,
            ActionParamSpec spec,
            Dictionary<string, object> paramValues,
            ActionCatalogSchema schema,
            ValidationResult result)
        {
            if (spec == null || paramValues == null)
            {
                return;
            }

            var resolved = ParamSpecResolver.Resolve(spec, schema);
            if (!ParamTypeRegistry.IsListType(resolved.Type))
            {
                return;
            }

            if (!paramValues.TryGetValue(key, out var value))
            {
                return;
            }

            var formatted = ListParamHelper.Format(value, resolved.Type);
            ListParamHelper.Parse(formatted, resolved.Type, resolved.Separators, out var invalidSegments);
            if (invalidSegments.Count > 0)
            {
                result.Warnings.Add(
                    $"{nodeId}: 参数 {key} 含非法片段: {string.Join(", ", invalidSegments)}");
            }
        }

        private static bool SafeBool(object value)
        {
            if (value is bool b)
            {
                return b;
            }

            if (value == null)
            {
                return false;
            }

            if (value is int or long or float or double)
            {
                return Convert.ToDouble(value) != 0;
            }

            var text = Convert.ToString(value).Trim().ToLowerInvariant();
            return text is "1" or "true" or "yes" or "y" or "on";
        }
    }
}
