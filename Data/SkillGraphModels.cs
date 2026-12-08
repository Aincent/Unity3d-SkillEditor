using System;
using System.Collections.Generic;
using System.Linq;

namespace SkillEditor.Data
{
    [Serializable]
    public sealed class SkillNode
    {
        public string Id { get; set; } = NewNodeId();
        public int ActionType { get; set; }
        public float X { get; set; } = 100f;
        public float Y { get; set; } = 100f;
        public Dictionary<string, object> Params { get; set; } = new Dictionary<string, object>();

        public static string NewNodeId()
        {
            return "n_" + Guid.NewGuid().ToString("N").Substring(0, 8);
        }
    }

    [Serializable]
    public sealed class SkillEdge
    {
        public string FromId { get; set; } = string.Empty;
        public string ToId { get; set; } = string.Empty;
        public SkillEdgeKind EdgeKind { get; set; } = SkillEdgeKind.Exec;
        public string SourceParam { get; set; }
        public string ToParam { get; set; }
        public string ValuePath { get; set; }
        public int? Order { get; set; }

        /// <summary>exec 边的出口名：8000 条件分支（"true" / "false"）、8002 循环（"body" / "done"）用；普通节点为 null。</summary>
        public string Port { get; set; }
    }

    public enum SkillEdgeKind
    {
        Exec,
        Data,
    }

    [Serializable]
    public sealed class SkillGraph
    {
        public string SkillId { get; set; } = "new_skill";
        public int Version { get; set; } = 1;
        public Dictionary<string, SkillNode> Nodes { get; set; } = new Dictionary<string, SkillNode>();
        public List<SkillEdge> Edges { get; set; } = new List<SkillEdge>();

        public void AddNode(SkillNode node)
        {
            Nodes[node.Id] = node;
        }

        public void RemoveNode(string nodeId)
        {
            if (!Nodes.Remove(nodeId))
            {
                return;
            }

            Edges.RemoveAll(e => e.FromId == nodeId || e.ToId == nodeId);
        }

        /// <summary>同一对 (from, to) 只保留一条 exec 边；port 只给循环节点的出口用。</summary>
        public SkillEdge UpsertExecEdge(string fromId, string toId, string port = null)
        {
            if (fromId == toId)
            {
                return null;
            }

            Edges.RemoveAll(e =>
                e.EdgeKind == SkillEdgeKind.Exec && e.FromId == fromId && e.ToId == toId);
            var edge = new SkillEdge
            {
                FromId = fromId,
                ToId = toId,
                EdgeKind = SkillEdgeKind.Exec,
                Port = string.IsNullOrWhiteSpace(port) ? null : port.Trim(),
            };
            Edges.Add(edge);
            return edge;
        }

        public SkillEdge FindExecEdge(string fromId, string toId)
        {
            return Edges.LastOrDefault(e =>
                e.EdgeKind == SkillEdgeKind.Exec && e.FromId == fromId && e.ToId == toId);
        }

        /// <summary>
        /// 同一 (from, to, in) 仅保留一条 data 边；改 out 或重连时替换旧记录。
        /// </summary>
        public SkillEdge UpsertDataLink(
            string fromId,
            string toId,
            string toParam,
            string sourceParam = null,
            string valuePath = null)
        {
            if (fromId == toId && string.IsNullOrEmpty(toParam))
            {
                return null;
            }

            Edges.RemoveAll(e =>
                e.EdgeKind == SkillEdgeKind.Data
                && e.FromId == fromId
                && e.ToId == toId
                && string.Equals(e.ToParam ?? string.Empty, toParam ?? string.Empty, StringComparison.Ordinal));

            var edge = new SkillEdge
            {
                FromId = fromId,
                ToId = toId,
                EdgeKind = SkillEdgeKind.Data,
                SourceParam = sourceParam,
                ToParam = toParam,
                ValuePath = valuePath,
            };
            Edges.Add(edge);
            return edge;
        }

        public SkillEdge FindDataLink(string fromId, string toId, string toParam)
        {
            return Edges.LastOrDefault(e =>
                e.EdgeKind == SkillEdgeKind.Data
                && e.FromId == fromId
                && e.ToId == toId
                && string.Equals(e.ToParam ?? string.Empty, toParam ?? string.Empty, StringComparison.Ordinal));
        }

        public void RemoveExecEdge(string fromId, string toId)
        {
            Edges.RemoveAll(e =>
                e.EdgeKind == SkillEdgeKind.Exec && e.FromId == fromId && e.ToId == toId);
        }

