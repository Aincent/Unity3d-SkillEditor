using System;
using System.Collections.Generic;
using SkillEditor.Data;
using UnityEditor.Experimental.GraphView;
using UnityEngine;
using UnityEngine.UIElements;

namespace SkillEditor.GraphView
{
    internal static class SkillExecOrderHelper
    {
        private const string BadgeClass = "skill-exec-order-badge";
        private const string DecorationKey = "skill-exec-order-badge";

        public static void Refresh(SkillGraph graph, IEnumerable<Edge> edges)
        {
            var orderMap = BuildExecOrderMap(graph);
            foreach (var edge in edges)
            {
                if (!(edge.userData is SkillEdge model) || model.EdgeKind != SkillEdgeKind.Exec)
                {
                    RemoveBadge(edge);
                    continue;
                }

                var key = (model.FromId, model.ToId);
                var order = orderMap.TryGetValue(key, out var value) ? value : 0;
                ApplyBadge(edge, order);
            }
        }

        public static void RefreshPositionsForNode(IEnumerable<Edge> edges, string nodeId)
        {
            if (string.IsNullOrEmpty(nodeId) || edges == null)
            {
                return;
            }

            foreach (var edge in edges)
            {
                if (edge.userData is not SkillEdge model || model.EdgeKind != SkillEdgeKind.Exec)
                {
                    continue;
                }

                if (model.FromId != nodeId && model.ToId != nodeId)
                {
                    continue;
                }

                var badge = edge.Q<Label>(BadgeClass);
                if (badge != null)
                {
                    UpdateBadgePosition(edge, badge);
                }
            }
        }

        private static Dictionary<(string from, string to), int> BuildExecOrderMap(SkillGraph graph)
        {
            var result = new Dictionary<(string, string), int>();
            var order = 1;
            foreach (var pair in SkillGraphTopology.BuildExecEdgeOrder(graph))
            {
                result[pair] = order++;
            }

            return result;
        }

        private static void ApplyBadge(Edge edge, int order)
        {
            var badge = edge.Q<Label>(BadgeClass);
            if (badge == null)
            {
                badge = new Label
                {
                    name = BadgeClass,
                    pickingMode = PickingMode.Ignore,
                };
                badge.AddToClassList(BadgeClass);
                badge.style.position = Position.Absolute;
                badge.style.unityTextAlign = TextAnchor.MiddleCenter;
                badge.style.fontSize = 10;
                badge.style.color = new StyleColor(new Color(0.04f, 0.06f, 0.13f));
                badge.style.backgroundColor = new StyleColor(new Color(0.95f, 0.96f, 0.98f));
                badge.style.borderTopLeftRadius = 8;
                badge.style.borderTopRightRadius = 8;
                badge.style.borderBottomLeftRadius = 8;
                badge.style.borderBottomRightRadius = 8;
                badge.style.minWidth = 16;
                badge.style.minHeight = 16;
                badge.style.paddingLeft = 2;
                badge.style.paddingRight = 2;
                edge.Add(badge);
            }

            badge.text = order > 0 ? order.ToString() : "?";
            badge.style.display = DisplayStyle.Flex;

            SkillEdgeDecorationPositioner.BindEdgeGeometry(
                edge,
                DecorationKey,
                () => UpdateBadgePosition(edge, badge));

            UpdateBadgePosition(edge, badge);
            SkillEdgeDecorationPositioner.SchedulePositionRetries(edge, () => UpdateBadgePosition(edge, badge));
        }

        private static void UpdateBadgePosition(Edge edge, Label badge)
        {
            if (edge?.edgeControl == null || badge == null)
            {
                return;
            }

            if (!SkillEdgeDecorationPositioner.HasValidEdgePath(edge))
            {
                return;
            }

            var control = edge.edgeControl;
            var center = (control.from + control.to) * 0.5f;
            badge.style.left = center.x - 8f;
            badge.style.top = center.y - 8f;
        }

        private static void RemoveBadge(Edge edge)
        {
            var badge = edge?.Q<Label>(BadgeClass);
            badge?.RemoveFromHierarchy();
        }
    }
}
