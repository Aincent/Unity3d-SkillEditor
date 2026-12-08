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

    /// <summary>
    /// 编辑器侧的编译检查，规则对齐 combat_mgr/graph_compiler.lua（见 ARCHITECTURE.md 6.1 / 6.2）：
    /// lazy 纯计算节点、只连 data 的效果节点、循环体边界、data 边顺序与缺值、端口名与类型、required、变量。
    /// 服务端编译直接失败或标了 error 的（未知节点、exec 环、效果节点没接 exec、越过循环体、变量名不是静态字符串），
    /// 以及连了也不会生效的（端口不存在、类型不符、实体连到枚举口、required 没值）记 Errors；其余记 Warnings。
    /// 每条消息以「节点 id:」开头，方便 Console 定位节点。
    /// </summary>
    public static class SkillValidator
    {
        private const int LoopActionType = 8002;
        private const int GetVarActionType = 7400;
        private const int SetVarActionType = 7401;
        private const string BodyPort = "body";
        private const string DonePort = "done";

        private sealed class DataLink
        {
            public int From;
            public int To;
            public string Out;
            public string In;
        }

        private sealed class Compiled
        {
            public List<string> Ids;
            public List<SkillNode> Nodes;
            public List<ActionDefinition> Defs;
            public List<List<int>> AllAdj;
            public List<List<int>> ExecAdj;
            public Dictionary<int, List<int>> BodyAdj = new Dictionary<int, List<int>>();
            public int[] Indegree;
            public int[] RuntimeIndegree;
            public bool[] Lazy;
            public bool[] Disabled;
            public int[] Owner;
            public Dictionary<int, HashSet<int>> BodySet = new Dictionary<int, HashSet<int>>();
            public List<int> Roots = new List<int>();
            public Dictionary<int, int> RootPos = new Dictionary<int, int>();
            public List<DataLink> Data = new List<DataLink>();
            public Dictionary<int, List<DataLink>> DataIn = new Dictionary<int, List<DataLink>>();
            public Dictionary<int, List<DataLink>> DataOut = new Dictionary<int, List<DataLink>>();
        }

        public static ValidationResult ValidateGraph(
            SkillGraph graph,
            Dictionary<int, ActionDefinition> catalog,
            ActionCatalogSchema schema = null,
            NodeContract contract = null)
        {
            schema ??= new ActionCatalogSchema();
            catalog ??= new Dictionary<int, ActionDefinition>();
            var result = new ValidationResult();
            if (graph?.Nodes == null || graph.Nodes.Count == 0)
            {
                return result;
            }

            var c = new Compiled
            {
                Ids = graph.Nodes.Keys.ToList(),
            };
            c.Nodes = c.Ids.Select(id => graph.Nodes[id]).ToList();
            c.Defs = c.Nodes
                .Select(n => catalog.TryGetValue(n.ActionType, out var def) ? def : null)
                .ToList();
            var count = c.Ids.Count;
            var index = new Dictionary<string, int>();
            for (var i = 0; i < count; i++)
            {
                index[c.Ids[i]] = i;
            }

            ValidateNodes(c, schema, contract, result);

            foreach (var edge in graph.Edges)
            {
                if (!index.ContainsKey(edge.FromId ?? string.Empty))
                {
                    result.Errors.Add($"边起点不存在: {edge.FromId}");
                }

                if (!index.ContainsKey(edge.ToId ?? string.Empty))
                {
                    result.Errors.Add($"边终点不存在: {edge.ToId}");
                }
            }

            BuildExecGraph(c, graph, index, result);
            if (HasCycle(c))
            {
                result.Errors.Add("Exec 图存在环（含循环 body 边）；服务端编译直接失败");
            }

            BuildDataLinks(c, graph, index, result);
            ClassifyNodes(c, graph, result);
            BuildLoops(c, result);
            BuildRoots(c);
            CheckJoin(c, result);
            CheckDataOrder(c, result);
            CheckLazyCycles(c, result);
            CheckPorts(c, contract, result);
            CheckRequired(c, schema, result);
            CheckVariables(c, result);
            return result;
        }

        // ---------------------------------------------------------------- 节点

        private static void ValidateNodes(
            Compiled c,
            ActionCatalogSchema schema,
            NodeContract contract,
            ValidationResult result)
        {
            for (var i = 0; i < c.Ids.Count; i++)
            {
                var node = c.Nodes[i];
                var def = c.Defs[i];
                if (def == null)
                {
                    result.Errors.Add($"{node.Id}: 未知 actionType={node.ActionType}");
                    continue;
                }

                if (contract != null && !def.InContract)
                {
                    result.Errors.Add(
                        $"{node.Id}: actionType={node.ActionType} 不在服务端节点契约里（skill_graph_nodes.json），服务端建不出这个节点");
                    continue;
                }

                if (def.Params == null)
                {
                    continue;
                }

                foreach (var pair in def.Params)
                {
                    if (pair.Key == "use_prev_step_value"
                        && node.Params.TryGetValue(pair.Key, out var prevFlag)
                        && SafeBool(prevFlag))
                    {
                        result.Warnings.Add(
                            $"{node.Id}: use_prev_step_value 已废弃，请改用显式 data 边连接上游输出");
                    }

                    ValidateStaticParamValue(node.Id, pair.Key, pair.Value, node.Params, schema, result);
                }
            }
        }

        // ---------------------------------------------------------------- exec 图

        private static void BuildExecGraph(
            Compiled c,
            SkillGraph graph,
            Dictionary<string, int> index,
            ValidationResult result)
        {
            var count = c.Ids.Count;
            c.AllAdj = Enumerable.Range(0, count).Select(_ => new List<int>()).ToList();
            c.ExecAdj = Enumerable.Range(0, count).Select(_ => new List<int>()).ToList();
            c.Indegree = new int[count];
            c.RuntimeIndegree = new int[count];

            foreach (var edge in graph.Edges)
            {
                if (edge.EdgeKind != SkillEdgeKind.Exec
                    || !index.TryGetValue(edge.FromId ?? string.Empty, out var from)
                    || !index.TryGetValue(edge.ToId ?? string.Empty, out var to))
                {
                    continue;
                }

                c.AllAdj[from].Add(to);
                c.Indegree[to]++;

                var toDef = c.Defs[to];
                if (toDef != null && !toDef.ExecInput)
                {
                    result.Errors.Add(
                        $"{c.Ids[to]}: 触发器根节点不能接 exec 入边（{c.Ids[from]} -> {c.Ids[to]}）");
                }

                var isLoop = c.Nodes[from].ActionType == LoopActionType;
                var port = string.IsNullOrWhiteSpace(edge.Port) ? null : edge.Port;
                if (isLoop && port == BodyPort)
                {
                    if (!c.BodyAdj.TryGetValue(from, out var bodyTargets))
                    {
                        bodyTargets = new List<int>();
                        c.BodyAdj[from] = bodyTargets;
                    }

                    bodyTargets.Add(to);
                    continue;
                }

                // 出口名以契约为准（8000 有 true / false，8002 有 body / done）；没有契约信息时只认循环的 done。
                var fromDef = c.Defs[from];
                var portOk = port == null
                             || (fromDef != null && fromDef.HasNamedExecOutputs
                                 ? fromDef.ExecOutputs.Contains(port)
                                 : isLoop && port == DonePort);
                if (!portOk)
                {
                    result.Warnings.Add(
                        $"{c.Ids[from]}: exec 边 {c.Ids[from]} -> {c.Ids[to]} 的 port=\"{port}\" 无效"
                        + "（8000 条件分支有 true / false，8002 循环有 body / done），服务端按普通边处理");
                }

                c.ExecAdj[from].Add(to);
                c.RuntimeIndegree[to]++;
            }
        }

        private static bool HasCycle(Compiled c)
        {
            var count = c.Ids.Count;
            var indegree = (int[])c.Indegree.Clone();
            var queue = new List<int>();
            for (var i = 0; i < count; i++)
            {
                if (indegree[i] == 0)
                {
                    queue.Add(i);
                }
            }

            for (var cursor = 0; cursor < queue.Count; cursor++)
            {
                foreach (var next in c.AllAdj[queue[cursor]])
                {
                    indegree[next]--;
                    if (indegree[next] == 0)
                    {
                        queue.Add(next);
                    }
                }
            }

            return queue.Count != count;
        }

        // ---------------------------------------------------------------- data 边

        private static void BuildDataLinks(
            Compiled c,
            SkillGraph graph,
            Dictionary<string, int> index,
            ValidationResult result)
        {
            foreach (var edge in graph.Edges)
            {
                if (edge.EdgeKind != SkillEdgeKind.Data
                    || !index.TryGetValue(edge.FromId ?? string.Empty, out var from)
                    || !index.TryGetValue(edge.ToId ?? string.Empty, out var to))
                {
                    continue;
                }

                if (string.IsNullOrEmpty(edge.ToParam))
                {
                    result.Errors.Add($"{c.Ids[to]}: data 边 {c.Ids[from]} -> {c.Ids[to]} 缺少 in（目标输入）");
                    continue;
                }

                if (string.IsNullOrEmpty(edge.SourceParam))
                {
                    result.Errors.Add(
                        $"{c.Ids[from]}: data 边 {c.Ids[from]} -> {c.Ids[to]}.{edge.ToParam} 缺少 out（上游输出，如 result）");
                    continue;
                }

                var link = new DataLink { From = from, To = to, Out = edge.SourceParam, In = edge.ToParam };
                c.Data.Add(link);
                ListOf(c.DataIn, to).Add(link);
                ListOf(c.DataOut, from).Add(link);
            }
        }

        private static List<DataLink> ListOf(Dictionary<int, List<DataLink>> map, int key)
        {
            if (!map.TryGetValue(key, out var list))
            {
                list = new List<DataLink>();
                map[key] = list;
            }

            return list;
        }

        private static readonly List<DataLink> NoLinks = new List<DataLink>();

        private static List<DataLink> Links(Dictionary<int, List<DataLink>> map, int key)
        {
            return map.TryGetValue(key, out var list) ? list : NoLinks;
        }

        // ---------------------------------------------------------------- lazy / disabled

        private static void ClassifyNodes(Compiled c, SkillGraph graph, ValidationResult result)
        {
            var count = c.Ids.Count;
            c.Lazy = new bool[count];
            c.Disabled = new bool[count];
            var hasExecEdges = graph.Edges.Any(e => e.EdgeKind == SkillEdgeKind.Exec);

            for (var i = 0; i < count; i++)
            {
                var def = c.Defs[i];
                if (def == null || def.IsTrigger)
                {
                    continue;
                }

                var noExec = c.Indegree[i] == 0 && c.AllAdj[i].Count == 0;
                if (!noExec)
                {
                    continue;
                }

                var hasDataOut = Links(c.DataOut, i).Count > 0;
                if (hasDataOut)
                {
                    if (def.IsPure)
                    {
                        // 只连 data 边的纯计算节点：用到它的节点执行前按需计算，不需要接 exec。
                        c.Lazy[i] = true;
                    }
                    else if (hasExecEdges)
                    {
                        c.Disabled[i] = true;
                        result.Errors.Add(
                            $"{c.Ids[i]}: {def.DisplayName} 只连了 data 边、没接 exec 边，执行时机不明确，服务端不会执行它（请接到 exec 链上）");
                    }

                    continue;
                }

                if (count <= 1 || !hasExecEdges)
                {
                    continue;
                }

                if (def.IsExecOnly)
                {
                    result.Warnings.Add(
                        $"{c.Ids[i]}: {def.DisplayName} 没接任何 exec 边，会作为根节点最先无条件执行");
                }
                else
                {
                    result.Warnings.Add($"{c.Ids[i]}: 孤立节点（没有 exec 边，输出也没人用）");
                }
            }
        }

        // ---------------------------------------------------------------- 循环

        private static void BuildLoops(Compiled c, ValidationResult result)
        {
            var count = c.Ids.Count;
            c.Owner = Enumerable.Repeat(-1, count).ToArray();
            var loops = new List<int>();
            for (var i = 0; i < count; i++)
            {
                if (c.Nodes[i].ActionType == LoopActionType)
                {
                    loops.Add(i);
                }
            }

            foreach (var loop in loops)
            {
                var set = new HashSet<int>();
                var stack = new Stack<int>();
                if (c.BodyAdj.TryGetValue(loop, out var starts))
                {
                    foreach (var start in starts)
                    {
                        if (set.Add(start))
                        {
                            stack.Push(start);
                        }
                    }
                }

                while (stack.Count > 0)
                {
                    foreach (var next in c.AllAdj[stack.Pop()])
                    {
                        if (set.Add(next))
                        {
                            stack.Push(next);
                        }
                    }
                }

                c.BodySet[loop] = set;
                if (set.Count == 0)
                {
                    result.Warnings.Add($"{c.Ids[loop]}: 循环没有接 body 出口，循环体为空");
                }
            }

            // 节点属于包含它的最内层循环（循环体最小的那个）。
            for (var i = 0; i < count; i++)
            {
                var best = -1;
                foreach (var loop in loops)
                {
                    if (c.BodySet[loop].Contains(i)
                        && (best < 0 || c.BodySet[loop].Count < c.BodySet[best].Count))
                    {
                        best = loop;
                    }
                }

                c.Owner[i] = best;
            }

            for (var from = 0; from < count; from++)
            {
                foreach (var to in c.ExecAdj[from])
                {
                    if (c.Owner[from] == c.Owner[to])
                    {
                        continue;
                    }

                    var loop = c.Owner[from] >= 0 ? c.Owner[from] : c.Owner[to];
                    result.Errors.Add(
                        $"{c.Ids[loop]}: exec 边 {c.Ids[from]} -> {c.Ids[to]} 越过了循环 {c.Ids[loop]} 的循环体"
                        + "（循环体只能从循环的 done 出口离开），服务端不会执行这个循环");
                    if (c.Owner[from] >= 0)
                    {
                        c.Disabled[c.Owner[from]] = true;
                    }

                    if (c.Owner[to] >= 0)
                    {
                        c.Disabled[c.Owner[to]] = true;
                    }
                }
            }
        }

        /// <summary>来源在循环体内、消费方在循环外：返回来源所在、不包含消费方的最外层循环；否则 -1。</summary>
        private static int LoopEscape(Compiled c, int source, int consumer)
        {
            var escape = -1;
            var current = c.Owner[source];
            var guard = 0;
            while (current >= 0 && guard++ < c.Ids.Count)
            {
                if (!c.BodySet[current].Contains(consumer))
                {
                    escape = current;
                }

                current = c.Owner[current];
            }

            return escape;
        }

        // ---------------------------------------------------------------- 根节点

        private static void BuildRoots(Compiled c)
        {
            var count = c.Ids.Count;
            var isRoot = new bool[count];
            var deps = new int[count];
            var users = Enumerable.Range(0, count).Select(_ => new List<int>()).ToList();
            for (var i = 0; i < count; i++)
            {
                isRoot[i] = c.RuntimeIndegree[i] == 0 && c.Owner[i] < 0 && !c.Lazy[i] && !c.Disabled[i];
            }

            foreach (var link in c.Data)
            {
                if (isRoot[link.From] && isRoot[link.To] && link.From != link.To)
                {
                    deps[link.To]++;
                    users[link.From].Add(link.To);
                }
            }

            // 根节点之间有 data 边时取值方排在前面，其余保持 nodes 书写顺序。
            var placed = new bool[count];
            var progressed = true;
            while (progressed)
            {
                progressed = false;
                for (var i = 0; i < count; i++)
                {
                    if (!isRoot[i] || placed[i] || deps[i] != 0)
                    {
                        continue;
                    }

                    placed[i] = true;
                    c.Roots.Add(i);
                    foreach (var user in users[i])
                    {
                        deps[user]--;
                    }

                    progressed = true;
                    break;
                }
            }

            for (var i = 0; i < count; i++)
            {
                if (isRoot[i] && !placed[i])
                {
                    c.Roots.Add(i);
                }
            }

            for (var pos = 0; pos < c.Roots.Count; pos++)
            {
                c.RootPos[c.Roots[pos]] = pos;
            }
        }

        private static void CheckJoin(Compiled c, ValidationResult result)
        {
            for (var i = 0; i < c.Ids.Count; i++)
            {
                if (!c.Nodes[i].Params.TryGetValue("join", out var join) || join == null)
                {
                    continue;
                }

                var text = Convert.ToString(join);
                if (text.Length > 0 && text != "any" && text != "all")
                {
                    result.Warnings.Add($"{c.Ids[i]}: join=\"{text}\" 无效（只能是 any / all），服务端按 any 处理");
                }
            }
        }

        // ---------------------------------------------------------------- data 顺序 / 缺值

        private static bool Reaches(Compiled c, int from, int to)
        {
            var seen = new HashSet<int>();
            var stack = new Stack<int>();
            stack.Push(from);
            while (stack.Count > 0)
            {
                foreach (var next in c.AllAdj[stack.Pop()])
                {
                    if (next == to)
                    {
                        return true;
                    }

                    if (seen.Add(next))
                    {
                        stack.Push(next);
                    }
                }
            }

            return false;
        }

        /// <summary>去掉 skip 后从根节点沿 exec 边还能不能走到 to（走不到 = skip 是必经节点）。</summary>
        private static bool ReachableWithout(Compiled c, IEnumerable<int> skip, int to)
        {
            var seen = new HashSet<int>(skip);
            var stack = new Stack<int>();
            foreach (var root in c.Roots)
            {
                if (seen.Add(root))
                {
                    stack.Push(root);
                }
            }

            while (stack.Count > 0)
            {
                var node = stack.Pop();
                if (node == to)
                {
                    return true;
                }

                foreach (var next in c.AllAdj[node])
                {
                    if (seen.Add(next))
                    {
                        stack.Push(next);
                    }
                }
            }

            return false;
        }

        /// <summary>lazy 节点的非 lazy 上游（沿 lazy 链展开）。</summary>
        private static void EagerSources(Compiled c, int node, List<DataLink> output, HashSet<int> seen)
        {
            if (!seen.Add(node))
            {
                return;
            }

            foreach (var link in Links(c.DataIn, node))
            {
                if (c.Lazy[link.From])
                {
                    EagerSources(c, link.From, output, seen);
                }
                else
                {
                    output.Add(link);
                }
            }
        }

        private static void CheckSource(
            Compiled c,
            DataLink link,
            int consumer,
            HashSet<string> reported,
            ValidationResult result)
        {
            var source = link.From;
            if (c.Disabled[source])
            {
                return;
            }

            var label = $"{c.Ids[link.From]}.{link.Out} -> {c.Ids[link.To]}.{link.In}";
            var escape = LoopEscape(c, source, consumer);
            if (escape >= 0)
            {
                if (reported.Add("loop|" + label + "|" + consumer))
                {
                    result.Warnings.Add(
                        $"{c.Ids[consumer]}: data 边 {label}：{c.Ids[source]} 在循环 {c.Ids[escape]} 的循环体里，"
                        + $"{c.Ids[consumer]} 拿到的是最后一轮的值（循环 0 次时缺值，节点不执行）");
                }

                source = escape;
            }

            var sourceIsRoot = c.RootPos.ContainsKey(source);
            var consumerIsRoot = c.RootPos.ContainsKey(consumer);
            var ordered = Reaches(c, source, consumer)
                          || (sourceIsRoot && !consumerIsRoot)
                          || (sourceIsRoot && consumerIsRoot && c.RootPos[source] < c.RootPos[consumer]);
            if (!ordered)
            {
                if (reported.Add("order|" + label + "|" + consumer))
                {
                    result.Warnings.Add(
                        $"{c.Ids[consumer]}: data 边 {label}：不能保证 {c.Ids[source]} 先于 {c.Ids[consumer]} 执行（用 exec 边把它们连起来）");
                }
            }
            else if (!sourceIsRoot && escape < 0 && ReachableWithout(c, new[] { source }, consumer))
            {
                if (reported.Add("skip|" + label + "|" + consumer))
                {
                    result.Warnings.Add(
                        $"{c.Ids[consumer]}: data 边 {label}：{c.Ids[source]} 可能被跳过而 {c.Ids[consumer]} 照常执行，"
                        + "这时该输入缺值、节点不执行（分支汇合用 7203 条件选择）");
                }
            }
        }

        private static void CheckDataOrder(Compiled c, ValidationResult result)
        {
            var reported = new HashSet<string>();
            for (var i = 0; i < c.Ids.Count; i++)
            {
                if (c.Lazy[i] || c.Disabled[i])
                {
                    continue;
                }

                foreach (var link in Links(c.DataIn, i))
                {
                    if (!c.Lazy[link.From])
                    {
                        CheckSource(c, link, i, reported, result);
                        continue;
                    }

                    var sources = new List<DataLink>();
                    EagerSources(c, link.From, sources, new HashSet<int>());
                    foreach (var upstream in sources)
                    {
                        CheckSource(c, upstream, i, reported, result);
                    }
                }
            }
        }

        private static void CheckLazyCycles(Compiled c, ValidationResult result)
        {
            var state = new int[c.Ids.Count];
            for (var i = 0; i < c.Ids.Count; i++)
            {
                if (c.Lazy[i] && state[i] == 0)
                {
                    VisitLazy(c, i, state, result);
                }
            }
        }

        private static void VisitLazy(Compiled c, int node, int[] state, ValidationResult result)
        {
            state[node] = 1;
            foreach (var link in Links(c.DataOut, node))
            {
                var to = link.To;
                if (!c.Lazy[to])
                {
                    continue;
                }

                if (state[to] == 1)
                {
                    result.Errors.Add($"{c.Ids[to]}: 纯计算节点之间的 data 边成环");
                }
                else if (state[to] == 0)
                {
                    VisitLazy(c, to, state, result);
                }
            }

            state[node] = 2;
        }

        // ---------------------------------------------------------------- 端口

        /// <summary>输入端口类型；null = 这个节点没有这个输入。</summary>
        private static string ResolveInputType(
            ActionDefinition def,
            string name,
            NodeContract contract,
            out bool optional,
            out bool isStatic)
        {
            optional = false;
            isStatic = false;
            ActionParamSpec spec = null;
            if (def?.Params != null)
            {
                def.Params.TryGetValue(name, out spec);
            }

            if (spec != null)
            {
                optional = spec.Optional;
                isStatic = spec.Static;
                if (contract == null || spec.Declared)
                {
                    return spec.PinType;
                }
            }

            if (contract == null)
            {
                return null;
            }

            // 通用输入（target / entity / join / target_uuid）与效果节点的 targets / select / include_dead：
            // catalog 没列出来也合法。
            var common = contract.FindCommonInput(name);
            if (common == null
                && def != null
                && contract.ByType.TryGetValue(def.ActionType, out var contractNode)
                && contractNode.EffectPorts)
            {
                common = contract.FindEffectInput(name);
            }

            if (common != null)
            {
                isStatic = name == "join";
                return common.Type ?? PortTypes.Any;
            }

            return null;
        }

        private static void CheckPorts(Compiled c, NodeContract contract, ValidationResult result)
        {
            var writes = new Dictionary<string, int>();
            var writeNode = new Dictionary<string, string>();
            foreach (var link in c.Data)
            {
                var fromDef = c.Defs[link.From];
                var toDef = c.Defs[link.To];
                if (fromDef == null || toDef == null)
                {
                    continue;
                }

                var label = $"{c.Ids[link.From]}.{link.Out} -> {c.Ids[link.To]}.{link.In}";
                string outType = null;
                if (fromDef.NoValue && (link.Out == "value" || link.Out == "result"))
                {
                    result.Errors.Add(
                        $"{c.Ids[link.From]}: {fromDef.DisplayName} 没有主值 value / result（{label}），请改连具体的输出");
                }
                else if (!ActionOutputRegistry.IsValidOutputKey(fromDef, link.Out))
                {
                    result.Errors.Add(
                        $"{c.Ids[link.From]}: {fromDef.DisplayName} 没有输出 \"{link.Out}\"（{label}）");
                }
                else
                {
                    outType = ActionOutputRegistry.ResolveOutputPortType(fromDef, link.Out);
                }

                var inType = ResolveInputType(toDef, link.In, contract, out var optional, out var isStatic);
                if (inType == null)
                {
                    result.Errors.Add(
                        $"{c.Ids[link.To]}: {toDef.DisplayName} 没有输入 \"{link.In}\"（{label}）");
                }
                else if (isStatic)
                {
                    result.Errors.Add(
                        $"{c.Ids[link.To]}: {toDef.DisplayName} 的 \"{link.In}\" 只能填静态值，不能连线（{label}）");
                }

                if (outType != null && PortTypes.IsEntityType(outType) && PortTypes.IsChoiceInput(link.In))
                {
                    result.Errors.Add(
                        $"{c.Ids[link.To]}: {label}：{link.In} 是枚举（1 / 2 …）不是实体，实体请连到 target_uuid");
                }
                else if (outType != null && inType != null && !PortTypes.Compatible(outType, inType))
                {
                    result.Errors.Add(
                        $"{c.Ids[link.To]}: {label}：类型不符（{PortTypes.Normalize(outType)} -> {PortTypes.Normalize(inType)}）");
                }

                if (!optional)
                {
                    var key = c.Ids[link.To] + "." + link.In;
                    writes[key] = writes.TryGetValue(key, out var n) ? n + 1 : 1;
                    writeNode[key] = c.Ids[link.To];
                }
            }

            foreach (var pair in writes)
            {
                if (pair.Value > 1)
                {
                    result.Warnings.Add(
                        $"{writeNode[pair.Key]}: 输入 {pair.Key} 连了 {pair.Value} 条 data 边（最后执行的上游生效；分支汇合请用 7203 条件选择）");
                }
            }
        }

        private static void CheckRequired(Compiled c, ActionCatalogSchema schema, ValidationResult result)
        {
            for (var i = 0; i < c.Ids.Count; i++)
            {
                var def = c.Defs[i];
                if (def?.Params == null)
                {
                    continue;
                }

                var linked = new HashSet<string>(Links(c.DataIn, i).Select(l => l.In));
                foreach (var pair in def.Params)
                {
                    if (pair.Value == null || !pair.Value.Required || linked.Contains(pair.Key))
                    {
                        continue;
                    }

                    if (IsStaticValueMissing(c.Nodes[i], pair.Key, pair.Value, schema))
                    {
                        result.Errors.Add(
                            $"{c.Ids[i]}: {def.DisplayName} 的必填输入 \"{pair.Key}\" 既没连线也没填值");
                    }
                }
            }
        }

        // ---------------------------------------------------------------- 变量

        private static string VarKey(SkillNode node, out string scope)
        {
            scope = null;
            if (node.Params.TryGetValue("scope", out var rawScope) && rawScope != null)
            {
                var scopeText = Convert.ToString(rawScope);
                scope = scopeText.Length == 0 ? null : scopeText;
            }

            if (!node.Params.TryGetValue("name", out var rawName) || !(rawName is string name) || name.Length == 0)
            {
                return null;
            }

            return (scope ?? "local") + ":" + name;
        }

        private static void EagerConsumers(Compiled c, int node, List<int> output, HashSet<int> seen)
        {
            if (!seen.Add(node))
            {
                return;
            }

            foreach (var link in Links(c.DataOut, node))
            {
                if (c.Lazy[link.To])
                {
                    EagerConsumers(c, link.To, output, seen);
                }
                else
                {
                    output.Add(link.To);
                }
            }
        }

        private static bool HasStaticValue(SkillNode node, string key)
        {
            if (!node.Params.TryGetValue(key, out var value) || value == null)
            {
                return false;
            }

            return !(value is string text) || text.Length > 0;
        }

        private static void CheckVariables(Compiled c, ValidationResult result)
        {
            var setters = new SortedDictionary<string, List<int>>(StringComparer.Ordinal);
            var getters = new SortedDictionary<string, List<int>>(StringComparer.Ordinal);
            for (var i = 0; i < c.Ids.Count; i++)
            {
                var type = c.Nodes[i].ActionType;
                if (type != GetVarActionType && type != SetVarActionType)
                {
                    continue;
                }

                var key = VarKey(c.Nodes[i], out var scope);
                if (key == null)
                {
                    result.Errors.Add($"{c.Ids[i]}: 变量节点需要静态的字符串变量名 name");
                    continue;
                }

                if (scope != null && scope != "local" && scope != "cast" && scope != "unit")
                {
                    result.Warnings.Add($"{c.Ids[i]}: 变量 scope=\"{scope}\" 无效（只能是 local / cast / unit）");
                    continue;
                }

                var map = type == SetVarActionType ? setters : getters;
                if (!map.TryGetValue(key, out var list))
                {
                    list = new List<int>();
                    map[key] = list;
                }

                list.Add(i);
            }

            // 只检查 local：cast / unit 可能由别的跳、别的执行写入。
            foreach (var pair in getters)
            {
                if (!pair.Key.StartsWith("local:", StringComparison.Ordinal))
                {
                    continue;
                }

                var name = pair.Key.Substring(6);
                setters.TryGetValue(pair.Key, out var sets);
                foreach (var getter in pair.Value)
                {
                    if (HasStaticValue(c.Nodes[getter], "default"))
                    {
                        continue;
                    }

                    if (sets == null)
                    {
                        result.Warnings.Add($"{c.Ids[getter]}: 本地变量 \"{name}\" 被读取但从没写过（也没有 default）");
                        continue;
                    }

                    var consumers = new List<int>();
                    if (c.Lazy[getter])
                    {
                        EagerConsumers(c, getter, consumers, new HashSet<int>());
                    }
                    else
                    {
                        consumers.Add(getter);
                    }

                    foreach (var consumer in consumers)
                    {
                        // 在循环体里写、循环外读：按「循环节点写过」检查。
                        var effective = new List<int>();
                        foreach (var setter in sets)
                        {
                            var escape = LoopEscape(c, setter, consumer);
                            effective.Add(escape >= 0 ? escape : setter);
                        }

                        if (!effective.Any(s => Reaches(c, s, consumer)))
                        {
                            result.Warnings.Add(
                                $"{c.Ids[getter]}: 本地变量 \"{name}\" 在 {c.Ids[consumer]} 执行前不保证写过");
                        }
                        else if (ReachableWithout(c, effective, consumer))
                        {
                            result.Warnings.Add(
                                $"{c.Ids[getter]}: 本地变量 \"{name}\" 在 {c.Ids[consumer]} 执行时可能还没写（每条路径都写，或给 default）");
                        }
                    }
                }
            }

            foreach (var pair in setters)
            {
                if (pair.Key.StartsWith("local:", StringComparison.Ordinal) && !getters.ContainsKey(pair.Key))
                {
                    result.Warnings.Add(
                        $"{c.Ids[pair.Value[0]]}: 本地变量 \"{pair.Key.Substring(6)}\" 写了但没人读");
                }
            }
        }

        // ---------------------------------------------------------------- 静态值

        private static bool IsStaticValueMissing(
            SkillNode node,
            string key,
            ActionParamSpec spec,
            ActionCatalogSchema schema)
        {
            if (!HasStaticValue(node, key))
            {
                return true;
            }

            var resolved = ParamSpecResolver.Resolve(spec, schema);
            return ParamTypeRegistry.IsListType(resolved.Type)
                   && ListParamHelper.IsEmptyList(node.Params[key], resolved.Type);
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