        public void RemoveDataLink(string fromId, string toId, string toParam = null, string sourceParam = null)
        {
            Edges.RemoveAll(e =>
                e.EdgeKind == SkillEdgeKind.Data
                && e.FromId == fromId
                && e.ToId == toId
                && (toParam == null || string.Equals(e.ToParam ?? string.Empty, toParam, StringComparison.Ordinal))
                && (sourceParam == null || string.Equals(e.SourceParam ?? string.Empty, sourceParam, StringComparison.Ordinal)));
        }

        public IEnumerable<SkillEdge> GetDataLinks()
        {
            return Edges.Where(e => e.EdgeKind == SkillEdgeKind.Data);
        }
    }

    [Serializable]
    /// <summary>
    /// 落地格式。键名与服务端 SkillQueue 一致（小写：id / actionType / params / from / to / port / in / out）；
    /// 读取时不区分大小写，旧文件里的 Id / ActionType / From / Out 仍能读。
    /// </summary>
    public sealed class SkillGraphPayloadDto
    {
        [Newtonsoft.Json.JsonProperty("nodes")]
        public List<SkillNodeDto> Nodes { get; set; } = new List<SkillNodeDto>();

        [Newtonsoft.Json.JsonProperty("exec")]
        public List<ExecEdgeDto> Exec { get; set; } = new List<ExecEdgeDto>();

        [Newtonsoft.Json.JsonProperty("data")]
        public List<DataEdgeDto> Data { get; set; } = new List<DataEdgeDto>();

        [Newtonsoft.Json.JsonProperty("meta")]
        public SkillGraphMetaDto Meta { get; set; }

        [Newtonsoft.Json.JsonProperty("layout")]
        public Dictionary<string, NodeLayoutDto> Layout { get; set; }
    }

    [Serializable]
    public sealed class SkillGraphMetaDto
    {
        [Newtonsoft.Json.JsonProperty("skillId")]
        public string SkillId { get; set; }

        [Newtonsoft.Json.JsonProperty("version")]
        public int Version { get; set; } = 1;
    }

    [Serializable]
    public sealed class NodeLayoutDto
    {
        [Newtonsoft.Json.JsonProperty("x")]
        public float X { get; set; }

        [Newtonsoft.Json.JsonProperty("y")]
        public float Y { get; set; }
    }

    [Serializable]
    public sealed class SkillNodeDto
    {
        [Newtonsoft.Json.JsonProperty("id")]
        public string Id { get; set; }

        [Newtonsoft.Json.JsonProperty("actionType")]
        public int ActionType { get; set; }

        [Newtonsoft.Json.JsonProperty("params")]
        public Dictionary<string, object> Params { get; set; } = new Dictionary<string, object>();
    }

    [Serializable]
    public sealed class ExecEdgeDto
    {
        [Newtonsoft.Json.JsonProperty("from")]
        public string From { get; set; }

        [Newtonsoft.Json.JsonProperty("to")]
        public string To { get; set; }

        /// <summary>只有 8002 循环的出边带：body / done（不写等于 done）。</summary>
        [Newtonsoft.Json.JsonProperty("port", NullValueHandling = Newtonsoft.Json.NullValueHandling.Ignore)]
        public string Port { get; set; }
    }

    [Serializable]
    public sealed class DataEdgeDto
    {
        [Newtonsoft.Json.JsonProperty("from")]
        public string From { get; set; }

        [Newtonsoft.Json.JsonProperty("to")]
        public string To { get; set; }

        [Newtonsoft.Json.JsonProperty("in")]
        public string In { get; set; }

        [Newtonsoft.Json.JsonProperty("out")]
        public string Out { get; set; }
    }

    [Serializable]
    public sealed class ExcelSkillRow
    {
        public string Id { get; set; }
        public string Desc { get; set; }
        public SkillGraphPayloadDto Payload { get; set; } = new SkillGraphPayloadDto();
        public int SheetRow { get; set; }
    }

    [Serializable]
    public sealed class SkillQueueHeaderMap
    {
        public int HeaderRow { get; set; }
        public int IdCol { get; set; }
        public int DescCol { get; set; }
        public int NodesCol { get; set; }
        public int ExecCol { get; set; }
        public int DataCol { get; set; }

        public int IdCol1Based => IdCol + 1;
        public int DescCol1Based => DescCol + 1;
        public int NodesCol1Based => NodesCol + 1;
        public int ExecCol1Based => ExecCol + 1;
        public int DataCol1Based => DataCol + 1;
    }
}
