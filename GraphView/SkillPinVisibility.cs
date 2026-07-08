using System.Linq;
using SkillEditor.Data;

namespace SkillEditor.GraphView
{
    public sealed class SkillWireDragState
    {
        public bool IsActive { get; set; }
        public string SourceNodeId { get; set; }
        public SkillPortRole SourceRole { get; set; }
        public string SourceParamKey { get; set; }
        public string HoverNodeId { get; set; }
        public string HoverParamKey { get; set; }
        public SkillPortRole HoverRole { get; set; }

        public void Clear()
        {
            IsActive = false;
            SourceNodeId = null;
            SourceRole = SkillPortRole.Exec;
            SourceParamKey = null;
            HoverNodeId = null;
            HoverParamKey = null;
            HoverRole = SkillPortRole.Exec;
        }
    }

    internal static class SkillPinVisibility
    {
        public static bool ShouldShowExecPorts(
            SkillGraph graph,
            string nodeId,
            bool isSelected,
            SkillWireDragState wireDrag)
        {
            if (isSelected)
            {
                return true;
            }

            if (wireDrag?.IsActive == true)
            {
                if (wireDrag.SourceRole == SkillPortRole.Exec)
                {
                    if (nodeId == wireDrag.SourceNodeId)
                    {
                        return true;
                    }

                    if (nodeId == wireDrag.HoverNodeId && wireDrag.HoverRole == SkillPortRole.Exec)
                    {
                        return true;
                    }
                }
            }

            return HasExecConnection(graph, nodeId);
        }

        public static bool ShouldShowParamPin(
            SkillGraph graph,
            string nodeId,
            string paramKey,
            string direction,
            bool isSelected,
            SkillWireDragState wireDrag)
        {
            if (wireDrag?.IsActive == true)
            {
                if (direction == "in")
                {
                    if (nodeId == wireDrag.HoverNodeId
                        && wireDrag.HoverRole == SkillPortRole.DataIn
                        && wireDrag.HoverParamKey == paramKey)
                    {
                        return true;
                    }
                }
                else if (direction == "out")
                {
                    if (nodeId == wireDrag.SourceNodeId
                        && wireDrag.SourceRole == SkillPortRole.DataOut
                        && wireDrag.SourceParamKey == paramKey)
                    {
                        return true;
                    }
                }

                return false;
            }

            if (isSelected)
            {
                return true;
            }

            return IsParamEndpointLinked(graph, nodeId, paramKey, direction);
        }

        public static bool ShouldShowPrimaryOutputPin(
            SkillGraph graph,
            string nodeId,
            bool isSelected,
            SkillWireDragState wireDrag)
        {
            if (isSelected)
            {
                return true;
            }

            if (wireDrag?.IsActive == true)
            {
                return nodeId == wireDrag.SourceNodeId && wireDrag.SourceRole == SkillPortRole.DataOut;
            }

            return graph?.Edges.Any(edge =>
                edge.EdgeKind == SkillEdgeKind.Data && edge.FromId == nodeId) == true;
        }

        private static bool HasExecConnection(SkillGraph graph, string nodeId)
        {
            if (graph == null)
            {
                return false;
            }

            return graph.Edges.Any(edge =>
                edge.EdgeKind == SkillEdgeKind.Exec
                && (edge.FromId == nodeId || edge.ToId == nodeId));
        }

        private static bool IsParamEndpointLinked(SkillGraph graph, string nodeId, string paramKey, string direction)
        {
            if (graph == null)
            {
                return false;
            }

            foreach (var edge in graph.Edges)
            {
                if (edge.EdgeKind != SkillEdgeKind.Data)
                {
                    continue;
                }

                if (direction == "in")
                {
                    if (edge.ToId == nodeId && string.Equals(edge.ToParam ?? string.Empty, paramKey))
                    {
                        return true;
                    }
                }
                else if (edge.FromId == nodeId
                         && !string.IsNullOrEmpty(edge.SourceParam)
                         && string.Equals(edge.SourceParam, paramKey))
                {
                    return true;
                }
            }

            return false;
        }
    }
}
